# Architecture

Status: foundation (milestone M0). This document describes the target architecture and marks clearly
what exists today and what is only planned. Decisions with long-term consequences are recorded as
ADRs in [adr/](adr/).

## 1. What we are building

A standalone reporting product (comparable in concept to Stimulsoft Reports): a report *template* plus
runtime *data* produce a paginated *document* that can be viewed and exported. Eventually the product
includes designers, viewers, a server, SDKs and connectors.

We get there in small vertical slices. The first meaningful milestone is not a designer, it is:

```text
report.json + data.json  →  Reporting Engine  →  output.pdf
```

Everything in this document is shaped by one question: *what must be true so that every later part
of the product can be added without rewriting the engine?*

## 2. The central pipeline

```text
Report Definition (JSON)  +  Runtime Data
            │
            ▼
      Data Binding          resolve "Invoice.Items" against JSON / objects
            │
            ▼
    Expression Engine       evaluate "{{ Quantity * Price }}" safely
            │
            ▼
      Layout Engine         measure text (shaping, BiDi, wrapping), size and place boxes
            │
            ▼
    Pagination Engine       split the flow over physical pages, repeat headers, page numbers
            │
            ▼
     RenderedDocument       exporter-neutral pages of draw commands
            │
     ┌──────┴───────┬──────────────┐
     ▼              ▼              ▼
 PDF exporter    Viewer      future exporters
```

Details of each stage: [rendering-pipeline.md](rendering-pipeline.md).

There are two contracts in this picture, and they are the two most important types in the product:

| Contract | Role | Who writes it | Who reads it |
|---|---|---|---|
| **ReportDefinition** | The *input* contract: what the report is. | Designers, SDK users, people with a text editor | The engine |
| **RenderedDocument** | The *output* contract: what every page looks like. | The engine (layout + pagination) | Exporters and viewers |

Everything left of `ReportDefinition` (designers) and everything right of `RenderedDocument`
(exporters, viewers) can be replaced, multiplied or built by another team without touching the
engine. That is the whole point of having exactly these two seams. See
[ADR-002](adr/ADR-002-designer-and-engine-are-separate.md) and
[ADR-003](adr/ADR-003-exporters-consume-rendered-document.md).

## 3. What the engine must never depend on

The engine (everything between the two contracts, plus the contracts themselves) must be independent
of: Angular, any desktop UI, ASP.NET Core, PDF libraries, databases, storage and authentication.

Why this is a hard rule and not a preference:

- The same engine must run inside a CLI, a server, a desktop shell and a customer's own .NET
  application (the SDK). Any host-specific dependency breaks at least one of them.
- PDF libraries, font/shaping libraries and database drivers are the parts most likely to be swapped
  (licensing, platform support, bugs). If their types appear in our models, swapping them is a rewrite.
- Determinism. A report must render identically on a developer laptop, a Linux container and a
  customer's server. Every ambient dependency (installed fonts, current culture, a database
  connection) is a source of "renders differently in production".

See [ADR-008](adr/ADR-008-no-infrastructure-in-core-models.md).

## 4. Projects

### 4.1 What exists today

```text
src/Reporting.Schema            ReportDefinition model, versioning, JSON (de)serialization
src/Reporting.Text              Unicode text algorithms (BiDi UAX #9, itemisation, line breaking UAX #14), font coverage, neutral shaping contracts
src/Reporting.Text.HarfBuzz     the HarfBuzz implementation of ITextShaper - the only project that sees HarfBuzzSharp
src/Reporting.Rendering         the OUTPUT contract: RenderedDocument, pages, DrawGlyphRun / DrawLine / DrawRectangle
src/Reporting.Layout            multi-line text layout (TextBoxLayout): line selection (LineBreaker), line layout (LineLayout: BiDi runs -> items -> shaping -> DrawGlyphRuns), vertical stacking; pagination of laid-out blocks (TextPaginator)
src/Reporting.Engine            the report engine: ReportDefinition -> RenderedDocument (schema interpretation, mm -> pt, fonts, layout + pagination orchestration)
src/Reporting.Export.Pdf        the first exporter: RenderedDocument + font files -> PDF bytes (SkiaSharp as a glyph painter) - the only project that sees SkiaSharp
tests/Reporting.Schema.Tests    round-trip, versioning, strict-reading, sample tests, dependency rule
tests/Reporting.Text.Tests      official Unicode conformance suites, table verification, regression, fuzz
tests/Reporting.Text.HarfBuzz.Tests   shaping, BiDi -> shaping integration, goldens, resource ownership, version pins
tests/Reporting.Rendering.Tests  invariants of the output contract; cluster + font identity transfer from shaping
tests/Reporting.Layout.Tests    line breaking, line and text-box layout and pagination with a fake shaper (exact numbers); the real pipeline end to end with HarfBuzz; two layout goldens; dependency rule
tests/Reporting.Engine.Tests    report definitions through the engine with HarfBuzz: units, styles, fonts, pagination, refusals, Arabic, mixed BiDi, the sample; two document goldens; dependency rules
tests/Reporting.Export.Pdf.Tests  reports -> engine -> PDF, read back with PdfPig and PDFium: pages, sizes, positions, colour, fonts, text layer, determinism, refusals, the sample; dependency rules
apps/Reporting.Cli              `reporting render`: the composition root wiring engine + HarfBuzz + PDF exporter; reads files, writes the PDF
tests/Reporting.Cli.Tests       the tool in process (arguments, font set, exit codes) and as a process (smoke tests); dependency rules
tests/assets/fonts/             the pinned, redistributable test font (Amiri, OFL)
unicode/                        pinned Unicode Character Database files + the table generator
spikes/                         throw-away experiments (not in the solution)
```

`Reporting.Schema`, `Reporting.Text` and `Reporting.Rendering` reference nothing but the .NET base class library
and do not reference each other. `Reporting.Text.HarfBuzz` references `Reporting.Text` and the pinned managed HarfBuzzSharp binding only;
platform-native asset packages belong to executables, never to a library. `Reporting.Layout` references exactly
`Reporting.Text` and `Reporting.Rendering` - no package, no shaping library (it receives an `ITextShaper` from its
host) and never `Reporting.Schema`. `Reporting.Engine` references `Schema`, `Text`, `Layout` and `Rendering`, no
package, and nothing references it (ADR-016). `Reporting.Export.Pdf` references `Reporting.Rendering` and the pinned
managed SkiaSharp binding only - it cannot see the schema, the text stack, layout or the engine - and nothing in `src/`
references it (ADR-017). Every one of these rules is checked by a test in
the project's own test project. Empty placeholder projects
were deliberately **not** created: an empty project documents nothing, but it does add build time,
and it invites code to be put there "because the project exists". Each project below is created by
the first ticket that has real code for it.

### 4.2 Planned projects and the reason each one is separate

A project boundary is only worth its cost when it *enforces a dependency rule the compiler can
check*. Each planned project exists for such a rule:

| Project | Responsibility | May reference | Boundary it enforces |
|---|---|---|---|
| `Reporting.Schema` ✅ | Report definition model, versioning, JSON format | nothing | The contract shared with designers/SDKs carries no engine or infrastructure code. |
| `Reporting.Data` | Uniform read access to runtime data (JSON, in-memory objects); path resolution | nothing | Data access knows nothing about reports or rendering. Future connectors plug in here. |
| `Reporting.Expressions` | Tokenizer → parser → AST → safe evaluator | `Reporting.Data` (value model) | The expression language is testable in isolation, and cannot reach layout, I/O or hosts. |
| `Reporting.Text` ✅ | Unicode text algorithms in pure managed code: BiDi resolution (UAX #9), itemisation (script / font / language, ADR-012), line-break opportunities (UAX #14, ADR-013), font coverage from `cmap`, and the shaping *interface* with its neutral types. See [text-layout.md](text-layout.md). | nothing | Text algorithms are testable alone against Unicode's conformance suites, and the native shaping project can reference this small leaf instead of the whole layout engine. |
| `Reporting.Rendering` ✅ | The `RenderedDocument` model: pages of `DrawGlyphRun` / `DrawLine` / `DrawRectangle` in points, font *identities* (`FontResourceId`) — **model only**, immutable, no serializer (ADR-011) | nothing | Exporters and viewers can reference the output contract *without* referencing the engine. |
| `Reporting.Layout` ✅ | Text layout and pagination in points; drives the text pipeline. `TextPaginator`, pagination of a laid-out block over page content areas without reflow (PAG-1); `TextBoxLayout`, multi-line text layout of one text box (LAY-2) - built on `LineBreaker`, width-constrained line selection measured by shaping (LB-1), and `LineLayout`, the layout of one line (LAY-1) | `Text`, `Rendering` - never `Schema` (ADR-016) | Layout depends on abstractions for fonts/shaping, never on a native library, and never on the input format. |
| `Reporting.Engine` ✅ (RLAY-1) | The public entry point: definition (+ data, later) → `RenderedDocument`. Schema interpretation, mm → pt, component dispatch, style and font resolution, layout and pagination orchestration, page assembly | `Schema`, `Text`, `Layout`, `Rendering`; `Data`, `Expressions` when they exist | Hosts get one small API; schema knowledge stays out of the text engine; no text algorithm or output format lives here. Replaces the planned `Reporting.Core` (note 4). |
| `Reporting.Export.Pdf` ✅ (PDF-1) | `RenderedDocument` + the font files → PDF bytes; SkiaSharp strictly as a glyph painter (ADR-010 §3, ADR-017) | `Reporting.Rendering` + SkiaSharp | The PDF library is reachable from exactly one project. It cannot see `ReportDefinition`, shaping or layout at all. |
| `apps/Reporting.Cli` ✅ (CLI-1) | `reporting render --template … --output … --font "Family[:bold][:italic]=file"…` | `Engine`, `Export.Pdf`, `Text.HarfBuzz` (+ `Schema`, `Text` for their types); the Linux natives | The composition root: the only place where engine and infrastructure meet. Nothing references it. |

Differences from the initially proposed structure, and why:

1. **`Reporting.Rendering` is defined as the *model*, not "the renderer".** The name could be read as
   "the thing that renders". If layout code and the `RenderedDocument` model lived in one project,
   the PDF exporter would have to reference the layout engine (and transitively the schema and the
   expression engine) just to see `DrawGlyphRun`. Keeping the model in its own dependency-free project
   is what makes ADR-003 compiler-enforced instead of a convention.
2. **Pagination starts inside `Reporting.Layout`, not in its own project.** Layout and pagination are
   one algorithm seen from two sides (a box is measured *against the space left on the page*). A
   project boundary between them would need a wide, chatty interface and would solve no dependency
   problem. If pagination grows large it becomes a namespace, and only a project if a real rule appears.
3. **An additional infrastructure project for text will be needed** (working name
   `Reporting.Text.HarfBuzz` or similar) that implements the measurement/shaping interface owned by
   `Reporting.Layout`. Correct Arabic requires a real shaping engine, which is a native dependency
   and therefore must sit *outside* the core, exactly like the PDF library. The TXT-1 spike confirmed
   the need (HarfBuzz via HarfBuzzSharp, ADR-010); the project is created by ticket TXT-2, not before. See [ADR-007](adr/ADR-007-arabic-rtl-is-a-core-requirement.md).
   *Refined by BIDI-1:* the backlog originally placed BiDi inside `Reporting.Layout`. It went into a new
   leaf project, **`Reporting.Text`**, instead, and the shaping interface will follow it there. The rule
   this boundary enforces: `Reporting.Text.HarfBuzz` must implement an interface without being able to
   see reports, data, expressions or layout. Had the interface lived in `Reporting.Layout`, the native
   project would reference the whole engine. A second benefit is practical: 860,000 conformance cases
   and a 15 MB data set belong to a project that does one thing.
   *RD-1:* `Reporting.Rendering` does **not** reference `Reporting.Text`, although a `DrawGlyphRun` is made from
   a `ShapedRun`. The font identity (`FontResourceId`) and the cluster contract are defined again, independently,
   in the output contract, and tests keep the two definitions in agreement. The alternative - one shared type -
   would have made every exporter see the shaping contracts. Layout is the only project that knows both models.
   *ITEM-1:* itemisation went into `Reporting.Text`, not into a project of its own: it needs nothing but Unicode
   data and the `FontFace` it already finds there, so a new project would have enforced no rule. It references no
   shaping library - font coverage is read from the font's `cmap` in managed code (ADR-012).
4. **`Reporting.Core` naming concern.** In many codebases "Core" means the innermost layer that
   everything depends on; here it is the outermost engine layer that depends on everything. When the
   project is created, consider `Reporting.Engine`. Nothing depends on this decision today.
   *LAY-1: not created, and `Reporting.Layout` was started without a reference to `Reporting.Schema`.* The first
   layout slice is one line of text in points; it has no report to read and no entry point to offer. The report
   layout (definition → lines → pages) is the ticket that decides whether it lives in `Reporting.Layout` with a
   Schema reference, or in Core/Engine. Nothing outside this repository depends on the choice.
   *LAY-2: still undecided, on purpose.* Multi-line text layout (`TextBoxLayout`) is a text-engine concern with explicit
   inputs (text, `LineStyle`, area in points) and needs no schema, so it went into `Reporting.Layout` with the same
   references (Text, Rendering). The Schema question moves to the ticket that first reads a `ReportDefinition`.
   *PAG-1: pagination started inside `Reporting.Layout`, as note 2 planned.* `TextPaginator` works on layout results
   only (no shaper, no schema) and produces page slices, not `RenderedPage`s, so `Reporting.Rendering` is unchanged.
   *RLAY-1: decided - `Reporting.Engine`, and `Reporting.Layout` never references the schema* (ADR-016). The report
   engine is its own project above Layout; it is the first producer of `RenderedPage`s.
5. **Test projects are created together with the project they test**, not in advance.

### 4.3 Dependency diagram (target)

Arrows mean "references". Anything not drawn is forbidden.

```text
                         apps/Reporting.Cli                 (composition root)
                          │               │                  └──► Reporting.Text.HarfBuzz ──► [shaping library]
                          ▼               ▼                          (implements ITextShaper of Reporting.Text)
                   Reporting.Engine  Reporting.Export.Pdf ──► [PDF library]
         ┌──────┬───────┼───────┬──────────┐   │
         ▼      ▼       ▼       ▼          ▼   ▼
  Reporting  Reporting  Reporting.Layout  Reporting.Rendering
   .Schema   .Expressions   │      │           ▲
                │           │      └───────────┘
                ▼           ▼
          Reporting.Data  Reporting.Text        BiDi, itemisation, line breaking, shaping contracts
   (the engine also references Reporting.Text directly; Expressions and Data do not exist yet)
```

Rules that fall out of the diagram:

- `Schema`, `Data`, `Text` and `Rendering` are leaves. They reference nothing.
- `Export.Pdf` cannot reach `Schema`. "ReportDefinition → PDF library" is impossible to write.
- Third-party libraries appear only at the outer edge (`Export.*`, `Reporting.Text.*`, apps).
- Future hosts (report server, desktop shell) sit next to the CLI as additional composition roots.
- Future designers are not in this diagram at all: they only share the JSON format of `Reporting.Schema`.

### 4.4 Today

```text
Reporting.Schema.Tests ──► Reporting.Schema ──► (BCL only)
Reporting.Text.Tests   ──► Reporting.Text   ──► (BCL only)
Reporting.Rendering.Tests ──► Reporting.Rendering ──► (BCL only)      (the tests also reference Reporting.Text)
Reporting.Text.HarfBuzz.Tests ──► Reporting.Text.HarfBuzz ──► Reporting.Text
                                          └──► HarfBuzzSharp [14.2.1.201], managed binding only, pinned exactly
Reporting.Layout.Tests ──► Reporting.Layout ──► Reporting.Text, Reporting.Rendering        (no package, no Schema)
                  └──► Reporting.Text.HarfBuzz (+ the Linux native assets)   for its end-to-end tests only
Reporting.Engine.Tests ──► Reporting.Engine ──► Reporting.Schema, Reporting.Text, Reporting.Layout, Reporting.Rendering
                  └──► Reporting.Text.HarfBuzz (+ the Linux native assets)   the tests are its composition root
(native assets are supplied by executables: see text-layout.md, "Deployment: native HarfBuzz library")
```

## 5. Cross-cutting design rules

**The report definition is data, not behaviour.** No scripts, no event handlers, no code-behind. The
only "logic" a definition contains is expressions in our own safe language
([ADR-004](adr/ADR-004-safe-expression-language.md)). This is what makes it safe for a multi-tenant
server to render a report uploaded by a tenant.

**One format for every client.** Web designer, desktop designer, server, SDK and CLI all read and
write the same versioned JSON ([ADR-001](adr/ADR-001-versioned-json-report-schema.md),
[ADR-005](adr/ADR-005-web-and-desktop-share-one-schema.md)).

**RTL and Arabic are part of every design decision** ([ADR-007](adr/ADR-007-arabic-rtl-is-a-core-requirement.md)).
In practice: text is never "a string with a width"; it is shaped, BiDi-ordered glyph runs produced by
a real shaping engine. Alignment in the schema is logical (`start`/`end`). Coordinates stay physical.

**Determinism.** Rendering takes its culture, time zone, "now" and fonts as explicit inputs. The
engine never reads `CultureInfo.CurrentCulture`, `DateTime.Now` or the OS font list implicitly.

**Units.** Report geometry is in millimetres; font sizes in points
([ADR-009](adr/ADR-009-geometry-in-millimetres.md)).

**No speculative abstractions.** An interface is introduced when there are two implementations or a
dependency boundary to protect — not before. There is no `IReportService`.

**Target framework.** `net10.0` (current LTS). The schema library uses `System.Text.Json` features
introduced in .NET 9 (strict nullable handling, out-of-order polymorphic metadata). If customers
need the SDK on older runtimes, multi-targeting `Reporting.Schema` is feasible via the
`System.Text.Json` NuGet package; this is deferred until someone actually needs it.

## 6. How the later products attach

None of this is built now. It is listed to show that the seams are sufficient.

| Product | Attaches to | Notes |
|---|---|---|
| Web designer (Angular) | The JSON format of `ReportDefinition` | Edits a plain JSON document model. Never contains the engine. Preview = ask the engine (server) for a `RenderedDocument`. |
| Desktop designer | Same designer, hosted in a desktop shell | Same schema by construction (ADR-005). |
| Web / desktop viewer | `RenderedDocument` (serialized) | Draws commands on a canvas; no layout logic in the viewer. |
| Report server (ASP.NET Core) | `Reporting.Core` + exporters | Another composition root. Storage, auth, scheduling and tenancy live here, never in the engine. |
| .NET SDK | `Reporting.Core`, `Reporting.Schema` | Essentially the NuGet packaging of the engine. |
| Angular SDK | Server REST API + viewer | |
| Exporters (Excel, HTML, …) | `RenderedDocument` | One project each, each with its own third-party dependency. |
| Data connectors | `Reporting.Data` abstractions | One project per provider; drivers never enter the core. |

## 7. Known risks and open questions

Tracked so they are decided deliberately, by a ticket, rather than by accident.

1. **Text stack — decided by evidence in [ADR-010](adr/ADR-010-text-stack-and-glyph-run-boundary.md)
   (accepted; spike: `spikes/TextPdfSpike`).** The engine shapes text (HarfBuzz) and hands exporters glyph runs
   with text and clusters; SkiaSharp writes the first PDFs; PDFsharp and QuestPDF are rejected. What
   remains a risk: we must own two Unicode algorithms because no credible .NET package exists — BiDi
   (UAX #9) is **done** and passes all 861,948 official conformance cases (BIDI-1); line breaking
   (UAX #14, Unicode 18) is **done** and passes all 19,346 (LB-1, ADR-013); itemisation (ITEM-1) and production shaping (TXT-2) are **done**; results are reproducible for
   pinned Unicode data, pinned font bytes, an explicit fallback order and a pinned HarfBuzz — see "Determinism boundary" in text-layout.md; two native libraries enter at the product's edge (Linux CI
   early); Skia appears to embed whole fonts (≈200 KB per font per PDF); and copy/paste order of
   mixed-direction text in Chromium viewers is imperfect for reasons no producer can fix.
2. **Designer fidelity.** A browser cannot measure text the way the engine does. The designer canvas
   will be an approximation; true preview must come from the engine. This has to be accepted early,
   or the engine's text stack must be made to run in the browser (WASM) — an expensive path.
3. **"Page X of Y"** requires the total page count, which is only known after pagination. The
   pipeline therefore separates *pagination* from *command emission* (see rendering-pipeline.md §5).
4. **Font determinism.** The engine needs an explicit font source (registered font files), not the OS
   font list, or output differs between machines. *LAY-1:* layout takes an ordered list of exact `FontFace`s (bytes)
   from its caller and names fonts in its output by content identity; no registry exists yet, and where font bytes
   travel at export time is still ADR-011's open question.
5. **Bands vs. free placement.** The schema currently allows components directly on a page. Bands
   will be introduced as container components, which keeps today's documents valid (see
   report-schema.md §7).
