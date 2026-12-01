# ADR-016: Reporting.Engine — the schema/rendering composition boundary, and the V1 page rules for text

## Status

Accepted — 2026-11-06 (proposed 2026-09-25, ticket RLAY-1). Settles architecture.md §4.2 note 4 (Core vs Engine, and where the Schema
reference goes). Builds on ADR-008 (no infrastructure in core models), ADR-009 (millimetres in the schema), ADR-011
(points in the rendered model), ADR-014 (text blocks) and ADR-015 (pagination).

## Context

Until RLAY-1 nothing read a `ReportDefinition` into pages. The text engine (`Reporting.Layout`) works in points on
explicit inputs and deliberately has no schema reference; `Reporting.Rendering` is a dependency-free output contract.
The first integration must decide where schema knowledge lives, where millimetres become points, how the schema's
font names become font bytes, and what a text component does when it does not fit - without inventing report-flow
semantics (bands, headers, keep rules) that later tickets own.

## Decision

1. **`Reporting.Engine` is the composition boundary.** A new project, the only one that knows both the schema and
   the pipeline. It references `Schema`, `Text`, `Layout` and `Rendering`, and nothing references it (tests enforce
   both). `Reporting.Layout` stays schema-independent; `Reporting.Rendering` stays dependency-free. The planned
   `Reporting.Core` is not created: "Core" suggests the innermost layer, this is the outermost.
   The engine interprets the schema, converts units, dispatches components, resolves styles and fonts, and calls
   layout and pagination; it implements no text algorithm and no output format. Entry point:
   `ReportEngine.Render(ReportDefinition, ReportRenderContext) → RenderedDocument`.
2. **Millimetres become points once, at the engine boundary.** Page sizes and component positions/sizes are converted
   with `RenderUnits.FromMillimetres` (72 / 25.4) as the engine reads them; everything below is points (ADR-009,
   ADR-011). Font sizes are already points in the schema. Engine-owned geometry is validated in millimetres, before
   conversion: finite numbers, positive page sizes and component widths, non-negative heights, a component origin on
   the page, and a box that does not extend past the page's right edge (its width is the layout width).
3. **Fonts come from a host-supplied font set.** `ReportRenderContext` maps the schema's (family, bold, italic) - family
   compared exactly - to an ordered `FontFace` list (primary, then explicit fallbacks). An unmapped style is an error:
   no OS lookup, no implicit fallback, no synthetic bold or italic. The language is the context's (`"und"` by default):
   the schema has none. *(Clarified 2026-11-08:)* the context is **validated when it is built** -
   each mapping becomes layout's `ItemizationContext` (its rules for the language tag and the number of fallbacks) and
   every font is loaded once by the shaper - so a configuration the pipeline would reject is an `ArgumentException`
   from the context's constructor, and `Render` reports only problems of the report (`ReportRenderException`).
4. **A component's box is its text frame; continuation repeats the frame.** The width is the layout width; the height
   is the room on the page, cut to the page's bottom edge when the box extends past it. Text that needs more room is
   paginated by `TextPaginator` with the same frame on continuation pages of the same physical size. Text is never
   shrunk, clipped, truncated or given an ellipsis.
5. **Only a page with a single text component may paginate (V1).** With several components on a schema page, each must
   fit its box on one physical page; otherwise rendering fails with a `ReportRenderException` naming the component.
   Flowing several components across pages needs report-flow rules (bands) that do not exist yet.
6. **Paint order is schema order.** Components are laid out independently at their own positions and painted in the
   order they are listed; overlaps are not resolved. Within a component, lines and runs keep layout's order.
7. **Pages and documents.** A report without pages renders as a document without pages; a schema page without
   components as one blank page of its size; physical pages follow schema order, each page's continuations right after
   it. An unsupported component type is refused, never skipped. The document's font resources are the distinct
   identities its runs use, collected by `RenderedDocument` itself in stable order.

### Rejected

| Alternative | Why not |
|---|---|
| Report layout inside `Reporting.Layout` with a Schema reference | The text engine would depend on the input format; every layout test and future host of text layout would see the schema. |
| A `Reporting.Core` "everything" project | Invites unrelated code; the name misleads about direction. |
| Converting millimetres in `Reporting.Layout` or per use | Two places to convert means two chances to disagree; the schema/engine boundary is the one place that sees both units. |
| Resolving fonts by family name from the OS or a built-in default | Output would depend on the machine (ADR-010, determinism boundary). |
| Continuation pages that copy the page's other components | Invents band/header semantics; V1 refuses the case instead. |
| Clipping, shrinking or truncating text that does not fit | Loses content silently; pagination with a repeated frame is explicit. |
| Silently skipping unknown components | A partially rendered report that looks complete. |

## Consequences

- `Reporting.Engine` is the future home of data binding and expressions orchestration; `Reporting.Data` and
  `Reporting.Expressions` will be referenced by it, not by `Reporting.Layout`.
- The schema lacks language, vertical alignment and robust font descriptions; the context supplies the language and
  the font set today. A schema-level answer is a later SCH ticket.
- Layout's overflow reports (horizontal overflow of unbreakable content, vertical overflow of a line taller than a
  frame) are not surfaced by `Render`, which returns only the `RenderedDocument`; a diagnostics channel is future work.
- PDF-1 consumes the `RenderedDocument` and needs the font bytes for its `FontResources` from the host (ADR-011's open
  question 1), not from the document.
