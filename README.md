# Reporting

A standalone reporting platform: report template (JSON) + runtime data → paginated document → PDF
and other outputs. Arabic/RTL is a first-class requirement.

**Current state: on the way to M1.** The report definition schema exists and round-trips through JSON,
the engine's own Unicode BiDi resolver (UAX #9) passes the official conformance suites, directional runs are
itemised by script and font (explicit fallback list, no OS fonts) and shaped with HarfBuzz behind a neutral interface,
the engine's output contract (`RenderedDocument`) is defined, and a text box becomes a block of measured lines -
broken by the engine's own UAX #14 (all 19,346 Unicode 18 conformance cases), laid out, and stacked vertically into
positioned glyph runs, which can be paginated over page areas without reflow (`Reporting.Layout`), and the report
engine turns a report definition of literal text into a real `RenderedDocument` (`Reporting.Engine`), which the PDF
exporter writes as a PDF with embedded fonts and a searchable text layer (`Reporting.Export.Pdf`). Current limits:
literal text components only - no expressions, no data binding, no images, no tables, no lines - and no command-line
tool yet. Next: `reporting render` (CLI-1), which completes the hello-world PDF milestone — see [docs/backlog.md](docs/backlog.md).

```bash
dotnet test Reporting.slnx
```

| Read this | To learn |
|---|---|
| [docs/architecture.md](docs/architecture.md) | The pipeline, the project boundaries and why they exist |
| [docs/report-schema.md](docs/report-schema.md) | The report definition JSON format and its versioning |
| [docs/rendering-pipeline.md](docs/rendering-pipeline.md) | Layout, pagination and the RenderedDocument contract |
| [docs/text-layout.md](docs/text-layout.md) | Text: BiDi → line breaking → visual runs → shaping → positioning → line stacking |
| [unicode/README.md](unicode/README.md) | Pinned Unicode data, how tables are generated, how to update |
| [docs/expression-language.md](docs/expression-language.md) | The safe expression language (design) |
| [docs/adr/](docs/adr/README.md) | Architecture decision records |
| [docs/backlog.md](docs/backlog.md) | Epics, milestones and the next tickets |

`spikes/` holds throw-away experiments that produced a decision (currently
[TextPdfSpike](spikes/TextPdfSpike/README.md) → ADR-010). Spikes are not part of `Reporting.slnx`
and nothing under `src/` may reference them.

Requires the .NET 10 SDK.
