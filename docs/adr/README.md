# Architecture Decision Records

One file per decision: `ADR-NNN-short-title.md` with the sections **Status, Context, Decision,
Consequences**. ADRs are immutable once accepted: to change a decision, write a new ADR and mark the
old one `Superseded by ADR-NNN`.

| ADR | Decision | Status |
|---|---|---|
| [001](ADR-001-versioned-json-report-schema.md) | Report definitions use a versioned JSON schema | Accepted |
| [002](ADR-002-designer-and-engine-are-separate.md) | Designer and rendering engine are separate systems | Accepted |
| [003](ADR-003-exporters-consume-rendered-document.md) | Exporters consume RenderedDocument, not ReportDefinition | Accepted |
| [004](ADR-004-safe-expression-language.md) | Expressions cannot execute arbitrary C# or JavaScript | Accepted |
| [005](ADR-005-web-and-desktop-share-one-schema.md) | Web and Desktop use the same report schema | Accepted |
| [006](ADR-006-v1-data-sources.md) | V1 data sources are JSON and in-memory objects only | Accepted |
| [007](ADR-007-arabic-rtl-is-a-core-requirement.md) | Arabic/RTL support is a core requirement | Accepted |
| [008](ADR-008-no-infrastructure-in-core-models.md) | Infrastructure libraries must not leak into core domain models | Accepted |
| [009](ADR-009-geometry-in-millimetres.md) | Report geometry is stored in millimetres, font sizes in points | Accepted |
| [010](ADR-010-text-stack-and-glyph-run-boundary.md) | Text crosses the exporter boundary as engine-shaped glyph runs; HarfBuzz shapes, Skia writes the first PDFs; PDFsharp and QuestPDF rejected | Accepted |
| [011](ADR-011-rendered-document-contract.md) | The RenderedDocument contract: points (top-left, Y down), final glyph positions, content-derived font identity, shared logical source text; immutable, in-memory only | Accepted |
| [012](ADR-012-itemisation-script-data-coverage-and-fallback.md) | Itemisation: pinned Unicode script data, font coverage read from `cmap` in managed code, explicit ordered font list - no OS font fallback | Accepted |
| [013](ADR-013-line-breaking.md) | Line breaking: our own UAX #14 on pinned Unicode 18 data (legality in `Reporting.Text`, width selection in `Reporting.Layout`), only supported legal breaks (soft-hyphen breaks reported, not selected in V1) with overflow instead of emergency breaking, every character counts (section 4 amended by ADR-014: trailing whitespace hangs), fitting measured by the production shaping path | Accepted |
| [014](ADR-014-multi-line-text-layout.md) | Multi-line text layout: logical line ranges through LB-1 with absolute indices; shaping context crosses line boundaries but is clamped to the BiDi level run; trailing whitespace uses Reporting's `HangingWidth` policy; line metrics from fonts, not ink; no pagination | Accepted |
| [015](ADR-015-pagination-of-laid-out-text.md) | Pagination of laid-out text: never re-breaks or reshapes; greedy whole lines fitted on line boxes in the block's own coordinates, no tolerance; a page's first line starts at the area top without the previous gap; an oversized line is placed and reported (progress); fixed layout width, horizontal translation allowed; page slices, not pages; no widow/orphan in V1 | Accepted |
| [016](ADR-016-report-engine-composition-boundary.md) | Reporting.Engine is the schema/rendering composition boundary (Layout stays schema-free); mm → pt once at the engine; fonts from a host font set, no OS lookup; a component's box is its text frame, repeated on continuation pages; only a single-component page may paginate (V1); paint order = schema order | Accepted |
| [017](ADR-017-pdf-export-with-skia.md) | PDF export: Skia strictly as a glyph painter in `Reporting.Export.Pdf` (Rendering + SkiaSharp only); font files are handed in next to the document and verified by content hash; dates written in UTC (Skia's local offset rewritten); measured: no subsetting, page sizes in whole points, reader-side text-layer limits | Accepted |
