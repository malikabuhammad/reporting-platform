# Rendering Pipeline

Status: **design only.** Nothing in this document is implemented yet except the input contract
(`ReportDefinition`). It records the intended shape so the first engine tickets pull in one direction.
Types and names here are provisional; the tickets that implement them make them final.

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

1. **Itemization** — split into runs by script, direction and font (font fallback happens here:
   an Arabic font rarely contains Latin glyphs and vice versa).
2. **BiDi** — Unicode Bidirectional Algorithm (UAX #9), with the base direction from the style.
3. **Shaping** — characters → positioned glyphs (Arabic joining forms, ligatures, marks). This
   requires a real shaping engine (HarfBuzz-class). Reversing strings or mapping to presentation
   forms is explicitly rejected (ADR-007).
4. **Line breaking** — UAX #14 opportunities + measured advances → lines. Lines are broken in
   *logical* order and reordered to *visual* order per line.
5. **Metrics** — ascent/descent/line gap from the font, giving line height and box height (`CanGrow`).

The layout engine owns an **interface** describing what it needs (measure/shape this text with this
font). The implementation lives in an infrastructure project with the native dependency. The
interface traffics in our own types only (font identity, glyph id, advance, offset) — never in a
library's types (ADR-008).

Consequence: measuring and drawing use *the same shaped glyphs*. The engine does not measure with
one library and hope the exporter's text drawing comes out the same width.

**What the TXT-1 spike established (see ADR-010).** These five steps are separate responsibilities and
a shaping library provides exactly one of them:

| Responsibility | Provided by |
|---|---|
| BiDi resolution (UAX #9) | our own managed code — **implemented** in `Reporting.Text` (BIDI-1), passing every case of Unicode's two conformance files |
| Itemisation / font fallback | our own code; the shaper returns glyph 0 for missing characters and does no fallback |
| Shaping | HarfBuzz (via HarfBuzzSharp), one run in one direction with one script and one font — **implemented** (TXT-2): `ITextShaper` in `Reporting.Text`, `HarfBuzzTextShaper` in `Reporting.Text.HarfBuzz` |
| Measurement | arithmetic on shaper output: run width = Σ advances (font units × size / unitsPerEm); ascent, descent, line gap from the font's extents |
| Line-break opportunities (UAX #14) | our own managed code; the shaper only contributes `unsafe-to-break` flags, which say whether a line can be cut out of an already shaped run or must be reshaped |

Two measured facts to design around: the shaped width of a line differs from the sum of its glyphs'
nominal widths (GPOS), so text **cannot be measured without shaping it**; and passing a mixed-direction
paragraph to the shaper as one RTL run emits its LTR segments (Latin identifiers, numbers) in the wrong
visual order, because the whole buffer was treated as one RTL run — so **BiDi must run before shaping**.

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

### Shape (conceptual)

```text
RenderedDocument
├── Resources            fonts (identity + font program bytes), images (bytes + format)
└── Pages[]
    ├── Size
    └── Commands[]       in paint order (painter's model: later commands draw on top)
        ├── DrawGlyphRun    one directional run on one line in one font (ADR-010):
        │                   font ref, size, colour, baseline origin,
        │                   glyphs[]   glyph id + position          <- authoritative for drawing
        │                   text       the run's characters, logical order
        │                   clusters[] per glyph: index into text   <- makes the text layer possible
        │                   bidiLevel, logicalIndex (runs are stored in visual order)
        ├── DrawImage       resource ref + destination rectangle
        ├── DrawLine        from, to, stroke
        ├── DrawRectangle   rect, fill, stroke
        ├── DrawPath        move/line/curve/close segments, fill, stroke
        └── ClipArea        push/pop a clipping rectangle (scoped)
```

Coordinates: origin top-left of the page, y downwards, one unit for the whole model (proposed:
points, the natural unit of fonts and PDF; the layout engine converts from the schema's
millimetres). To be fixed by the ticket that introduces the model.

### Why DrawGlyphRun carries glyphs *and* text *and* clusters

Decided by ADR-010 on the evidence of the TXT-1 spike, not by intuition:

- **Glyphs** because the engine has already shaped and measured the text. If the exporter received a
  string, it would have to shape again with possibly different results — for Arabic this means
  wrong joining, different widths, overflowing boxes — and a backend without a shaper (PDFsharp
  draws Arabic as isolated left-to-right letters) could not be used at all. A `DrawGlyphRun` is always
  a single line, single font, single direction. Exporters need zero text intelligence. The spike drove
  three unrelated PDF backends from the same neutral runs and got identical pages.
- **Original text and clusters** because glyph ids are not characters. In the spike, a PDF written from
  glyph ids alone lost about half of its characters on extraction (a medial م has no Unicode value of
  its own); with text and clusters every character was recovered by every extractor. Text-based
  consumers (HTML, Excel, accessibility, a browser-shaped viewer fallback) use `text` and ignore glyphs.
- **What this cannot fix:** the *order* in which a PDF reader returns mixed-direction text is decided by
  the reader's own heuristics. Chromium's PDFium is exact for pure-Arabic lines but flips Arabic word
  order on mixed lines and can mangle separated numbers inside RTL lines. An own writer with full
  control produced the same results as Skia, so this is a documented limitation, not an exporter bug.
  Related rule for exporters: never wrap whole mixed-direction lines in `/ActualText` — readers then
  apply their BiDi heuristics a second time.

### Allowed to contain

Geometry, colours, stroke/fill descriptions, glyph runs, original text, resource references, raw
resource bytes (font files, encoded images), page sizes, and later: links/bookmarks/semantic tags
expressed in neutral terms.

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

An exporter is a function `RenderedDocument → bytes`. The PDF exporter maps commands to PDF content
streams and embeds (subsetted) fonts from `Resources`. Because `DrawGlyphRun` is glyph-based, the PDF
backend must support drawing by glyph id with embedded fonts — a key criterion when the PDF library
is chosen (see backlog, EPIC 8).

Viewers are the same idea with a canvas instead of a file.
