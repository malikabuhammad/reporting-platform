# ADR-001: Report definitions use a versioned JSON schema

## Status

Accepted — 2026-09-19

## Context

A report template is the product's most durable artifact. Customers will keep templates for years,
store them in git and databases, send them between systems, and open them with versions of our
tools that do not exist yet. The template must be readable and writable from .NET (engine, server,
SDK) and from TypeScript (designer) with equal ease.

Alternatives considered:

- **XML** (the choice of the older generation of reporting tools). Works, but is second-class in
  the browser, verbose, and offers nothing we need that JSON lacks.
- **A binary or proprietary format.** Not diffable, not reviewable, hostile to tooling, no benefit.
- **C# code as the template** (code-first reports). Cannot be edited by a visual designer or
  rendered safely by a multi-tenant server. An SDK builder API can still *produce* a definition.
- **Unversioned JSON.** Cheapest today; makes every future change a guessing game ("which shape is
  this file?") and makes silent misreads inevitable.

## Decision

1. A report template is a single JSON document, the **Report Definition**, whose C# model and
   serializer live in `Reporting.Schema`.
2. Every document carries `schemaVersion` as `"major.minor"`. Minor = additive; major = breaking and
   requires a migration on load.
3. The writer always writes the current version. The reader migrates older documents forward (on
   the JSON tree, before binding) so that the in-memory model exists only in its latest shape.
4. The reader **rejects** documents newer than it supports, and rejects unknown properties and
   unknown component types. Silent data loss and silently wrong output are considered worse than a
   clear error.
5. `System.Text.Json` (part of the .NET base class library) is the serializer. No third-party JSON
   dependency.

## Consequences

- Designers, server, SDK and CLI exchange templates with no conversion layer.
- Templates are diffable and code-reviewable; samples double as test fixtures.
- Engine code never branches on version — only migrations know about old shapes.
- An older engine cannot open a newer template, even for a purely additive change. This is
  intentional; the cost is that server/engine upgrades must precede designer upgrades in a deployment.
- Strict reading means designers cannot stash private properties in the file. If that need arises,
  an explicit extension point will be designed instead of loosening the reader.
- Every schema change now has a process cost: decide minor/major, update `report-schema.md`, add a
  migration and tests for major changes. That cost is the point.
- JSON has no comments and weak numeric typing; we accept both.
