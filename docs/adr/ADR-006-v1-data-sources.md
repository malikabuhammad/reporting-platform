# ADR-006: V1 data sources are JSON and in-memory objects only

## Status

Accepted — 2026-09-19

## Context

Mature reporting products connect to dozens of databases. Each connector brings a driver
dependency, connection/credential management, query design UI, parameter handling, SQL injection
concerns, schema discovery, timeouts and a test matrix requiring real database instances. None of
that helps answer the question the product must answer first: *can the engine turn a template and
data into a correct, paginated, Arabic-capable document?*

Meanwhile the two most common embedding scenarios need no connector at all: a host application
already has its data as objects, and a service already has it as JSON.

## Decision

1. V1 supports exactly two kinds of runtime data: **JSON documents** and **in-memory .NET object
   graphs**.
2. The engine consumes data through a small, uniform, read-only abstraction owned by
   `Reporting.Data` (resolve a path such as `Invoice.Customer.Name`; enumerate a collection such as
   `Invoice.Items`). Templates reference data by path only.
3. **No database providers** (SQL Server, PostgreSQL, Oracle, MySQL), no OData, no connection
   strings, and no query text in the report definition — until the Data Connectors epic.
4. When connectors arrive, each is a separate project implementing the `Reporting.Data`
   abstraction; drivers never become dependencies of the core (ADR-008).

## Consequences

- The engine, its tests and the CLI need no infrastructure: tests are fast and hermetic, and every
  sample is two files.
- The caller is responsible for fetching data. For SDK/embedded use this is what callers want anyway.
- The report definition stays free of credentials and queries for now, which also defers the
  security design that those require.
- Object data requires reflection over public properties. That access must respect the expression
  sandbox (ADR-004) and will need caching for performance.
- The data abstraction is designed with only two implementations in view. It may need to evolve
  (async loading, streaming large result sets, schema discovery for the designer's data dictionary)
  when connectors arrive. We accept that rather than guess now.
- End users who expect "connect to my database" from a reporting tool cannot be served by V1 alone.
