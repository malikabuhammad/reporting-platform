# ADR-010: Text is shaped by the engine and crosses the exporter boundary as glyph runs; HarfBuzz shapes, Skia writes the first PDFs

## Status

Accepted — 2026-09-20, as the current architectural direction.
(The items under "Open items" remain open; none of them blocks work that follows this ADR.)

Evidence: [spikes/TextPdfSpike/README.md](../../spikes/TextPdfSpike/README.md) (ticket TXT-1). Every
claim marked **[E]** below was observed in the spike; everything else is reasoning and is labelled as such.

## Context

ADR-003 says exporters consume a neutral `RenderedDocument`; ADR-007 says Arabic/RTL is a core
requirement; ADR-008 says libraries must not leak into core models. Those three meet at one question
that had to be answered with evidence before any layout code is written:

> In the neutral rendering model, is text **a string the exporter shapes** (Option A), or **glyphs the
> engine has already shaped** (Option B)?

and its companion: which libraries can do the shaping and produce a PDF with joined Arabic, correct
BiDi order, embedded fonts and extractable text?

Option A — `DrawText { text, font, size, bounds, direction }`, exporter shapes.
Option B — `DrawGlyphRun { glyph ids, positions, clusters, original text, font reference }`, shaped before export.

### What the spike established

1. **Shaping, BiDi, line breaking, measurement and drawing are five different jobs, and a shaping
   library does exactly one of them.** HarfBuzz shapes a run in a single direction. Fed a whole mixed
   string (which is what SkiaSharp's convenience `SKShaper` does) it renders `INV-2026-00125` as
   `52100-6202-VNI`. **[E: A1]** BiDi resolution, itemisation and line breaking must exist *outside*
   the shaper no matter which option is chosen.
2. **Width cannot be known without shaping.** The shaped width differs from the sum of nominal glyph
   widths (+1.34 pt / −0.88 pt on one 16 pt line) because of GPOS. **[E]** Layout therefore *must*
   shape in order to break lines and place boxes. Under Option A the engine would shape, throw the
   result away, and ask each exporter to shape again and hope for the same answer.
3. **A PDF backend with no shaping cannot be given text.** PDFsharp's `DrawString` draws Arabic as
   isolated, left-to-right letters. **[E: B1]** Under Option A every exporter must embed a complete
   text stack; PDFsharp-class backends would be unusable.
4. **Both very different PDF backends could be driven from one library-neutral glyph-run model**, and
   produced visually identical, correct pages — Skia (A2/A3), PDFsharp (B4), and a 200-line writer
   with no library (C1–C3). **[E]** The neutral model is sufficient for drawing.
5. **Glyph ids alone are not sufficient for the text layer.** Without the original text and the
   glyph→character cluster mapping, extractors recover about half of the characters (contextual
   Arabic glyphs have no Unicode of their own). With them, all characters are recovered by all three
   extractors. **[E: A2 vs A3]** So the run must carry text and clusters, not just glyphs.
6. **PDFsharp cannot express shaped text through its public API.** Its text pipeline is keyed by code
   point with one glyph per code point; contextual forms collide (glyphs missing from the subset and
   widths), ligatures cannot be described, and the text layer returns glyph ids as characters. With
   collisions avoided artificially it draws perfectly but the text layer is meaningless. **[E: B2–B4]**
7. **The remaining extraction defects are on the reader's side.** Copy/extract order for mixed-direction
   lines is decided by each reader's heuristics (PDFium flips Arabic word order on mixed lines and turns
   `1,250.75` into `75.250,1` inside RTL lines). An own writer with full control reproduces Skia's
   results exactly; emission order is ignored by PDFium and xpdf; `/ActualText` over whole lines makes
   things worse. **[E: C1–C3]** No backend choice fixes this.
8. Skia's PDF output is byte-deterministic; vertical metrics from HarfBuzz and Skia agree exactly;
   HarfBuzz does no font fallback (returns glyph 0). **[E]**

## Decision

### 1. The boundary: Option B, carrying Option A's data as payload

The neutral text command is a **glyph run**. Shaping, BiDi, itemisation, font fallback and line
breaking all happen in the engine, before any exporter runs. One command describes one directional
run on one line, in one font:

```text
DrawGlyphRun
├── font            reference to a font resource in the RenderedDocument = the exact font program (bytes),
│                   never a family name to be resolved later
├── fontSize, colour
├── origin          baseline start of the run on the page
├── glyphs[]        glyph id + position (advance and offset already applied)       ← authoritative for drawing
├── text            the run's original characters, logical order                    ← for text layers and
├── clusters[]      per glyph: index into `text` of the character(s) it represents     text-based consumers
├── bidiLevel       direction of the run
└── logicalIndex    position of this run in the line's logical order (runs are stored in visual order)
```

The glyphs are authoritative for anything that *draws*. The text and clusters are mandatory, not
optional decoration: they are what makes PDFs searchable (finding 5) and what text-based consumers use.

How the considerations weigh (reasoning, informed by the findings):

| Consideration | Option A (exporter shapes) | Option B (engine shapes) |
|---|---|---|
| PDF | Needs a shaping-capable backend; rules out PDFsharp-class libraries (finding 3). | Any backend that can place glyph ids with an embedded font (finding 4). |
| Deterministic layout | Engine measured with one shaper, exporter draws with another (or another version): overflow and clipped text, only in production, only in Arabic. | Measured once, drawn as measured. |
| Cross-platform consistency | Depends on each exporter's platform text stack. | One shaper, font programs carried in the document. |
| Searchable/selectable PDF | Backend decides. | We supply text + clusters; limits are the reader's (finding 7). |
| Font fallback | Every exporter must make the *same* fallback choice as layout did, or widths change. | Decided once, in itemisation; each run names its actual font. |
| Printing | Same as the backend used. | Glyph runs rasterise directly (Skia did so in the spike). |
| Web viewer | Natural fit: browsers shape strings. | Browsers cannot draw glyph ids natively. Either draw with a WASM glyph painter / outlines, or use the run's `text` + `origin` + known width and let the browser shape *one pre-broken, pre-positioned run* with the same webfont. Line breaks and positions stay the engine's. Decide in EPIC 10. |
| Excel / HTML / text exporters | Natural fit. | Use `text`; ignore glyphs. |
| Cost | Smaller model. | Larger documents; font programs must travel with the document. |

Option A's only real advantages are for consumers that want text — and Option B hands them the text too.

### 2. Responsibilities and where they live

| Responsibility | Owner | Notes |
|---|---|---|
| BiDi resolution (UAX #9) | **Engine, our own managed code** | No credible .NET package exists. Must pass Unicode's `BidiTest.txt` / `BidiCharacterTest.txt`. The spike's resolver is *not* a starting point for production beyond its structure. |
| Line-break opportunities (UAX #14) | **Engine, our own managed code** | Validated against `LineBreakTest.txt`. The shaper contributes only `unsafe-to-break` flags. |
| Itemisation and font fallback | Engine | Before shaping; each run ends up with exactly one font. |
| Shaping | **HarfBuzz via HarfBuzzSharp**, behind an interface owned by the layout engine | Work in font units, scale ourselves (rasteriser-independent). Fonts are loaded from bytes; no OS font APIs. |
| Measurement | Engine | Arithmetic on shaper output + font extents. |
| Drawing | Exporters | From glyph runs only. |

HarfBuzzSharp lives in one infrastructure project (to be created by TXT-2), wrapped once and carefully:
the spike hit a native access violation from font-memory lifetime that a naive wrapper would ship.

### 3. First PDF backend: SkiaSharp, used strictly as a glyph painter

`Reporting.Export.Pdf` will initially use SkiaSharp's PDF backend through
`SKTextBlobBuilder.AllocatePositionedTextRun` (glyph ids, positions, UTF-8 text, clusters). Skia's own
shaping helpers (`SKShaper`, `DrawShapedText`) are **not** used. Reasons: it is the only evaluated
library that accepts exactly our boundary today **[E]**, its output is deterministic **[E]**, and the
same library covers the other draw commands (images, paths, clipping) and rasterisation for
image/print/viewer use.

Known limitations, accepted for now and recorded so they are not rediscovered:

- Output size ≈214 KB for a one-page document — consistent with the full font being embedded despite a
  subset tag **[E, cause unconfirmed]**. Matters for high volumes of small invoices.
- We do not control emission order, ToUnicode or ActualText policy (Skia's choices tested as good as
  our own writer's **[E]**).
- Outside Skia's scope as far as we know: file attachments and PDF/A-3 style hybrids (used by some
  e-invoicing formats), encryption, signatures, forms, rich tagging. If such requirements arrive they
  need post-processing or the exit path below.
- A native dependency of roughly 10 MB per platform, to be verified on Linux containers and macOS.

**Exit path.** Because of the boundary, replacing the backend touches one project. Candidate C showed
the text part of an own PDF writer is small (CID font, cluster-based ToUnicode, positioned glyphs ≈ 200
lines); the real cost is font subsetting, plus images, paths and compression. This is the expected
long-term direction if size, PDF/A-3 or tagging requirements demand it. Not now.

### 4. Rejected

- **PDFsharp as the text backend** — finding 6. It may still be useful later for *post-processing*
  PDFs (merging, attachments, metadata); that would be a separate decision.
- **Shaping inside exporters (Option A)** — findings 1–3.
- **String reversal / presentation-form substitution** — already forbidden by ADR-007; the spike shows
  the real pipeline is affordable.
- **QuestPDF — excluded on licensing and product-position grounds, not evaluated technically.**
  Summary of the published terms (https://www.questpdf.com/license/, Community licence, read
  2026-09-20; this is a summary, not legal advice): the free Community licence is limited to
  organisations under USD 1M annual gross revenue and certain non-commercial categories; and the
  licence restricts using the software primarily to build or operate a library, SDK, API or hosted
  service whose main purpose is general-purpose PDF generation and that "competes with QuestPDF",
  while ordinary applications with PDF output as one feature remain allowed. Our product *is* a
  general-purpose document generation engine, SDK and API. A core dependency whose terms constrain
  exactly that product category is strategically unsuitable regardless of technical merit. It is also
  architecturally redundant: QuestPDF is itself a layout and pagination engine, which is the part we
  must own.

## Consequences

- `rendering-pipeline.md` is updated: `DrawText` becomes `DrawGlyphRun` with the shape above.
- The engine owns more than "call a shaper": two Unicode algorithms (UAX #9, UAX #14) become our code,
  with conformance suites as their tests. New tickets are added to the backlog; TXT-2, RD-1 and PDF-1
  are re-scoped.
- `RenderedDocument` must carry font programs as resources, identified by content, and documents
  become larger than a text-only model.
- A `RenderedDocument` is tied to the exact font files used. A viewer that re-shapes text (web fallback)
  must use the same font files, served by us.
- Exporters need no text intelligence. A new exporter cannot introduce an Arabic bug in layout.
- Mixed-direction copy/paste from Chromium-based viewers will be imperfect (word order, separated
  numbers). This is documented product behaviour, not a defect to chase in the exporter. Pure-Arabic
  lines extract exactly. Acrobat behaviour is still to be checked manually.
- Two native libraries (HarfBuzz, Skia) enter the product at its edges. CI must run on Linux early.
- Golden tests on glyph ids/advances depend on the exact font file *and* the HarfBuzz version; upgrades
  of HarfBuzzSharp are deliberate, reviewed events.

## Open items (not blocking acceptance)

1. Native Arabic reader reviews the A3 PDF; copy/paste tried in Acrobat, Chrome, Edge, Firefox, Preview.
2. Confirm whether SkiaSharp's build subsets fonts; if not, quantify size per font and decide whether that is acceptable for M1–M3.
   **Measured by PDF-1 ([ADR-017](ADR-017-pdf-export-with-skia.md) §6): it does not** - the whole font file is embedded,
   deflated (Amiri 431,116 → 212,954 bytes; hello-report 215,373 bytes). Acceptability for M1–M3: still open.
3. Run the spike on Linux (container) to validate native asset loading for both libraries.
4. OFL and font subsetting: confirm our reading of the OFL FAQ before an exporter subsets OFL fonts.
