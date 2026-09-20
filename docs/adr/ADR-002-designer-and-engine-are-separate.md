# ADR-002: Designer and rendering engine are separate systems

## Status

Accepted — 2026-09-19

## Context

The product will have a visual designer (Angular, later also hosted in a desktop shell) and a
rendering engine (.NET). In many reporting products these grew together: the designer's UI objects
*are* the report model, and rendering logic lives in the same component classes. The result is an
engine that cannot run without the UI framework, a model polluted with selection handles and
editor state, and two platforms (web/desktop) that each need their own copy of everything.

Our engine must run headless — CLI, server, customer applications — long before any designer exists,
and the first milestone (JSON + data → PDF) involves no designer at all.

## Decision

1. The **designer is only an editor of the Report Definition** (ADR-001). Its output is a JSON
   document and nothing else.
2. The **engine is the only component that interprets a definition** (binding, expressions, layout,
   pagination). It has no knowledge that a designer exists.
3. The designer's internal model is a plain data model of the definition — never Angular component
   instances, DOM nodes or other UI objects. UI state (selection, zoom, undo history) lives beside
   the model, not inside it, and is never persisted into the definition.
4. Preview in the designer is obtained from the engine (e.g. via the server returning a
   `RenderedDocument` or PDF), not by re-implementing layout in TypeScript.

## Consequences

- The engine can be built, tested and shipped first, with hand-written JSON. This is exactly the
  plan of record.
- Any tool can author reports: the designer, an SDK builder, a script, a text editor.
- The designer canvas is an *approximation* of the final output (the browser's text layout is not
  the engine's). Exact output requires a round-trip to the engine. We accept this; the alternative
  — two layout engines that must agree glyph for glyph, including Arabic shaping — is not credible.
- The JSON format is a public contract between two codebases in two languages. It needs the
  discipline of ADR-001 and, eventually, a published JSON Schema/TypeScript typings generated from
  or verified against the C# model.
- Design-time conveniences that need engine knowledge (e.g. "how tall will this text be?") must be
  exposed as engine services rather than duplicated.
