# ADR-008: Infrastructure libraries must not leak into core domain models

## Status

Accepted — 2026-09-19

## Context

The engine will rely on third-party libraries for things it should not write itself: PDF
generation, font parsing and text shaping, image decoding, later database drivers and storage
clients. It will be hosted by very different applications: a CLI, an ASP.NET Core server, a desktop
shell, customers' own .NET applications.

Each of those libraries is a candidate for replacement over the life of the product — because of
licence changes, abandoned maintenance, missing platform support, or a bug in Arabic handling we
cannot fix. If a library's types appear in our models or public APIs (`SKPaint` in a draw command,
`PdfPage` in a layout result, `HttpContext` in the engine, `DbConnection` in a data source
contract), replacing it means changing everything that touches those models, and every consumer of
our packages inherits the dependency, including its native binaries.

## Decision

1. The core projects — `Reporting.Schema`, `Reporting.Data`, `Reporting.Expressions`,
   `Reporting.Rendering`, `Reporting.Layout`, `Reporting.Core` — reference only the .NET base class
   library and each other, following the diagram in `docs/architecture.md`.
2. They must never reference: ASP.NET Core, any UI framework, PDF/graphics/imaging/font libraries,
   database providers, storage or cloud SDKs, authentication libraries, logging frameworks or DI
   containers.
3. When the core needs an infrastructure capability (e.g. "shape this text with this font"), the
   **core owns the interface**, expressed purely in core types, and an **outer project implements
   it** (`Reporting.Export.Pdf`, `Reporting.Text.*`, future `Reporting.Data.*` connectors).
4. Third-party types never appear in the public surface of core projects or in `ReportDefinition`
   / `RenderedDocument`.
5. Wiring happens in composition roots only: the CLI, later the server and desktop host.
6. Every new package reference needs a stated reason in the pull request; a new reference in a
   core project requires an ADR.

## Consequences

- Any infrastructure library can be replaced by rewriting one outer project.
- SDK consumers get small packages with no surprise transitive or native dependencies unless they
  opt into an exporter.
- The core is testable with plain unit tests and fakes; no native libraries are needed to test
  layout logic (a fake text measurer suffices for most pagination tests).
- We pay with some mapping code at the boundaries and with interfaces that have, at first, a single
  production implementation. That is justified here because the interface protects a dependency
  boundary — this is not licence to add interfaces elsewhere "for flexibility".
- Rule 1 is enforceable mechanically. A test that inspects project/assembly references should be
  added once there is more than one core project (tracked in the backlog).
- The ambient environment counts as infrastructure: core code must not read the current culture,
  system clock, environment variables, OS font directories or the file system implicitly.
