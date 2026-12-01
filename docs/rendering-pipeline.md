# Rendering Pipeline

Status: the two contracts at the ends of the pipeline are **implemented** - `ReportDefinition`
(`Reporting.Schema`) and `RenderedDocument` (`Reporting.Rendering`, ticket RD-1, ADR-011) - and so is the whole
text layer ([text-layout.md](text-layout.md)): UAX #14 line breaking and width-constrained line selection
(`LineBreaker`, LB-1), the layout of each chosen line into `DrawGlyphRun`s (`LineLayout`, LAY-1), and multi-line text
layout - a range of text into a block of stacked lines (`TextBoxLayout`, LAY-2), and the pagination of such a block
over page content areas (`TextPaginator`, PAG-1). **PAG-1 paginates already-laid-out lines; it never reflows or
reshapes text.** The report engine (`Reporting.Engine`, RLAY-1, §3.1) turns a `ReportDefinition` of literal text into
a real `RenderedDocument`, and the PDF exporter (`Reporting.Export.Pdf`, PDF-1, §7) writes it as a PDF. Data binding,
expressions, components other than text, report-flow pagination (bands) and every other exporter are still design only; where this document describes those, names are provisional.

```text
ReportDefinition + Runtime Data
        │
   1. Data binding
   2. Expression evaluation
   3. Layout (measure)
   4. Pagination
   5. Command emission
        │
        ▼
  RenderedDocument ──► exporters / viewers
```

## 1. Data binding

**Input:** runtime data (JSON text or in-memory objects). **Output:** a uniform, read-only view that
can answer "what is `Invoice.Customer.Name`?" and "enumerate `Invoice.Items`".

Why a uniform view: the rest of the engine must not care whether data came from JSON, a POCO graph,
or (much later) a database connector. V1 supports exactly JSON and in-memory objects (ADR-006).

Rules: paths are case-sensitive or not — *to be decided once, in the Data ticket, and documented*;
a missing path is a defined, reportable condition (not a `NullReferenceException`); access to object
data is limited to public properties of the supplied object graph — no method calls, no statics, no
reflection beyond property reads (this is part of the expression sandbox, ADR-004).

## 2. Expression evaluation

Text with embedded expressions such as `"Total: {{ Quantity * Price }}"` is parsed once per report and evaluated per
data row. See [expression-language.md](expression-language.md). The evaluator returns typed values;
formatting to text happens with an explicit culture supplied by the caller of the engine.

## 3. Layout (measure)

**Input:** components with evaluated content. **Output:** boxes with final sizes.

This is where text stops being a string. The text layer has its own document, [text-layout.md](text-layout.md);
in short, for every text box the engine needs:

1. **BiDi** — Unicode Bidirectional Algorithm (UAX #9) over the paragraph, with the base direction from the style;
   per line, directional runs in visual order.
2. **Itemisation** — each directional run is split into items of one script, one language and one exact font
   (font fallback happens here, from an explicit ordered font list: an Arabic font rarely has every Latin glyph
   and vice versa). A BidiRun is a direction boundary, not a shaping run.
3. **Shaping** — characters → positioned glyphs (Arabic joining forms, ligatures, marks). This
   requires a real shaping engine (HarfBuzz-class). Reversing strings or mapping to presentation
   forms is explicitly rejected (ADR-007).
4. **Line breaking** — UAX #14 opportunities + measured advances → lines. Lines are broken in
   *logical* order and reordered to *visual* order per line. Breaking and shaping interact: measuring a
   candidate line means itemising and shaping it, so steps 1-4 iterate per line (BiDi levels and the
   itemiser's analysis are computed once per text).
5. **Metrics** — ascent/descent/line gap from the font, giving line height and box height (`CanGrow`).

The layout engine depends on an **interface** describing what it needs (shape this text with this font; the font's
metrics): `ITextShaper`, which lives in `Reporting.Text` so that the native project can implement it without seeing the
engine (architecture.md §4.2). The implementation lives in an infrastructure project with the native dependency. The
interface traffics in our own types only (font identity, glyph id, advance, offset) — never in a
library's types (ADR-008).

**Implemented so far (LAY-1, LB-1, LAY-2):** all five steps for a text box. `TextBoxLayout.LayoutTextBox`
(Reporting.Layout) runs BiDi, the itemisation analysis and UAX #14 once for the box; then, per line,
`LineBreaker` chooses the logical range - candidates measured by the production shaping path, the furthest supported
legal break that fits (a soft-hyphen break is reported but not taken until its presentation exists), overflow instead
of illegal breaks, trailing whitespace hanging (Reporting's policy, ADR-014) - and `LineLayout` places that candidate's shaped runs: a line box from
font metrics, physical alignment, `DrawGlyphRun`s at final positions in points; finally the lines are stacked. The
canonical order is therefore:

```text
Paragraph
  ↓ BiDi                                             once per text box      (Reporting.Text.Bidi)
  ↓ LB opportunities (UAX #14)                       once per text box      (Reporting.Text.LineBreaking)
  ↓ candidate width selection using shaping          per line               (Reporting.Layout.LineBreaker)
  ↓ selected logical line
  ↓ visual BidiRuns → itemisation → HarfBuzz         the chosen candidate's shaping, reused
  ↓ static horizontal layout                                                (Reporting.Layout.LineLayout)
  ↓ vertical line stacking                                                  (Reporting.Layout.TextBoxLayout)
  ↓ LaidOutTextBlock
```

Line breaking happens in logical order, before per-line reordering; no visual string is ever split, and every line is
shaped with context bounded by its BiDi level run, not by the line (ADR-014): a line boundary is not a
shaping-context boundary; a level-run boundary is. Nothing about components, pages or millimetres exists yet: the
block reports its height and never splits across pages. text-layout.md §6, §7 and §12 have the rules.

Consequence: measuring and drawing use *the same shaped glyphs*. The engine does not measure with
one library and hope the exporter's text drawing comes out the same width.

**What the TXT-1 spike established (see ADR-010).** These five steps are separate responsibilities and
a shaping library provides exactly one of them:

| Responsibility | Provided by |
|---|---|
| BiDi resolution (UAX #9) | our own managed code — **implemented** in `Reporting.Text` (BIDI-1), passing every case of Unicode's two conformance files |
| Itemisation / font fallback | our own code - **implemented** (ITEM-1, ADR-012): `TextItemizer` in `Reporting.Text` splits each BidiRun into `ShapingItem`s by script (pinned Unicode data), font (coverage from the font's `cmap`, explicit ordered fallback list, no OS fallback) and language |
| Shaping | HarfBuzz (via HarfBuzzSharp), one run in one direction with one script and one font — **implemented** (TXT-2): `ITextShaper` in `Reporting.Text`, `HarfBuzzTextShaper` in `Reporting.Text.HarfBuzz` |
| Measurement | arithmetic on shaper output: run width = Σ advances (font units × size / unitsPerEm); ascent, descent, line gap from the font's extents |
| Line-break opportunities (UAX #14) | our own managed code; the shaper only contributes `unsafe-to-break` flags, which say whether a line can be cut out of an already shaped run or must be reshaped |

Two measured facts to design around: the shaped width of a line differs from the sum of its glyphs'
nominal widths (GPOS), so text **cannot be measured without shaping it**; and passing a mixed-direction
paragraph to the shaper as one RTL run emits its LTR segments (Latin identifiers, numbers) in the wrong
visual order, because the whole buffer was treated as one RTL run — so **BiDi must run before shaping**.

### 3.1 The report engine (RLAY-1, ADR-016)

`ReportEngine.Render(ReportDefinition, ReportRenderContext) → RenderedDocument` in `Reporting.Engine`, the one project
that knows both the schema and the pipeline. The context carries the host's `ITextShaper`, its font set - (family,
bold, italic) → ordered `FontFace`s, no OS lookup, no implicit fallback - and the shaping language (`"und"` default).
The context is validated when it is built: each mapping becomes layout's `ItemizationContext` (language tag, at most
255 fallbacks) and every font is loaded once by the shaper, so a host's configuration fails at construction
(`ArgumentException`) and `Render` throws only `ReportRenderException`, for problems of the report itself.

```text
ReportDefinition
  ↓
Reporting.Engine
  ↓
schema geometry mm → pt
  ↓
TextBoxLayout
  ↓
TextPaginator
  ↓
RenderedPage
  ↓
RenderedDocument
```

- **Units:** page sizes and component geometry convert from millimetres to points once, as the engine reads them
  (`RenderUnits.FromMillimetres`, 72 / 25.4); the engine validates its geometry in millimetres first (finite, positive
  sizes, non-negative heights, origin on the page, box not past the right edge).
- **Text components:** style → `LineStyle` (fonts from the font set, size in points, colour channel by channel, base
  direction, logical start/end resolved to physical left/right by direction); text → `TextBoxLayout` at the component's
  box in points → `TextPaginator` with the box, cut to the page's bottom, as the frame of this page and of every
  continuation page (same frame, same physical page size).
- **Pages:** a schema page with no component is one blank page; components paint in schema order, overlaps
  unresolved; a single-component page may continue onto further physical pages right after it; several components
  must all fit, else `ReportRenderException`. An empty report has no pages. Unsupported components are refused.
- **Document:** `new RenderedDocument(pages)`, which collects the distinct font identities its runs use.

RLAY-1 limits, stated: literal `TextComponent` only (text shown exactly as written, braces included) - no
expressions, no data binding, no images, no tables, no lines or rectangles, no headers or footers (PDF is PDF-1's, §7). A page that
holds several components must fit on one physical page; only a single-component page may paginate. The schema has no
language (the context supplies one, `"und"` by default) and fonts come from a host-supplied font set.

## 4. Pagination

**Input:** the measured flow. **Output:** the same content assigned to physical pages.

Pagination is a core engine responsibility, not an exporter feature and not a post-process over
draw commands (once content is a flat list of commands, "keep these rows together" is unanswerable).

The design that lets behaviours arrive incrementally without a rewrite:

> Every layoutable element answers one question: *"Here is the space remaining on this page. What
> part of you fits, and what is left over?"*

- A static text box: fits entirely or not at all.
- A data band: fits N rows; the remainder continues on the next page.
- A growing text box: may split between lines (later; initially it is atomic).

Each future feature is then a local rule in that negotiation, not a new pass over the document:

| Feature | Where it lands |
|---|---|
| Automatic page breaks | The page loop: remainder non-empty → new page. |
| Repeating page header/footer | Page loop reserves space and re-emits them for each new page. |
| Repeating table header | The table's continuation re-emits its header first. |
| Dynamic row height / `CanGrow` | Measure step (§3) — pagination just sees a taller box. |
| `KeepTogether` | The element answers "nothing fits" unless all of it fits (with an escape if it never can). |
| `PageBreakBefore` / `After` | The element answers "nothing fits" once / forces an empty remainder of space. |
| Group headers/footers | Containers in the flow, with keep-with-next rules. |
| Page X of Y | §5. |

The first implementation (hello world) has exactly one rule: everything is static and fits. The
*shape* above is what must be respected, so that rule two does not require deleting rule one.

**Implemented for text blocks (PAG-1, ADR-015).** `TextPaginator.Paginate(block, firstPage, continuationPage)`
answers the question above for a laid-out text block: greedy whole lines, fitted on line boxes; the first line of a
page at the area's top, without the previous gap; a line too tall for an empty page placed and reported; the block's
layout width required (another left edge is fine: lines are translated). It never re-breaks or reshapes: lines are
translated, glyphs untouched. The result is
page slices, not `RenderedPage`s - report layout owns physical pages, headers, footers and "Page X of Y". The pipeline:

```text
TextBoxLayout
  ↓
LaidOutTextBlock
  ↓
TextPaginator
  ↓
PaginatedTextBlock
  ↓
future report/page layout
  ↓
RenderedPage
  ↓
RenderedDocument
```

Not yet: keep-together, widows/orphans, keep-with-next, page breaks, bands, tables - each a rule around the paginator's
choice of a page's last line, added with the report features that need it. The report engine (§3.1) is the first
producer of `RenderedPage`s from page slices.

## 5. Command emission, and why it is a separate step

Pagination produces positioned boxes per page. Only then are they turned into draw commands.

The reason is **"Page X of Y"**: `Y` is unknown until pagination has finished. With emission as a
separate, final step, page-number expressions are evaluated when `Y` is known, and nothing needs to
be patched after the fact. The constraint that follows: a box whose text depends on the total page
count must not influence pagination (it is laid out in a fixed-size box). This is how established
report engines behave, and it avoids a layout that never converges.

## 6. RenderedDocument

### Why it exists

Without an intermediate form, every exporter would walk the `ReportDefinition` and re-implement
binding, expressions, text layout and pagination — each slightly differently. PDF and the on-screen
viewer would disagree about where page 2 starts. `RenderedDocument` makes pagination and layout
happen **once**; every output is then a dumb, faithful drawing of the same result.

It also gives the engine a testable output: layout tests assert on commands and coordinates, not on
bytes of a PDF.

### Who creates it, who consumes it

- **Created by** the engine only (layout + pagination, final emission step).
- **Consumed by** exporters (PDF first), viewers (web/desktop draw the commands on a canvas), and
  tests. Later it is serializable so a server can send pages to a web viewer.
- Consumers **never** see `ReportDefinition`, data or expressions. `Reporting.Export.Pdf` references
  only `Reporting.Rendering`.

### Shape (implemented — `src/Reporting.Rendering`, ADR-011)

```text
RenderedDocument                        immutable; an in-memory engine contract, NOT a file format
├── FontResources[]                     each FontResourceId the document needs, once, in a stable order
└── Pages[]
    └── RenderedPage
        ├── Width, Height               points, > 0
        └── Commands[]                  paint order: a later command draws over an earlier one
            ├── DrawGlyphRun            finished text (below)
            ├── DrawLine                X1, Y1, X2, Y2, StrokeWidth (> 0), Color
            └── DrawRectangle           X, Y, Width, Height, Fill?, Stroke?, StrokeWidth   (fill, stroke or both)
```

**One unit: points** (1/72 inch), `double`, origin at the page's top-left corner, **Y down**. No second unit,
no DPI, no pixels anywhere in the model. The schema's millimetres (ADR-009) are converted exactly once, in
layout (`RenderUnits.PointsPerMillimetre` = 72 / 25.4). Why points: ADR-011.

The command set is **closed** and deliberately tiny. `DrawImage`, `DrawPath`, clipping, links and so on are
added by the tickets that first need them. There is no table or text-box command: layout reduces those to
these primitives.

### DrawGlyphRun: text that is already finished

```text
ShapedRun                  design units, Y up, advances + offsets, FontFace          (Reporting.Text)
   │
   │  Layout owns this transformation: scale to points, flip Y, walk the pen ONCE,
   │  place the run on the page, convert the font identity. Nobody else does.
   ▼
DrawGlyphRun               points, Y down, FINAL positions, FontResourceId           (Reporting.Rendering)
   │
   ├── PDF
   ├── Viewer
   └── Print
```

> **Exporters draw glyph ids at already-determined positions. They do not shape or reflow text.**
> No BiDi, no HarfBuzz, no line breaking, no kerning, no justification, no re-measuring — and no
> `ReportDefinition`. An exporter needs no text library at all.

```text
DrawGlyphRun
├── Font            FontResourceId   sha256:<hash of the font file>#<face index> — identity by CONTENT
├── FontSize        points
├── OriginX/Y       start of the run's baseline on the page
├── Color
├── Direction       INFORMATION ONLY (extraction, accessibility, selection, debugging) — never a licence
│                   to reorder, mirror or reshape: the glyphs are already where they belong
├── SourceText      REFERENCE to the paragraph's original LOGICAL string; shared, never copied, never reordered
├── SourceStart/Length   the UTF-16 range of it that this run draws
├── AdvanceWidth    where the run ends (positions alone cannot say where the last glyph ends)
└── Glyphs[]        GlyphId · X · Y · Cluster
                    draw glyph i at (OriginX + X[i], OriginY + Y[i]); that addition is all a consumer computes
```

- **Positions are final.** Advances, kerning and GPOS offsets are already applied; they do not exist in this
  model. Pen-walking is where PDF, viewer and print would drift apart, so layout does it once for everybody.
  Positions are relative to the run origin because that is what a PDF text matrix or a canvas text blob takes,
  and it lets layout move a finished run without touching its glyphs.
- **Clusters keep the shaping contract, unchanged:** the absolute UTF-16 index, into the original logical
  string, of the first code unit of the glyph's cluster — never a glyph index, a run-relative index, a code
  point count or an index into a visual string. `SourceStart <= Cluster < SourceStart + SourceLength`; never
  on the low half of a surrogate pair; monotonic in the run's direction. The constructor enforces it, exactly
  as `ShapedRun` does, so the mapping survives HarfBuzz → layout → RenderedDocument → exporter intact.
  `GetClusterRange(glyphIndex)` gives an exporter the characters behind a glyph — what PDF-1 needs for
  ToUnicode / ActualText.
- **The logical text is authoritative.** All runs of a paragraph share one string instance (strings are
  immutable, so that is safe and costs a reference). No visual-order string exists. The logical order of the
  runs on a line is recovered by sorting on `SourceStart`.
- **The font must be the font.** Glyph ids mean nothing in another font. `FontResourceId` is derived from the
  font's content, and `FontResourceId.Matches(bytes)` lets an exporter *detect* that it resolved the wrong
  file. The document carries identities only; the bytes are handed to the exporter next to it (ADR-017 §2).

**Validation happens once, at construction:** finite coordinates, page sizes > 0, stroke widths > 0, glyph ids
0..65535, a non-default font id, valid source ranges, and the cluster rules above. Consumers never validate.
Everything is immutable afterwards (collections are copied in and exposed as immutable arrays/spans), so one
document can be cached and exported to several formats from several threads at once.

### Allowed to contain

Today: page sizes, geometry, colours, stroke/fill descriptions, glyph runs, references to the original
logical text, and font *identities*. Later, when a feature needs them: images, paths, clipping, and
links/bookmarks/semantic tags expressed in neutral terms. Whether raw resource bytes (font files, encoded
images) travel inside a serialized document is still open (ADR-011); in process, font files travel next to it
(ADR-017).

### Must never contain

| Never | Why |
|---|---|
| Types from any PDF, graphics, imaging or font library | ADR-003/008: one exporter's library would become every consumer's dependency. |
| References back to `ReportDefinition` components, bands, expressions or data rows | Consumers would start re-interpreting the report; the "layout happens once" guarantee dies. (Neutral, optional *tags* for interactivity may come later.) |
| Unresolved content (expressions, "page X of Y" placeholders) | The document is final. Exporters do not evaluate anything. |
| Exporter-specific instructions (PDF operators, HTML snippets) | It must remain exporter-neutral. Exporter options are passed to the exporter. |
| Layout intent (`CanGrow`, `KeepTogether`, alignment) | Those are inputs to layout; here only results exist. |
| Machine-dependent references (font *names* to be resolved at export, file paths) | The document must render identically anywhere: it carries or references exact font programs. |

## 7. Exporters and viewers

An exporter is a function `RenderedDocument → bytes`. Because `DrawGlyphRun` is glyph-based, a backend only has to
draw glyph ids with an embedded font at given positions - no text library.

**The PDF exporter** (`Reporting.Export.Pdf`, PDF-1, [ADR-017](adr/ADR-017-pdf-export-with-skia.md)):

```csharp
byte[] pdf = PdfExporter.Export(document, fontFiles, new PdfExportOptions { Title = "Invoice" });
```

- **Fonts:** each of `document.FontResources` is resolved to the supplied file that `FontResourceId.Matches`, loaded
  from bytes with its face index; every glyph id is checked against the font. Missing → `PdfExportException`.
- **Drawing:** one Skia positioned text run per `DrawGlyphRun` (glyph ids, positions from layout, the run's UTF-8 text
  and UTF-8 cluster offsets, which give PDF readers the characters behind contextual forms). Skia's canvas has the
  model's coordinates (points, top-left, Y down). No shaping, no reordering, no font lookup by name.
- **Not yet:** lines, rectangles (refused), images, clipping, subsetting (the whole font is embedded, deflated), PDF/A,
  tagging, links. Page sizes are whole points (Skia); positions are exact from the top-left.
- **Deterministic:** no clock; dates only from the options, written in UTC; byte-identical for identical input.

Viewers are the same idea with a canvas instead of a file.
