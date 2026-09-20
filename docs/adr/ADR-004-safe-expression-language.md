# ADR-004: Expressions cannot execute arbitrary C# or JavaScript

## Status

Accepted — 2026-09-19

## Context

Reports need computed values: `Quantity * UnitPrice`, `If(Total > 0, "Unpaid", "Paid")`,
`Sum(Items.Total)`. The tempting implementation is to hand the text to an existing language runtime:
`CSharpScript.EvaluateAsync`, a JavaScript engine, `eval`, dynamic LINQ compilation.

Report templates, however, are *untrusted input*. They are created by customers, uploaded to a
multi-tenant report server, exchanged between organisations and rendered unattended. If expression
evaluation can reach a general-purpose runtime, a template is remote code execution with the
server's privileges: file system, network, environment variables, other tenants' data. Sandboxing a
general-purpose language after the fact has a long history of failing. Roslyn scripting additionally
costs tens of megabytes, slow cold starts and leaked assemblies.

## Decision

1. The product owns a small, purpose-built **expression language**: tokenizer → parser → AST → safe
   tree-walking evaluator (see `docs/expression-language.md`).
2. It is an expression language only — no statements, assignments, loops, lambdas or user-defined
   functions. Every expression terminates.
3. Functions come from a **fixed whitelist implemented by us**. A template cannot name a .NET type,
   call a method, or reach anything that is not in the table.
4. Data access is read-only and limited to the supplied data: JSON nodes and public properties of
   the supplied object graph.
5. No I/O, clock, environment or randomness from within expressions; culture and "now" are explicit
   inputs. Evaluation is bounded (expression length, nesting depth, evaluation steps).
6. The following are **banned from the codebase** for evaluating template content:
   `CSharpScript`, Roslyn compilation of user text, `eval`, embedded JavaScript engines,
   `Expression.Compile` over user-controlled trees that can reach arbitrary members, and
   reflection-based method invocation by name.
7. The report definition contains no other executable content: no scripts, no event handlers.

## Consequences

- Rendering an untrusted template is safe by construction, which is a precondition for the report
  server and multi-tenancy.
- Rendering is deterministic and testable.
- The language is small enough to re-implement in TypeScript for designer-side validation and
  autocomplete.
- We must build and maintain a parser and evaluator, and specify semantics (nulls, types, culture)
  ourselves. This is real work, accepted deliberately.
- Power users coming from products with C#/VB scripting will miss "just write code". The answer is
  a richer function library and, later, host-registered functions: the *host application* may
  extend the whitelist in code; a *template* never can.
- A tree-walking interpreter is slower than compiled code. It is expected to be far from the
  bottleneck (text shaping is). The AST allows a faster evaluator later without changing the language.
