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
TXT-1 ✅ → BIDI-1 ✅ → RD-1 → TXT-2 → LAY-1 → PDF-1 → CLI-1      (SCH-2, SCH-3 can run in parallel)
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

### TXT-2 — Single-line text shaping behind a core-owned interface

- **Goal:** The layout engine can obtain shaped, measured glyph runs for one line of text without
  referencing any third-party library.
- **Scope:** In `Reporting.Text` (next to BiDi, see architecture.md §4.2): the shaping interface and its
  plain result types, following the neutral model proven in the spike (`Neutral.cs`): glyph id, cluster, advance, offset, unsafe-to-break;
  run = text range + bidi level + glyphs; line metrics = ascent, descent, line gap. One call shapes
  **one run** (one direction, one font) with the paragraph as context. New infrastructure project
  `Reporting.Text.HarfBuzz` implementing it with HarfBuzzSharp: font loaded from bytes via an explicit
  font registry; font memory owned and pinned by the wrapper (the spike hit an access violation
  otherwise); work in font units and scale by size / unitsPerEm. It references `Reporting.Text` only.
  A line = `BidiResult.GetVisualRuns(...)` → shape each run in its own direction; mirroring (L4) and mark
  ordering (L3) are left to HarfBuzz, and a test must prove brackets come out mirrored in RTL runs.
  Test font: Amiri (OFL), already vetted in `spikes/TextPdfSpike/assets/fonts/`.
- **Out of Scope:** Line breaking/wrapping, font fallback across fonts (glyph 0 is reported, not
  fixed), bold/italic synthesis, system font discovery, caching, any Skia reference.
- **Acceptance Criteria:** Pure-Latin, pure-Arabic and mixed strings produce runs in correct visual
  order; glyph ids show joining occurred (`محمد` → 2904, 2906, 4487, 1678 with Amiri 1.002); widths and
  metrics equal the spike's `measurement.txt`; identical results on Windows and Linux.
  `Reporting.Text` still has no package reference.
- **Tests:** Golden tests on glyph ids/advances/clusters for the TXT-1 strings; a stress test that
  shapes across forced GCs (guards the native-lifetime bug); a dependency test on `Reporting.Text`.
- **Dependencies:** BIDI-1, RD-1 (shares the font-resource identity).

### LB-1 — Line-break opportunities (UAX #14) *(outline — needed for wrapping, after M1)*

Own managed implementation in `Reporting.Text`, same approach as BIDI-1: `LineBreak.txt` (plus the East Asian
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
  baseline from font metrics, clip to the component box, emit `DrawGlyphRun` commands. `text` is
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

### RD-1 — RenderedDocument model (minimal)

- **Goal:** The exporter-neutral output contract exists, in its own dependency-free project.
- **Scope:** New `src/Reporting.Rendering` + tests. `RenderedDocument`, `RenderedPage` (size),
  font resource (identified by content hash + the font program bytes), `DrawGlyphRun` exactly as
  specified in ADR-010 §1 (font ref, size, colour, baseline origin, glyphs with positions, the run's
  original text, per-glyph clusters, bidi level, logical index), `DrawRectangle` and `ClipArea` only if LAY-1 needs
  them. Fix and document the coordinate system and unit (proposal: points, top-left origin).
  Update rendering-pipeline.md from "proposed" to "decided" where applicable.
- **Out of Scope:** `DrawImage`, `DrawLine`, `DrawPath` (added by the tickets that first need them),
  serialization of the document, semantic annotations.
- **Acceptance Criteria:** Project references nothing but the BCL. A document can be constructed in
  a test by hand. No type in the model mentions PDF, schema components or expressions.
- **Tests:** Construction/invariants (e.g. a command cannot reference a font resource that is not
  in the document); dependency test (no project/package references).
- **Dependencies:** TXT-1 ✅ (the spike drove three PDF backends from this shape; see `Neutral.cs`).

### RD-2 — Remaining primitive commands *(outline)*

`DrawLine`, `DrawRectangle` (fill/stroke), `DrawImage`, `DrawPath`, scoped `ClipArea`, each added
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
  [--data <file>] [--font <file>]…`. Composition root wiring engine + shaper + PDF exporter.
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
