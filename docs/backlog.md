# Backlog

Near-term work is specified as small tickets. Later epics are intentionally only outlined: the
architecture will learn from the first slices, and detailed tickets written now would be fiction.

## Milestones

| Milestone | Outcome | Status |
|---|---|---|
| **M0 — Foundation** | Docs, ADRs, schema contracts, round-trip tests, `hello-report.json` | ✅ done |
| **M1 — Hello World PDF** | `reporting render --template hello-report.json --output hello.pdf` produces a PDF with correctly shaped Arabic + Latin text | ✅ done (2026-11-06; fonts given with `--font`) |
| M2 — Data-bound report | Expressions + JSON data; a single-page invoice | |
| M3 — Paginated Arabic invoice | Table band, multi-page, repeating header, page numbers, logo | |

**M1 is a thin vertical slice through five epics**, not one epic completed. Its tickets, in
recommended order:

```text
TXT-1 ✅ → BIDI-1 ✅ → TXT-2 ✅ → RD-1 ✅ → ITEM-1 ✅ → LAY-1 ✅ → LB-1 ✅ → LAY-2 ✅ → PAG-1 ✅ → RLAY-1 ✅ → PDF-1 ✅ → CLI-1 ✅      (SCH-2, SCH-3 can run in parallel)
```

LAY-1 turned out to be the static layout of one caller-selected line (its scope was locked down before it was built),
LB-1 added line breaking on top of it, and **LAY-2** connected the two into multi-line text layout - a text box into a
stacked block of lines, without pagination; PAG-1 paginated such blocks, and **RLAY-1** closed the original LAY-1 ticket:
`ReportDefinition` → `Reporting.Engine` → `RenderedDocument` for literal text, and **PDF-1** wrote that document as a
PDF (`Reporting.Export.Pdf`), and **CLI-1** wired them into `reporting render`: **M1 is done.** Next: M2 (data binding
and expressions), starting with EPIC 2.

TXT-1 (done, see ADR-010) put the largest risk first and changed the plan in one important way: BiDi
resolution is **our** code, not a library's, so BIDI-1 is new and comes first — it has no dependencies,
is pure managed code with an official conformance suite, and everything that shapes text needs it.

---

## EPIC 1 — Report Schema

Done in M0: report/page/text component/style/position/size contracts, versioning, strict
serializer, round-trip tests, sample.

### SCH-2 — Semantic validation of a report definition

- **Goal:** Reject definitions that are well-formed JSON but meaningless, with messages a designer can show.
- **Scope:** `ReportValidator` in `Reporting.Schema` returning a list of problems (path + message), not
  throwing. Rules: at least one page; page and component sizes > 0 and finite; positions finite;
  component names non-empty and unique per report; font size > 0; non-empty font family.
- **Out of Scope:** Validating expressions or text-template syntax (EPIC 3). Components outside page
  bounds (a warning concept; decide later). JSON Schema file.
- **Acceptance Criteria:** `hello-report.json` validates clean. Each rule has a failing example. All
  problems are reported in one pass, each with a location such as `pages[0].components[2].size`.
- **Tests:** One test per rule; one multi-error test; sample test.
- **Dependencies:** none.

### SCH-3 — Page margins

- **Goal:** Pages have margins; component positions are relative to the content area.
- **Scope:** Optional `margins` (`left/top/right/bottom`, mm, default 0) on Page. Update
  `report-schema.md`. Decide and document whether this is 1.0 (pre-release) or 1.1.
- **Out of Scope:** Mirrored/gutter margins, bands.
- **Acceptance Criteria:** Round-trips; omitted margins = zero; existing sample still loads with
  unchanged meaning.
- **Tests:** Round-trip, defaults, strictness (unknown margin side rejected).
- **Dependencies:** none. LAY-1 never touched components, so margins are LAY-2's concern (positions relative to
  the content area); LAY-2 must land after this or exclude it explicitly.

### SCH-4 — Published JSON Schema for tooling *(outline)*

Generate or hand-write `report-1.0.schema.json` and verify it against the C# model in a test, for
editor IntelliSense and as the contract for the Angular designer's typings. Specify when the
designer epic approaches.

Later (unspecified): bands, tables, images, shapes, borders/backgrounds/padding, vertical alignment,
wrap/`canGrow`, named styles, data source declarations, parameters, first migration.

---

## EPIC 4 — Text Measurement

### TXT-1 — Spike: text stack and PDF backend selection ✅ done (2026-09-20)

Outcome: [ADR-010](adr/ADR-010-text-stack-and-glyph-run-boundary.md) (proposed); evidence and how to
re-run it in [spikes/TextPdfSpike](../spikes/TextPdfSpike/README.md). Decisions: engine-shaped glyph
runs with text + clusters cross the exporter boundary; HarfBuzz shapes; SkiaSharp writes the first
PDFs; PDFsharp rejected for text; QuestPDF excluded. Open follow-ups carried by ADR-010: native-reader
review, Acrobat copy/paste check, Skia font-subsetting/size question, Linux run.

### BIDI-1 — Unicode Bidirectional Algorithm (UAX #9), conformant ✅ done (2026-09-20)

Outcome: `src/Reporting.Text` (`Reporting.Text.Bidi`), documented in [text-layout.md](text-layout.md);
Unicode data and update procedure in [unicode/README.md](../unicode/README.md).
Unicode 18.0.0. Conformance: `BidiTest.txt` 770,241 / 770,241 and `BidiCharacterTest.txt` 91,707 / 91,707,
0 skipped. Differences from the ticket as written, with reasons:

- **New leaf project `Reporting.Text` instead of a namespace inside `Reporting.Layout`**, so that the
  native shaping project can later reference the shaping contracts without seeing the engine
  (architecture.md §4.2).
- **No mirroring flag (L4).** HarfBuzz mirrors by itself when a run is right-to-left, so the flag and
  `BidiMirroring.txt` would have been unused code. L3 and L4 belong to the shaper.
- The API returns **levels and per-line visual runs**, never reordered text; L1 is split between
  paragraph time (separators) and line time (end-of-line whitespace).

### TXT-2 — Production HarfBuzz text shaping ✅ done (2026-09-20)

Outcome: neutral contracts in `Reporting.Text` (`Reporting.Text.Shaping`: `ITextShaper`, `ShapingRequest`,
`ShapedRun`, `ShapedGlyph`, `FontFace`, `FontMetrics`, `GlyphBounds`) and the implementation
`Reporting.Text.HarfBuzz` (`HarfBuzzTextShaper`). Documented in [text-layout.md](text-layout.md) §5 and §8.
Managed binding HarfBuzzSharp **14.2.1.201**, pinned exactly; native engine HarfBuzz **14.2.1** — two
versions, checked independently. What later tickets should know:

- **Results are in font design units** (integers, Y up) plus `Scale`; the conversion to points, to page
  coordinates (Y down) and to millimetres belongs to layout, in one place.
- **A script is required for correct shaping** (without it Arabic does not join). It may be omitted for now,
  in which case HarfBuzz infers it; itemisation will supply it.
- **Language is always explicit** (`"und"` by default); it is never taken from the process culture.
- **A shaped run cannot simply be sliced** at an arbitrary point: measured, and flagged by `UnsafeToBreak`.
- **Bidi mirroring (L4) is done by HarfBuzz** and is covered by a test, as BIDI-1 required.
- The TXT-2 ticket listed RD-1 as a dependency ("shares the font-resource identity"). It turned out not to be
  needed: `FontFace.Id` (content hash + face index) is that identity, and RD-1 can now reference it.
- **Cluster contract:** `ShapedGlyph.Cluster` is an absolute UTF-16 index into the original string, enforced
  by `ShapedRun` itself for any shaper. RD-1's `DrawGlyphRun.clusters` should keep exactly this meaning.
- **Native assets are a deployment concern.** The library references the managed binding only. Windows and
  macOS natives come with it; **every executable deployed to Linux must reference
  `HarfBuzzSharp.NativeAssets.Linux [14.2.1.201]` itself.** This is an acceptance criterion for CLI-1 and for
  the report server. Nothing has been run on Linux or macOS yet.

### ITEM-1 — Itemisation: BidiRun → shaping items ✅ done (2026-09-20)

Outcome: `Reporting.Text.Itemization` (`TextItemizer`, `ItemizationContext`, `ShapingItem`), `FontFace.Supports`
(managed `cmap` reader), pinned Script data, [ADR-012](adr/ADR-012-itemisation-script-data-coverage-and-fallback.md);
described in [text-layout.md](text-layout.md) §4. What later tickets must know:

- **A `BidiRun` is not a shaping run.** Production code shapes `ShapingItem`s: `item.ToShapingRequest(fontSize)`.
- One `TextItemizer` per text; `Itemize(run)` for every BidiRun of every line; items come in LOGICAL order and
  tile the run exactly. Inside a right-to-left run the positioned items go right to left (LAY-1).
- Fonts come **only** from the caller's ordered list; no OS fallback. Uncovered characters become glyph 0.
- Font choice is per word, so a fallback never splits a joined Arabic word when one font can draw it.
- Language is an input (`"und"` by default); the report schema has no language property yet - SCH work.
- Not done: Script_Extensions; a font registry (family/style → `FontFace`); a product default fallback set.
- Side effect: generated Unicode tables are now `static readonly` arrays; the previous `ReadOnlySpan` properties
  allocated on every access in Debug builds (measured), including in BiDi resolution.

### LB-1 — Line breaking (UAX #14) ✅ done (2026-09-23)

Outcome: `Reporting.Text.LineBreaking` (`LineBreakResolver`, `LineBreakResult`, `LineBreakOpportunity`,
`LineBreakKind`) and `Reporting.Layout` (`LineBreaker`, `BrokenLine`, `BreakKind`); four more Unicode 18.0.0 files
pinned under `unicode/18.0.0/` and a third generator; [ADR-013](adr/ADR-013-line-breaking.md) (accepted); described in
[text-layout.md](text-layout.md) §7. Conformance: `LineBreakTest.txt` **19,346 / 19,346**, 0 skipped. What later
tickets must know:

- **Two layers.** Legality (UAX #14, default rules, no tailoring) is in `Reporting.Text` and knows nothing about
  fonts or widths; selection is in `Reporting.Layout` and measures candidates with the same shaping path
  `LineLayout` renders with. `LineBreaker.BreakLines(text, start, length, style, width)` → `BrokenLine`s that
  `LineLayout.LayoutLine` accepts as they are.
- **Break indices are boundaries**: the absolute UTF-16 index where the next line starts; never inside a surrogate
  pair; CR LF is one unit (`HardBreakLength` 2). Line breaking is done on the LOGICAL text; BiDi runs per chosen line.
- **Policy** (ADR-013): the furthest supported legal break that fits; a mandatory break wins as soon as it is reached; if
  nothing fits, the smallest legal segment overflows (`IsOverflowing`) - no prohibited boundary, no cut, no emergency
  breaking; every source character belongs to a line and counts toward its width (trailing spaces included; nothing
  is trimmed).
- **Structural breaks are now UAX #14's** (BK: VT, FF, U+2028, U+2029; CR; LF; NL; CR LF) plus UAX #9's paragraph
  separators (which add U+001C..U+001E); `LineLayout` delegates to them, so VT and FF - "shaped as they are" under
  LAY-1's provisional rule - are hard breaks now. The paragraph wins where the two algorithms disagree.
- **Unicode 18** (UAX #14 revision 57): U+00AD SOFT HYPHEN is HH, U+2012/U+2013 are BA, LB12a is `[^SP HY HH] × GL`;
  the suite exercises both changes (reverting them fails 28 and 9 cases).
- **LB1 default resolution, exactly** (requirement): AI, SG, XX → AL; SA with Mn/Mc → CM, other SA → AL; CJ →
  NS; CB left unresolved for LB20. Focused tests per class, each first checking the unresolved class in the table.
- **Soft hyphen = conditional break** (requirements, ADR-013 §7): layer A reports the Unicode-conformant
  opportunity as `LineBreakKind.ConditionalHyphen`. **Known capability limitation (not a conformance failure):** V1
  width selection does not take it - "the furthest SUPPORTED legal break whose complete presentation can be measured"
  - because language/script-sensitive presentation is not implemented and `shape(source[..SHY])` would under-measure
  (HarfBuzz makes SHY invisible and adds no hyphen). Words whose only breaks are soft hyphens overflow whole.
  `BreakKind.ConditionalHyphen` is kept for the future capability and never produced in LB-1.
- **Amended by LAY-2 (ADR-014):** trailing whitespace - UAX #9 L1's set - now HANGS (Reporting's policy): source and
  glyphs/advances kept, width excluded from fitting and alignment. ADR-013 section 4's "trailing spaces count" is superseded; nothing else changed.
- **Not done, by decision:** dictionary segmentation for Thai/Lao/Khmer, hyphenation (and the conditional-hyphen
  presentation - a later ticket, per language/script), justification, tab stops
  (TAB is still refused by layout), an overflow tailoring, shaping reuse across candidates (`UnsafeToBreak` is that
  hint, not a legality rule), hoisting BiDi/itemisation out of `LayoutLine`'s per-line call.
- **Cost:** O(m × L) shaping per line; measured in Debug with HarfBuzz, 0.9 / 9.9 / 88 ms to break 1 / 10 / 100
  copies of the ticket's Arabic paragraph (2 / 20 / 200 lines). `LayoutLine` re-resolves BiDi and re-itemises the
  whole text per line, which is quadratic (1.3 s to lay out those 200 lines): hoist it when a report needs it.

Later (unspecified): itemisation and font fallback, style-linked fonts, shaping cache,
Arabic-Indic digit substitution, justification/kashida.

---

## EPIC 5 — Layout Engine

### LAY-1 — Static layout of one line of text into DrawGlyphRuns ✅ done (2026-09-23)

The scope was locked down before implementation (2026-09-22): **LAY-1 is the static layout of ONE line whose
range the caller has already chosen** - BiDi visual runs → itemisation → shaping → glyph positioning → `DrawGlyphRun`.
No line breaking, no report, no page. The report-level part of the ticket as first written (`ReportDefinition` → page,
mm → pt, logical alignment, one page per template) is now LAY-2, below.

Outcome: `src/Reporting.Layout` (`LineLayout.LayoutLine(text, start, length, LineStyle, LineArea)` → `LaidOutLine`;
`LineAlignment`), `BidiParagraph.SeparatorLength` in `Reporting.Text`; described in [text-layout.md](text-layout.md) §6.
No ADR: nothing long-lived was decided (fonts and font bytes deliberately stay as they were). What later tickets must
know:

- **It does not break lines.** The caller gives the range; a range that crosses a paragraph separator is refused. A
  line wider than its area is laid out at its real width and reports `Overflows` / `Overflow` - never wrapped, cut,
  scaled or clipped (there is still no clip command).
- **Line box:** the largest ascent / descent / line gap of the fonts on the line, the style's primary font always
  included; `Baseline = Top + Ascent`, `Height = Ascent + Descent`, the line gap reported for whoever stacks lines
  (`next top = Bottom + LineGap`). Font metrics, never ink.
- **Alignment is physical** (`Left` / `Center` / `Right`) and independent of direction; the schema's logical
  `start` / `end` is LAY-2's to resolve. **Units:** one formula, `points = units × FontSize / UnitsPerEm`.
- **Separators:** a structural hard break - a paragraph separator or U+2028 LINE SEPARATOR - at the end of the range
  is accepted and not drawn (its indices stay in the line); one inside the range is refused (more than one line);
  TAB is refused (`NotSupportedException`); every other character is shaped as it is. Since LB-1 the hard breaks are
  UAX #14's (`LineBreakResolver`) plus UAX #9's paragraph separators; VT and FF became hard breaks with it.
- **Fonts:** an `ItemizationContext` (ordered `FontFace`s + language) from the caller; the output names fonts by
  `FontResourceId` only. `Reporting.Rendering` is unchanged: identities, no bytes (ADR-011's question stays open).
  LAY-1 measured what answering it will cost: SHA-256 over a font file is 0.35 ms for the 431 KB Amiri, 26 ms for 20 MB.
- **Dependencies:** `Reporting.Layout` → `Reporting.Text` + `Reporting.Rendering`; no package, no Schema. The
  test project supplies the Linux native HarfBuzz for its end-to-end tests.
- Housekeeping done on the way: every `src` project now has a dependency test (Schema's was missing); two ITEM-1
  allocation tests that failed in about one full-solution run in four were made robust (best of three passes; cause
  measured, text-layout.md §10).

### LAY-2 — Multi-line text layout ✅ done (2026-09-23)

Scope: connect LB-1 and LAY-1 into production multi-line text layout - **no pagination, no
PDF, no ReportDefinition**. Outcome: `TextBoxLayout.LayoutTextBox(text, start, length, LineStyle, LineArea)` →
`LaidOutTextBlock` (`Lines` of LAY-1's `LaidOutLine`, `Width`, `Height`, `Overflows` / `Overflow`); `LaidOutLine`
gained `HangingWidth`; `BidiResult.GetTrailingWhitespaceStart` in `Reporting.Text`;
[ADR-014](adr/ADR-014-multi-line-text-layout.md) (accepted); described in [text-layout.md](text-layout.md) §12. What
later tickets must know:

- **Per text box once:** BiDi, itemisation analysis, UAX #14 opportunities. **Per line:** `LineBreaker.SelectLine`
  (LB-1's rule) returns the range AND the chosen candidate's shaping, which `LineLayout.Place` positions as it is -
  the glyphs a line was measured with are the glyphs it is drawn with, and nothing is shaped twice.
- **Shaping context:** a line boundary is not a shaping-context boundary; a level-run boundary is. Each item's
  context is its BiDi level run (`ShapingRequest.ContextStart` / `ContextEnd`, `BidiResult.GetLevelRun`; UAX #9
  section 3.5), so joining survives a break inside a word (ZWSP) and never crosses into another level run. No
  substring, no inserted character, indices absolute.
- **Trailing whitespace hangs** (Reporting's policy, ADR-014, amends ADR-013 section 4; informed by, not mandated by,
  Unicode guidance): UAX #9 L1's trailing set keeps its source range, L1 levels, glyphs and advances (a space has no
  ink), but its width is excluded from fitting and alignment (`HangingWidth`) - beyond the right edge of an LTR line,
  the left edge of an RTL one. Leading
  whitespace is measured. Nothing is trimmed.
- **Stacking:** next top = `Bottom + LineGap`; "normal" line spacing only (no schema property asks for more); the block
  height excludes a gap after the last line. **Alignment** per line, physical, of the measured width.
- **Structure:** paragraphs and hard breaks as LB-1 (CR LF one separator; separators never drawn); deliberate empty
  lines kept with the primary font's box; a final separator adds no line; empty text is one line.
- **Overflow / soft hyphen:** LB-1's rules, unchanged: the smallest supported segment overflows and the loop always
  advances; SHY breaks are not taken.
- **Cost:** linear - 200 lines in 96 ms (Debug) where break-then-`LayoutLine` per line took 1.5 s. Shaping per
  candidate remains (O(candidates × line length)); reuse across candidates is the next optimisation, when measured.
- **Not done, by decision:** pagination, line-spacing variants, visible discretionary hyphens, a Layer B diagnostics
  API, report/schema integration; the Schema-reference question (architecture.md §4.2 note 4) moves to the ticket
  that first reads a `ReportDefinition`.

### PAG-1 — Pagination of laid-out text ✅ done (2026-09-25)

Scope: split an already-laid-out `LaidOutTextBlock` over page content areas - **no reflow,
no reshaping, no report layout, no PDF**. Outcome: `TextPaginator.Paginate(block, firstPage, continuationPage)` →
`PaginatedTextBlock` (`TextPageSlice`s: page index, area, first line index, moved lines, used / remaining height,
overflow); `PageContentArea(Left, Top, Width, Height)`; `LaidOutLine.MovedTo` (internal);
[ADR-015](adr/ADR-015-pagination-of-laid-out-text.md) (accepted); described in [text-layout.md](text-layout.md) §13.
What later tickets must know:

- **Lines are final.** Pagination holds no shaper, breaker or BiDi resolver; a moved line is translated by
  (area.Left − block left, new top − old top) and keeps everything else (tested field by field; a counting shaper
  proves no shaping).
- **Fit** on line boxes in the block's coordinates (`lines[j].Bottom − lines[i].Top ≤ height`), no tolerance; exact
  fit fits. **The first line on a page** starts at the area top without the previous gap.
- **Progress:** an oversized line is placed alone on its page and reported (`Overflows`); **width:** a block has a
  fixed layout width - areas of that width anywhere horizontally are fine (translated), another width is rejected
  (`ArgumentException`: reflow needed).
- **Empty text** = one slice with one empty line; blank lines take their height.
- **Not done, by decision:** widows/orphans, keep-together, keep-with-next, page breaks, "Page X of Y", headers and
  footers, `RenderedPage` creation - report layout's, around `TextPaginator.PageEnd`.

### RLAY-1 — Report layout: ReportDefinition → RenderedDocument ✅ done (2026-09-25)

Scope: the smallest production path from the persisted schema to a real `RenderedDocument`
- **literal text only; no expressions, data binding, images, tables or PDF**. Outcome: new project `Reporting.Engine`
(`ReportEngine.Render(ReportDefinition, ReportRenderContext)`, `ReportRenderContext` with the shaper, a font set of
`FontMapping(family, bold, italic, fonts)` and a language, `ReportRenderException`) and `tests/Reporting.Engine.Tests`;
[ADR-016](adr/ADR-016-report-engine-composition-boundary.md) (accepted); described in
[rendering-pipeline.md](rendering-pipeline.md) §3.1. What later tickets must know:

- **Boundary:** Engine → Schema, Text, Layout, Rendering; Layout never sees the schema; nothing references the engine.
- **Units:** millimetres → points once, at the engine; engine-owned geometry validated in millimetres before.
- **Fonts:** host font set, exact family names, no OS lookup, no fallback, no synthetic styles; language from the
  context (`"und"`), because the schema has none. The context validates itself when it is built (each mapping as
  layout's `ItemizationContext`, every font loaded by the shaper): `Render` never fails on the host's configuration
  (fixed 2026-11-08).
- **Pages:** component box = text frame (height cut to the page bottom), repeated on continuation pages of the same
  size; only a single-component page may paginate; paint order = schema order; empty report → no pages; blank page →
  one blank page; unsupported components refused.
- **Proof:** Arabic, mixed BiDi and a 4-page Arabic component render exactly as `TextBoxLayout` lays them out, and
  the engine plus pagination add no shaping call (a recording shaper counts them).
- **Not done, by decision:** expressions, data, non-text components, headers/footers, band flow across pages,
  vertical alignment, clipping, overflow diagnostics from `Render`, a schema-level font/language model (SCH work).

Later (unspecified): box model, wrapping + `CanGrow`, containers/bands, images, shapes.

---

## EPIC 7 — RenderedDocument

### RD-1 — RenderedDocument model (minimal) ✅ done (2026-09-20)

Outcome: `src/Reporting.Rendering` (a leaf: references nothing) and [ADR-011](adr/ADR-011-rendered-document-contract.md);
described in [rendering-pipeline.md](rendering-pipeline.md) §6. What later tickets must honour:

- **Unit: points, top-left origin, Y down, `double`.** Millimetres are converted once, in layout
  (`RenderUnits.FromMillimetres`).
- **`DrawGlyphRun` holds FINAL glyph positions** relative to the run's baseline origin. No advances or offsets
  exist in the rendered model; exporters add the origin and draw.
- **Clusters are unchanged from TXT-2**: absolute UTF-16 indices into the original logical string, which the run
  references (shared, never copied, never reordered). Enforced at construction.
- **Font identity is `FontResourceId`** = `sha256:<font file hash>#<face index>`, textually equal to `FontFace.Id`
  (`FontResourceId.Parse(fontFace.Id)`); exporters must verify resolved bytes with `Matches`.
- **Open, for PDF-1 to settle (LAY-1 deliberately left it):** where the font BYTES come from at export time
  (document resource table vs. a font source passed to the exporter). The model carries identities only. One input
  for that decision, measured in LAY-1: verifying bytes against an identity (SHA-256 of the file) costs 0.35 ms for
  the 431 KB Amiri and 26 ms for a 20 MB font - cheap once per font, not free once per document.
- Commands today: `DrawGlyphRun`, `DrawLine`, `DrawRectangle`. `ClipArea` was not needed yet and was not added.
- It is an in-memory contract: no serializer, no version. A wire format for a remote viewer is RD-3.

### RD-2 — Remaining primitive commands *(outline)*

`DrawImage`, `DrawPath`, scoped `ClipArea` (`DrawLine` and `DrawRectangle` exist since RD-1), each added
with the first layout feature that emits it and the PDF support that draws it.

### RD-3 — RenderedDocument serialization for viewers *(outline)*

Needed by EPIC 10. Format and transport to be designed then.

---

## EPIC 8 — PDF Export

### PDF-1 — PDF exporter for text ✅ done (2026-11-06)

Outcome: new project `Reporting.Export.Pdf` (`PdfExporter.Export(document, fontFiles[, output], options)`,
`PdfExportOptions { Title, Created, Modified }`, `PdfExportException`) and `tests/Reporting.Export.Pdf.Tests` (PdfPig
and PDFium as readers); [ADR-017](adr/ADR-017-pdf-export-with-skia.md) (accepted). What later tickets must know:

- **Fonts travel next to the document** (ADR-011 option b): each `FontResources` id is resolved to the supplied file
  that `Matches`; missing file, face or glyph id → `PdfExportException`, never a substitute. Unused files are ignored.
- **Skia paints only**: positioned text runs with UTF-8 text and UTF-8 cluster offsets; no shaping, no font lookup by
  name. `DrawLine` / `DrawRectangle` and empty documents are refused.
- **Deterministic**: no clock is read; dates only from the options, written in UTC (Skia appends the machine's offset;
  the exporter rewrites it, same length, checked - ADR-017 §4). Byte-identical across runs, renders and threads.
- **Measured**: hello-report = 215,373 bytes; **Skia does not subset** - the whole font is embedded, deflated (Amiri:
  431,116 → 212,954 bytes). Page sizes are rounded to whole points by Skia (A4 → 595 × 842); content stays exact from
  the top-left.
- **Text layer, measured** (ADR-017 §5): PDFium recovers every character, including harakat; PdfPig everything except
  the base letters of mark clusters (it ignores /ActualText). Pure-Latin lines extract exactly; pure-Arabic lines
  exactly in PDFium for the tested lines, with one pinned counter-example where PDFium splits a line (xpdf exact).
- **Still open:** the native-reader review and opening the PDF in Acrobat / Chrome / a Linux viewer (manual).

Original ticket:


- **Goal:** `RenderedDocument` → PDF bytes for documents containing `DrawGlyphRun`. (There is no clip command;
  LAY-1 leaves overflow visible and reports it.)
- **Scope:** New `src/Reporting.Export.Pdf` referencing **only** `Reporting.Rendering` and SkiaSharp
  (ADR-010 §3). Skia is used strictly as a glyph painter: `SKTextBlobBuilder.AllocatePositionedTextRun`
  with glyph ids, positions, the run's UTF-8 text and clusters. `SKShaper` / `DrawShapedText` /
  SkiaSharp.HarfBuzz are **not** referenced. Typefaces are created from the document's font resources
  (bytes), never by family name. Pages with correct size; colour; deterministic output (fixed
  creation/modification dates supplied by options).
- **Out of Scope:** Images, vector shapes, metadata beyond title, PDF/A, attachments, encryption,
  links, tagging, font subsetting work, controlling emission order (not possible with Skia; see ADR-010).
- **Acceptance Criteria:** hello-report renders to a PDF that opens in Acrobat, Chrome and a Linux
  viewer; Arabic is joined and ordered correctly (reviewed by a native reader once; afterwards guarded
  by tests). Text layer, as established by TXT-1: **every source character is recoverable** by PdfPig
  and PDFium; **pure-Arabic and pure-Latin lines extract exactly** in PDFium; mixed-direction lines are
  *not* required to extract in logical order (reader-side limitation, documented in ADR-010). Same
  input → byte-identical output. The project cannot see `Reporting.Schema` (dependency test). The
  output size with one embedded font is measured and recorded.
- **Tests:** Structural tests (page count/size, font embedded, character recall, exact extraction of
  single-direction lines) using PDF readers in the *test* project only; determinism test; dependency
  test. The verification helpers in `spikes/TextPdfSpike/Verify.cs` show how, but are not reused as is.
- **Dependencies:** RD-1, TXT-1 ✅. RLAY-1 ✅ for the end-to-end test (a real `RenderedDocument` from a report).

### CLI-1 — `reporting render` command ✅ done (2026-11-06)

Outcome: new `apps/Reporting.Cli` (assembly `reporting`; `ReportingCli.Run(args, stdout, stderr)`) and
`tests/Reporting.Cli.Tests` (in process and as a process). Decisions for this ticket:

- **Fonts are mapped explicitly on the command line**: `--font "Family[:bold][:italic]=file"`. Family is the schema's
  `fontFamily`, compared exactly; repeating a style adds fallbacks in the order given; one file may serve several
  styles (loaded and embedded once). No family name is read from font files, no default font, no system font
  (ADR-016). Every font file is loaded by the shaper before rendering, so a non-font file is an input error naming it.
- **The acceptance command carries `--font`**, because no font is implicit:
  `reporting render --template samples/hello-report.json --output hello.pdf --font "Noto Naskh Arabic:bold=tests/assets/fonts/Amiri/Amiri-Regular.ttf"`.
- **Exit codes**: 0 written; 1 an input cannot be used or the report cannot be rendered/exported (schema error,
  missing font, ...); 2 malformed command line (with usage). Nothing is written unless the whole PDF was produced.
  `--data` is a usage error with a clear message until EPIC 2. `--verbose` prints the HarfBuzz and Skia native versions.
- **Argument parsing is hand-rolled**: one command and five options do not justify `System.CommandLine`.
- PDF title = the report's name; no dates, so the same command writes the same bytes.
- *(Fixed 2026-11-08)* A blank option value (`--template ""`, `--font "A=  "`) is a usage error and a path
  the file system cannot represent an input error - never a crash. The PDF is written to a temporary file in the
  output's directory and moved over the output in one rename: an existing file is replaced by the complete PDF or
  left as it was, and the temporary file is removed on failure. (A failure in the middle of the write cannot be
  injected by the tests; the guarantee comes from writing to a separate file.)

Original ticket:


- **Goal:** The milestone command works end to end.
- **Scope:** New `apps/Reporting.Cli`: `reporting render --template <file> --output <file.pdf>
  [--data <file>] [--font <file>]…`. Composition root wiring engine + shaper + PDF exporter. As an
  executable it references `HarfBuzzSharp.NativeAssets.Linux` at the binding's exact version (see
  text-layout.md, "Deployment"), and logs `HarfBuzzTextShaper.NativeVersion` in verbose output.
  Fonts: `--font` files become `FontFace`s; how a style's family + bold + italic selects among them is LAY-2's
  decision (explicit mapping or registry), and the CLI just feeds it. Non-zero exit code and a readable message for
  schema/validation errors. `--data` is accepted but
  may only be used once EPIC 2 lands (clear message until then). Argument parsing: hand-rolled or
  `System.CommandLine` — justify the dependency in the PR.
- **Out of Scope:** Other commands, config files, watch mode, packaging as a dotnet tool.
- **Acceptance Criteria:** `reporting render --template samples/hello-report.json --output hello.pdf`
  creates the PDF; an invalid template prints the schema error and returns non-zero.
- **Tests:** Process-level smoke test for success and for an invalid template.
- **Dependencies:** LAY-1, PDF-1.

Later (unspecified): images, shapes, metadata, PDF/A, compression tuning, large-document streaming.

---

## Later epics (outlines only)

**EPIC 2 — Data Binding.** `Reporting.Data`: uniform read-only view over JSON and object graphs,
path resolution, collection enumeration, defined behaviour for missing paths. First ticket after M1.

**EPIC 3 — Expression Engine.** Tokenizer, parser, AST, evaluator, the explicit embedding syntax for text (e.g. `{{ … }}`) with its escaping and versioning rules, function
whitelist, resource limits, error model. See expression-language.md for decisions to take.

**EPIC 6 — Pagination.** The "what fits / what remains" protocol; page header/footer; data band
splitting; repeating table header; `KeepTogether`, `PageBreakBefore/After`; Page X of Y via deferred
emission.

**EPIC 9 — Arabic / RTL.** Not a late epic: its foundations are in TXT-1/TXT-2 (M1). This epic
collects what goes beyond basic correctness: font fallback, Arabic-Indic digits, Hijri dates,
kashida justification, RTL table column order, a golden-image regression suite reviewed by an
Arabic reader.

**EPIC 10 — Viewer.** RenderedDocument serialization; canvas renderer; paging, zoom, search, print.

**EPIC 11 — Angular Designer.** Plain-data report model + command stack (undo/redo), canvas,
toolbox, property panel, data dictionary, report tree; preview via the engine. Requires SCH-4.

**EPIC 12 — Desktop Designer.** Evaluate a desktop shell for the Angular designer; local engine access.

**EPIC 13 — Report Server.** ASP.NET Core host: REST API, template storage, rendering endpoints;
later auth, scheduling, multi-tenancy. A composition root — no engine logic.

**EPIC 14 — SDKs.** NuGet packaging and API review of the engine; Angular SDK around the viewer/server.

**EPIC 15 — Data Connectors.** One project per provider implementing `Reporting.Data` abstractions;
connection/credential model; query parameters. Supersedes ADR-006 when started.

## Housekeeping (small, unscheduled)

- ~~Architecture tests enforcing the dependency diagram (ADR-008).~~ Done with LAY-1: every project under `src/` has a
  test for its references in its own test project. A new project brings its test with it.
- CI pipeline (build + test on Windows and Linux) — Linux matters early because of native text libraries.
- Decide the schema-stability policy at first public release (report-schema.md §5).
- `git init`, licence file and contribution notes.
