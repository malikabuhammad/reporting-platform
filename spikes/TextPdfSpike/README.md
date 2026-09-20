# TXT-1 spike — text shaping and PDF backend

**Throw-away code.** This folder answers one architecture question with evidence; nothing here is
production design, nothing under `src/` may reference it, and it is not part of `Reporting.slnx`.
The decision it produced is [ADR-010](../../docs/adr/ADR-010-text-stack-and-glyph-run-boundary.md).

> Which text shaping + drawing + PDF approach can reliably support Arabic, RTL, mixed BiDi text, embedded
> fonts and extractable text while keeping the reporting engine independent from the rendering library?

```bash
dotnet run --project spikes/TextPdfSpike
```

Everything is regenerated into `out/` (PDFs, PDFium rasterisations, extracted text, reports).
Requires network access once for NuGet restore. `pdftotext` (xpdf, shipped with Git for Windows) is
used as a third extractor if present.

## How the spike is built — and why that matters

```text
TestCases ─► SpikeBidi ─► LineLayout ─► HbShaper            ◄── the only HarfBuzz code
                                │
                                ▼
                      Neutral.cs / Scene.cs                 ◄── NO library types: glyph ids, advances,
                                │                               offsets, clusters, bidi level, text
        ┌───────────────────────┼─────────────────────────┐
        ▼                       ▼                         ▼
CandidateA_Skia        CandidateB_PdfSharp     CandidateC_MinimalWriter
        └───────────────────────┼─────────────────────────┘
                                ▼
                           Verify.cs   PdfPig + PDFium + xpdf extraction, PDFium rasterisation
```

The page is laid out **once** into a library-neutral scene; every backend only draws it. The spike
is therefore a miniature of the intended pipeline, and "can this backend be driven from neutral glyph
runs?" is tested directly rather than argued.

| File | Role |
|---|---|
| `Neutral.cs` | The candidate shape of a future glyph-run render command. |
| `SpikeBidi.cs` | UAX #9 implicit rules (W1–W7, N1–N2, I1–I2, L1–L2). **Spike-grade**: no explicit embeddings/isolates, no paired brackets (N0), hand-written class table. Never reverses strings. |
| `LineLayout.cs` | BiDi → break (logical order, spaces only, greedy) → per line: visual runs → shape. |
| `HbShaper.cs` | HarfBuzz in, neutral types out. Font loaded from bytes. |
| `CandidateA_Skia.cs` | A1 `SKShaper` convenience API · A2 glyph runs · A3 glyph runs + text/clusters |
| `CandidateB_PdfSharp.cs` | B1 `DrawString` · B2/B3 glyph injection via `RenderTextEvent` · B4 hypothesis test |
| `CandidateC_MinimalWriter.cs` | Exploratory, not a requested candidate: a 200-line PDF writer used as a *measuring instrument* to vary emission order and ActualText. |

## Results

Visual checks were made on **PDFium rasterisations of the actual PDFs** (`out/*.pdfium.png`), i.e. by
an engine that is independent of all candidates. They were judged by the author of the spike, who reads
Arabic script but is not a native reader — **a native reader should confirm `out/A3-*.pdf`.**

| # | Variant | Looks right? | Font in PDF | Text layer (all cases, characters recovered: PdfPig / PDFium / xpdf) |
|---|---|---|---|---|
| A1 | Skia `SKShaper.DrawShapedText`, whole string | ❌ pure Arabic fine; LTR segments of mixed text in the wrong visual order: `INV-2026-00125` → `52100-6202-VNI` | embedded | 69 / 59 / 70 % |
| A2 | Skia, glyph ids + positions | ✅ | embedded | **53 / 46 / 47 %** — contextual glyphs have no Unicode |
| **A3** | **Skia, glyph ids + positions + text + clusters** | ✅ | embedded (≈214 KB: whole font, see below) | **100 / 99 / 76\* %** |
| B1 | PDFsharp `DrawString` | ❌ isolated letters, left-to-right | embedded, subset | 100 / 100 / 16 % (of a wrong rendering) |
| B2 | PDFsharp, glyphs injected per run | ❌ glyphs missing and misplaced | subset **lacks glyphs** | 64 / 64 / 55 % |
| B3 | PDFsharp, glyphs injected one by one | ❌ same glyphs missing | subset lacks glyphs | 64 / 67 / 62 % |
| B4 | as B3, unique private-use code point per glyph | ✅ identical to A3 | embedded, subset (33 KB) | **0 / 5 / 0 %** by construction |
| C1 | own writer, visual emission order | ✅ | whole font (243 KB) | 100 / 99 / 76\* % — same as A3 |
| C2 | own writer, logical emission order | ✅ | whole font | 100 / 99 / 76\* % + stream-order readers get logical text |
| C3 | C2 + `/ActualText` per line | ✅ | whole font | readers apply BiDi *again*: `52100-6202-VNI` |

\* xpdf merges the wrapped lines of Case E into one line, which this metric penalises; its characters are complete.

Determinism: Skia A3 is byte-identical across runs (with fixed metadata dates). PDFsharp is not
(random subset tag, document id) without further work.

### 1. Shaping is proven, not faked (`out/shaping-diagnostics.txt`)

```text
"محمد"   char    alone(glyphId)  in-word(glyphId)
         U+0645              85              2904     initial form
         U+062D              61              2906     medial form
         U+0645              85              4487     medial form   <- same letter, different glyph
         U+062F              63              1678     final form
         glyph order returned by the shaper (visual), as clusters: 3 2 1 0
```

Glyph ids come from the font's GSUB tables via HarfBuzz; clusters map every glyph back to its
characters. The file also lists advances, offsets, clusters, direction and unsafe-to-break flags for
cases A, C and D.

### 2. Shaping is not BiDi — and the convenience APIs do not do BiDi

Case C in an RTL paragraph resolves into three runs. The list is in visual order, left to right on the
page — so the *first* logical run ends up at the far right. HarfBuzz shapes each run in *one* direction:

```text
text[44..62)  level 2  LTR  18 glyphs  127.57pt   "Total 1,250.75 JOD"
text[22..44)  level 1  RTL  22 glyphs  115.73pt   " - العميل أحمد محمد - "
text[0..22)   level 2  LTR  22 glyphs  165.66pt   "Invoice INV-2026-00125"
```

A1 skips this step (one string, one guessed direction), so the whole buffer is shaped as ONE run and the
segments of the other direction (Latin identifiers, numbers) come out in the wrong visual order. HarfBuzz is
behaving correctly: BiDi resolution is simply somebody else's job — ours.
No maintained, widely used BiDi package exists on NuGet (top hits have a few thousand downloads), and
RichTextKit's implementation is `internal`.

### 3. PDFsharp: a precise, fundamental limitation

PDFsharp 6.2 has a real hook — `PdfDocument.RenderEvents.RenderTextEvent` exposes the
`CodePointGlyphIndexPair[]` of a `DrawString` call for replacement. But its text pipeline is keyed by
**code point, one glyph per code point**:

- Arabic needs *one code point → many glyphs* (م is glyph 85, 2904, 4487 …). The later glyph ids are
  dropped from the font subset and the widths table → blank and misplaced glyphs (B2, B3).
- The pair holds *one* code point, so *many code points → one glyph* (ligatures) cannot be described.
- Extraction returns the glyph id as if it were a character (`محمد` → `ڎᆇ୚୘` = U+068E U+1187 U+0B5A U+0B58
  = glyph ids 1678, 4487, 2906, 2904).
- B4 proves the diagnosis: with collisions removed by fake code points the page is **drawn perfectly** —
  and the text layer is garbage by construction.
- Per-run injection (B2) cannot express GPOS positioning at all; per-glyph (B3/B4) can.

So through PDFsharp's public text API one can have correct drawing *or* a meaningful text layer, not
both. Going below that API (own CID font, ToUnicode and content stream) is Candidate C with extra steps.
PDFsharp remains attractive for what it is good at: small subsetted output, and editing existing PDFs.

### 4. Text extraction: what is achievable, and who decides

```text
source logical : Invoice INV-2026-00125 - العميل أحمد محمد - Total 1,250.75 JOD

A3 / PdfPig    : Total 1,250.75 JOD - دمحم دمحأ ليمعلا - Invoice INV-2026-00125      visual order, no BiDi handling
A3 / PDFium    : Invoice INV-2026-00125 - محمد أحمد العميل - Total 1,250.75 JOD      words right, Arabic word order flipped
A3 / xpdf      : - Invoice INV-2026-00125 | العميل أحمد محمد | Total 1,250.75 JOD -  correct, in directional embeddings
```

- **Characters**: with text + clusters, every character is recovered by every extractor. Without them
  (A2) more than half are lost. *Glyph ids alone are not enough; the cluster mapping must travel with them.*
- **Order** is decided by each reader's own heuristics. PDFium (Chrome, Edge) is exact on pure-Arabic
  lines, flips word order inside Arabic phrases on mixed lines, and mangles separated numbers in RTL
  lines (`1,250.75` → `75.250,1`). This is a **known limitation we cannot fix from the producing side**:
  C1 (own writer) reproduces Skia's results exactly, and C2 shows PDFium/xpdf ignore emission order.
- Logical emission order (C2) helps stream-order readers (PdfPig-style, many indexing pipelines) and
  harms none.
- `/ActualText` over whole lines (C3) is harmful. Skia's narrow use (only where glyph↔character is not
  1:1) is the right practice.
- Verdict: **semantically usable** — searchable everywhere, exact for pure-Arabic lines, imperfect
  ordering for mixed lines in Chromium-based viewers. Acrobat could not be tested here.

### 5. Measurement (`out/measurement.txt`)

| Future layout question | Answer from the spike |
|---|---|
| How wide is a shaped run? | Sum of HarfBuzz advances, in font units × size / unitsPerEm. **Differs from the sum of nominal glyph widths** (Case A +1.34 pt, Case C −0.88 pt at 16 pt) because of GPOS. Measuring without shaping is wrong. |
| Ascent / descent / line height? | HarfBuzz font extents: 17.984 / 10.144 / gap 0 at 16 pt. Skia reports identical values, so shaper and painter agree. |
| Where may a line break? | **Not provided by the shaper.** Opportunities come from UAX #14 on the logical text. The shaper contributes `unsafe-to-break` flags (105 of 255 glyphs in Case E; none at a word start after a space), i.e. whether a line can be cut from one shaped run or must be reshaped. The spike reshapes every candidate line. |
| Missing glyphs? | The shaper returns glyph 0 (`.notdef`); it does no font fallback. Fallback = itemisation *before* shaping. |

Five separate responsibilities, only one of which a shaping library provides:

| Responsibility | Input → output | Provided by |
|---|---|---|
| BiDi resolution | paragraph + base direction → embedding level per character; per line, runs in visual order | **us** (UAX #9) |
| Itemisation / font fallback | text → runs of one script, direction and font | **us** |
| Shaping | one run + one font → glyph ids, advances, offsets, clusters | HarfBuzz |
| Measurement | shaped runs + font metrics → widths, ascent, descent, line height | arithmetic on shaper output |
| Line breaking | logical text + measured widths → lines | **us** (UAX #14) |
| Drawing | positioned glyph ids + font program → marks on a page | the backend |

### 6. Other observations worth keeping

- **Native memory hazard.** `HarfBuzzSharp.Blob.FromStream` produced an access violation inside
  `hb_shape` once the GC had run; owning an unmanaged copy of the font fixed it. Native text libraries
  need one carefully written wrapper, not scattered use.
- **Skia output size.** ≈214 KB for one page: consistent with the whole font being embedded despite the
  subset tag (PDFsharp: 22–33 KB). Needs confirmation and a plan (many small invoices!).
- Skia also rasterises the same glyph runs (`out/A-skia-raster-reference.png`) — the viewer/image/print
  path comes for free with the same boundary.
- `\u` escapes and invisible characters in source are a hazard in BiDi code; the class table uses numeric
  code points on purpose.

## Licences of what was evaluated

| Package | Licence | Note |
|---|---|---|
| HarfBuzzSharp / HarfBuzz | MIT / "Old MIT" | native library per platform |
| SkiaSharp / Skia | MIT / BSD-3-Clause | native library per platform (~10 MB) |
| PDFsharp 6.2 | MIT | managed only |
| PdfPig (verification only) | Apache-2.0 | |
| Docnet.Core / PDFium (verification only) | MIT / BSD-3-Clause + Apache-2.0 | |
| QuestPDF | **excluded, not evaluated** — see ADR-010 | |
