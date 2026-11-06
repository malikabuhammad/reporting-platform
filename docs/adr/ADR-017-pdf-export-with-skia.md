# ADR-017: PDF export — a Skia glyph painter; fonts are handed in next to the document; dates are written in UTC

## Status

Accepted — 2026-11-06 (ticket PDF-1). Implements ADR-010 §3 (Skia as the first PDF backend, as a glyph painter) and
answers ADR-011 open question 1 (where the font bytes come from at export time). Settles ADR-010 open item 2 (does
Skia subset fonts: **no**, measured below).

## Context

PDF-1 turns a `RenderedDocument` into PDF bytes. ADR-010 chose SkiaSharp's PDF backend driven through
`SKTextBlobBuilder.AllocatePositionedTextRun` and recorded what TXT-1 measured with spike code. Building it on the real
pipeline (engine → HarfBuzz → layout → `RenderedDocument`) had to decide what the spike could leave open, and it found
four things the spike had not:

1. the document carries font *identities* only (ADR-011); the exporter needs the bytes;
2. Skia sizes PDF pages in whole points;
3. Skia writes the machine's time-zone offset into PDF dates;
4. PDF readers recover characters differently from what the TXT-1 test cases suggested (marks, PDFium line grouping).

## Decision

### 1. One project, one dependency, one public entry point

`src/Reporting.Export.Pdf` references `Reporting.Rendering` and SkiaSharp (pinned exactly, `[4.152.1]`), nothing
else - not the schema, the text stack, layout or the engine (tests check references, assembly references and that
`SKShaper`, `DrawShapedText`, `SkiaSharp.HarfBuzz`, `SKFontManager` and family-name lookups do not appear in code).

```csharp
PdfExporter.Export(RenderedDocument document, IEnumerable<ReadOnlyMemory<byte>> fontFiles, PdfExportOptions? options = null) → byte[]
PdfExporter.Export(document, fontFiles, Stream output, options)
PdfExportOptions { Title, Created, Modified }      PdfExportException
```

Like the engine, the exporter is static and stateless: one document can be exported from several threads at once.

### 2. Fonts travel next to the document (ADR-011 option b)

The caller hands in font files. For each of `document.FontResources` the exporter takes the file that
`FontResourceId.Matches`, creates the typeface from those bytes with the id's face index, and checks that every glyph id
of every run exists in it. A missing file, a missing face or an unknown glyph id is a `PdfExportException` naming the
font - never a substitution and never a silently empty glyph. Files the document does not use are ignored and change
no byte of the output.

Why (b) and not (a) "the document carries the bytes": the host already holds the bytes (it built the engine's font set
from them), (b) needs no change to the output contract, and a document does not grow by a font per instance. Option (a)
stays possible for a serialized document later (ADR-011 option c); `Matches` is the check in either case.

### 3. Skia paints; nothing is decided here

Each `DrawGlyphRun` is one positioned text run: glyph ids, positions relative to the run origin (as layout gave them,
float precision), the run's logical characters as UTF-8 and, per glyph, the UTF-8 byte offset of its cluster (the model's
clusters are UTF-16 indices; the conversion is tested for 1-, 2- and 4-byte characters and unpaired surrogates). Fonts:
size from the run, no hinting, linear metrics, subpixel positioning. Colour: the run's sRGB colour and alpha. Pages: the
`RenderedPage` size, top-left origin, Y down - Skia's canvas has the model's coordinate system, so no transformation is
applied. Lines and rectangles exist in the model but are refused until a ticket supports them (out of PDF-1's scope:
"vector shapes"); a document without pages is refused, because a PDF must have one.

### 4. Dates are written in UTC, by the exporter, explicitly

**Observed:** Skia writes a date's digits as given and appends the *machine's* time-zone offset: 03:04:05 UTC on a
UTC+3 machine becomes `D:20260102030405+03'00'`, a different instant, and different bytes on a machine in another zone -
"same input, same bytes" would depend on where the export runs. (The kind of the `DateTime` does not change this; an
unspecified kind is shifted twice.)

**Decision:** the exporter gives Skia the UTC digits and then overwrites the 7-byte offset that follows exactly those
digits under `/CreationDate` / `/ModDate` with `+00'00'`. Same length: no offset in the cross-reference table moves (a
test reopens the file). If the bytes do not have exactly that shape the export fails rather than writing a date that may
be wrong. Without dates in the options the PDF has none: the exporter never reads the clock. Skia writes no `/ID`, so
nothing else in the file depends on the machine.

### 5. What PDF readers recover - the acceptance, as measured

| | PDFium (Chromium) | PdfPig | xpdf (manual) |
|---|---|---|---|
| Every source character, Latin / Arabic / ligatures (لا) / mixed | ✅ recovered | ✅ recovered | ✅ |
| Arabic with marks (harakat) | ✅ recovered | ❌ base letters of mark clusters lost | ✅ |
| Pure-Latin line, exact | ✅ | ✅ | ✅ |
| Pure-Arabic line, exact | ✅ for the tested lines, **one counter-example** | n/a (visual order) | ✅ incl. the counter-example |
| Mixed-direction line, logical order | not required (ADR-010 finding 7) | not required | |

- **Marks:** Skia maps a cluster of several glyphs (base + marks) with `/ActualText`; the base glyph's contextual form
  has no Unicode value of its own, so a reader that ignores ActualText - PdfPig - cannot name it. The text is in the file
  (a test checks the marked content); PDFium and xpdf read it. A reader limitation, like ADR-010 finding 7.
- **PDFium's grouping:** PDFium returns `مرحبا بالعالم محمد` as `محمد⏎مرحبا بالعالم`, while `محمد مرحبا بالعالم` - the
  same content stream shape - extracts exactly, and xpdf extracts both exactly. "Pure-Arabic lines extract exactly in
  PDFium" therefore holds for the lines TXT-1 and PDF-1 test, not for every line: it is PDFium's heuristic, and the
  counter-example is pinned in a test so an upgrade that changes it is noticed. Every character is always recovered.

### 6. Measured

- **Size:** `samples/hello-report.json` (one A4 page, one line, Amiri) → **215,373 bytes (210 KiB)**.
- **Skia does not subset** (ADR-010 open item 2): the embedded program's `/Length1` is 431,116 bytes = the whole
  `Amiri-Regular.ttf`, deflated to 212,954 bytes, despite the `AAAAAA+` subset tag. The text and pages are the rest
  (~2 KB). Every PDF therefore costs roughly "each font file, deflated".
- **Page size:** Skia rounds page dimensions to whole points: A4 (595.2756 × 841.8898 pt) is written as 595 × 842.
  Content is anchored at the top-left corner, so every position measured from the top-left is exact (tests check glyph
  positions to 0.001 pt); only the right and bottom edges move, by at most 0.5 pt (0.18 mm).

## Consequences

- PDF-1's acceptance is met except where §5 says it is a reader's behaviour; those cases are tests, not hopes.
- A host must keep the font files the document was rendered with and pass them to the exporter (CLI-1: the `--font`
  files serve both the engine's font set and the export).
- High volumes of small PDFs pay ~a deflated font per document; subsetting (ADR-010 exit path, OFL check, ADR-011
  open question 2) is the lever, and it lives entirely in this project.
- Page sizes are whole points until the backend changes; a report designed in millimetres loses up to 0.18 mm at the
  right/bottom page edge, never inside the content.
- The date rewrite is a workaround around one Skia behaviour, fenced by an exact-shape check and two tests; an upgrade
  that changes Skia's date output fails loudly.
- Native assets: Windows and macOS come with the SkiaSharp package; every executable deployed to Linux references
  `SkiaSharp.NativeAssets.Linux` at the exact version (the PDF test project does, and a test checks it).

## Not decided here

Subsetting; images, paths, clipping and their commands; PDF/A, tagging, links, attachments, encryption; metadata beyond
title and dates; a serialized document carrying fonts.
