# ADR-003: Exporters consume RenderedDocument, not ReportDefinition

## Status

Accepted — 2026-09-19

## Context

The fastest way to a first PDF is to walk the report definition and call a PDF library directly:
`ReportDefinition → PDF library`. It is also the way to guarantee a rewrite. With that shape:

- Data binding, expressions, text layout and pagination end up *inside* the PDF exporter. The second
  exporter (or the viewer) must re-implement them, and the outputs will disagree — page 2 starts at
  a different row in the viewer than in the PDF.
- The PDF library's types, units and text model leak into layout decisions. Replacing the library
  (licensing, Arabic bugs, platform support) means rewriting layout.
- Layout can only be tested by inspecting PDF bytes.

## Decision

1. The engine produces an intermediate, exporter-neutral **RenderedDocument**: pages containing
   ordered draw commands (`DrawText`, `DrawImage`, `DrawLine`, `DrawRectangle`, `DrawPath`,
   `ClipArea`) plus the resources they reference (fonts, images).
2. **Layout and pagination happen exactly once**, before the RenderedDocument exists. The document
   is final: no expressions, no placeholders, no layout intent.
3. Exporters and viewers consume **only** the RenderedDocument. They never see the definition, the
   data or expressions.
4. This is enforced structurally: the RenderedDocument model lives in a dependency-free project
   (`Reporting.Rendering`), and `Reporting.Export.Pdf` references that project and nothing else of
   ours. It cannot reference `Reporting.Schema`, so the forbidden shortcut does not compile.
5. Text commands carry **shaped glyph runs plus the original text** (see rendering-pipeline.md §6),
   so exporters need no text-layout intelligence and cannot disagree with the engine's measurements.
6. The RenderedDocument contains no types from PDF, graphics, imaging or font libraries.

## Consequences

- PDF, the viewers and future exporters are pixel-consistent by construction.
- Layout is unit-testable by asserting on commands and coordinates.
- A new exporter is an isolated project with one input type; it can be written without
  understanding the engine.
- The intermediate model must be rich enough for every consumer. Fixed-layout consumers (PDF,
  image, canvas viewer) are served naturally. *Semantic* exporters (Excel cells, reflowable HTML,
  accessible/tagged PDF) need structure that pure draw commands lack; when they arrive we will add
  neutral, optional semantic annotations to the RenderedDocument rather than let exporters read the
  definition. This is a known future design task.
- Glyph-based text constrains the choice of PDF backend: it must support drawing by glyph id with
  embedded, subsetted fonts.
- There is a memory cost to materializing the whole document. Streaming page by page can be added
  behind the same model if large reports demand it; "Page X of Y" limits how much can be streamed anyway.
