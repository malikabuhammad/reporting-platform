# Backlog

Near-term work is specified as small tickets. Later epics are intentionally only outlined: the
architecture will learn from the first slices, and detailed tickets written now would be fiction.

## Milestones

| Milestone | Outcome | Status |
|---|---|---|
| **M0 — Foundation** | Docs, ADRs, schema contracts, round-trip tests, `hello-report.json` | ✅ done |
| **M1 — Hello World PDF** | `reporting render --template hello-report.json --output hello.pdf` produces a PDF with correctly shaped Arabic + Latin text | next |
| M2 — Data-bound report | Expressions + JSON data; a single-page invoice | |
| M3 — Paginated Arabic invoice | Table band, multi-page, repeating header, page numbers, logo | |

**M1 is a thin vertical slice through five epics**, not one epic completed. Its tickets, in
recommended order:

```text
TXT-1 ✅ → BIDI-1 ✅ → TXT-2 ✅ → RD-1 ✅ → ITEM-1 ✅ → LB-1 → LAY-1 → PDF-1 → CLI-1      (SCH-2, SCH-3 can run in parallel)
```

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
- **Dependencies:** none. Must land before LAY-1 is *finished* or be explicitly excluded from it.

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
`Reporting.Text.HarfBuzz` (`HarfBuzzTextShaper`). Documented in [text-layout.md](text-layout.md) §5-6.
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

### LB-1 — Line-break opportunities (UAX #14) *(outline — needed for wrapping, after M1)*

Own managed implementation in `Reporting.Text`, same approach as BIDI-1 and ITEM-1. It will measure candidate
lines by taking their visual BidiRuns, itemising them (`TextItemizer`) and shaping the items. Data: `LineBreak.txt` (plus the East Asian
width / emoji data the rules need) added to `unicode/`, generated table, all of `LineBreakTest.txt` as the
acceptance test. Breaks are found in logical order;
candidate lines are measured by shaping; `unsafe-to-break` decides between slicing a shaped run and
reshaping. Specify when text wrapping is scheduled.

Later (unspecified): itemisation and font fallback, style-linked fonts, shaping cache,
Arabic-Indic digit substitution, justification/kashida.

---

## EPIC 5 — Layout Engine

### LAY-1 — Static layout of text components into a RenderedDocument

- **Goal:** `ReportDefinition` (static text only) → `RenderedDocument`, establishing the engine's
  public entry point and the measure → paginate → emit shape, with the trivial rule "everything fits".
- **Scope:** `Reporting.Layout` + `Reporting.Core` (or `Reporting.Engine`, see architecture.md §4.2).
  One output page per page definition. For each text component: shape via TXT-2, apply horizontal
  alignment (logical → physical using direction), convert mm → pt in one place, position the
  baseline from font metrics, emit `DrawGlyphRun` commands - i.e. the production `ShapedRun -> DrawGlyphRun`
  transformation (scale design units to points, flip Y, walk the pen once, `FontResourceId.Parse(font.Id)`; the
  test helper in `ShapingToRenderingTransferTests` shows the contract, not the implementation). Clipping to the
  component box needs a clip command that does not exist yet: either add it here or leave overflow visible and
  say so. Decide where font bytes travel (ADR-011, open question 1). `text` is
  plain text and is drawn exactly as written (braces included).
- **Out of Scope:** Wrapping, growing, expressions, data, bands, real pagination, margins unless
  SCH-3 has landed.
- **Acceptance Criteria:** hello-report produces 1 page of A4 size in points with `DrawGlyphRun`
  commands whose origin reflects `center` alignment; `start` resolves to the right edge for RTL.
  Layout tests run with a **fake** text measurer (no native dependency).
- **Tests:** Alignment × direction matrix with a fake measurer; unit conversion; text containing
  braces is emitted verbatim; one integration test with the real shaper.
- **Dependencies:** RD-1, TXT-2.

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
- **Open, for LAY-1 / PDF-1 to settle:** where the font BYTES come from at export time (document resource table
  vs. a font source passed to the exporter). The model carries identities only.
- Commands today: `DrawGlyphRun`, `DrawLine`, `DrawRectangle`. `ClipArea` was not needed yet and was not added.
- It is an in-memory contract: no serializer, no version. A wire format for a remote viewer is RD-3.

### RD-2 — Remaining primitive commands *(outline)*

`DrawImage`, `DrawPath`, scoped `ClipArea` (`DrawLine` and `DrawRectangle` exist since RD-1), each added
with the first layout feature that emits it and the PDF support that draws it.

### RD-3 — RenderedDocument serialization for viewers *(outline)*

Needed by EPIC 10. Format and transport to be designed then.

---

## EPIC 8 — PDF Export

### PDF-1 — PDF exporter for text

- **Goal:** `RenderedDocument` → PDF bytes for documents containing `DrawGlyphRun` (+ clip).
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
- **Dependencies:** RD-1, TXT-1 ✅. (LAY-1 for the end-to-end test.)

### CLI-1 — `reporting render` command

- **Goal:** The milestone command works end to end.
- **Scope:** New `apps/Reporting.Cli`: `reporting render --template <file> --output <file.pdf>
  [--data <file>] [--font <file>]…`. Composition root wiring engine + shaper + PDF exporter. As an
  executable it references `HarfBuzzSharp.NativeAssets.Linux` at the binding's exact version (see
  text-layout.md, "Deployment"), and logs `HarfBuzzTextShaper.NativeVersion` in verbose output.
  Non-zero exit code and a readable message for schema/validation errors. `--data` is accepted but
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

- Architecture tests enforcing the dependency diagram (ADR-008). A second core project now exists
  (`Reporting.Text`), so this is due with the next ticket that adds a project reference.
- CI pipeline (build + test on Windows and Linux) — Linux matters early because of native text libraries.
- Decide the schema-stability policy at first public release (report-schema.md §5).
- `git init`, licence file and contribution notes.
