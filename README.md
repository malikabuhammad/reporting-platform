# Reporting

A standalone reporting platform: report template (JSON) + runtime data → paginated document → PDF
and other outputs. Arabic/RTL is a first-class requirement.

**Current state: M1 (hello-world PDF) is done.** The report definition schema exists and round-trips through JSON,
the engine's own Unicode BiDi resolver (UAX #9) passes the official conformance suites, directional runs are
itemised by script and font (explicit fallback list, no OS fonts) and shaped with HarfBuzz behind a neutral interface,
the engine's output contract (`RenderedDocument`) is defined, and a text box becomes a block of measured lines -
broken by the engine's own UAX #14 (all 19,346 Unicode 18 conformance cases), laid out, and stacked vertically into
positioned glyph runs, which can be paginated over page areas without reflow (`Reporting.Layout`), and the report
engine turns a report definition of literal text into a real `RenderedDocument` (`Reporting.Engine`), which the PDF
exporter writes as a PDF with embedded fonts and a searchable text layer (`Reporting.Export.Pdf`); `reporting render`
does all of it from the command line (`apps/Reporting.Cli`). Current limits: literal text components only - no
expressions, no data binding, no images, no tables, no lines. Next: M2, data binding and expressions — see
[docs/backlog.md](docs/backlog.md).

```bash
dotnet test Reporting.slnx
dotnet run --project apps/Reporting.Cli -- render --template samples/hello-report.json --output hello.pdf --font "Noto Naskh Arabic:bold=tests/assets/fonts/Amiri/Amiri-Regular.ttf"
```

Fonts are always given explicitly: `--font "Family[:bold][:italic]=file"` maps a style the report uses (its
`fontFamily`, exactly) to a font file; repeat a style to add fallbacks. There are no default or system fonts, so the
same command produces the same PDF on every machine.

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

## License

Apache License 2.0 - see [LICENSE](LICENSE). Third-party material (Unicode data, the Amiri test font) keeps
its own license - see [NOTICE](NOTICE).
