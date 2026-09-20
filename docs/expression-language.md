# Expression Language

Status: **design only.** Nothing is implemented, and **nothing is in effect**: in schema 1.0 a text
component's `text` is plain text and no character is reserved. This document is the direction for
EPIC 3 and will be made final — and may be changed — by its tickets.

## 1. Why we own the language

Report templates are *data that contains logic*. They are authored by customers, uploaded to
multi-tenant servers, e-mailed between companies and rendered unattended. Whatever evaluates their
expressions is therefore an attack surface.

`CSharpScript`, `eval`, embedded JavaScript engines or compiled lambdas from user text all make a
report template equivalent to arbitrary code running with the server's privileges — and sandboxing
general-purpose languages after the fact is a losing game. They also bring heavy dependencies
(Roslyn) and slow cold starts. So: **a small language of our own, that can only do what we
explicitly built it to do** ([ADR-004](adr/ADR-004-safe-expression-language.md)).

A useful second effect: the same grammar can be implemented in TypeScript for the designer
(syntax highlighting, validation, autocomplete) because it is small and specified by us.

## 2. Where expressions appear

**Embedded in text** (future): expressions will be embedded with an explicit delimiter, along the
lines of:

```text
"Invoice {{ Invoice.Number }}"
"Total: {{ FormatNumber(Sum(Items.Total), "N2") }} JOD"
```

Single braces are ordinary characters: `Hello {world}` is, and stays, literal text. The exact
delimiter, how to write a literal delimiter (escaping), and how the change is versioned are decided
by the expression-language ticket — deliberately not now.

**Expression-valued properties** (later): e.g. a band's data path, a `visible` condition. These
will hold a bare expression without delimiters. How such properties are represented in the schema is
decided when the first one is needed.

## 3. Target examples

```text
Customer.Name
Quantity * UnitPrice
Total > 1000
If(Total > 0, "Unpaid", "Paid")
Sum(Items.Total)
FormatDate(InvoiceDate, "dd/MM/yyyy")
```

## 4. Pipeline

```text
source text ─► Tokenizer ─► Parser ─► AST ─► (Binder/validator) ─► Safe Evaluator ─► value
```

- **Tokenizer**: characters → tokens with source positions (positions make error messages and
  designer squiggles possible).
- **Parser**: hand-written recursive descent / precedence climbing. No parser generator: the grammar
  is small, error messages matter, and it is one less dependency.
- **AST**: immutable nodes — literal, identifier/path, unary, binary, function call. Parsed once per
  report, evaluated many times.
- **Binder/validator** (can arrive after the first evaluator): checks function names and arity
  without data, so the designer/server can reject a broken report before rendering.
- **Evaluator**: a tree-walking interpreter over the AST. No code generation, no `Expression.Compile`,
  no reflection-driven invocation. If profiling ever demands it, a faster evaluator can replace it
  behind the same AST.

## 5. Language sketch

Deliberately an *expression* language: no statements, assignments, loops, lambdas, or user-defined
functions. Every expression terminates.

```text
expression  := or
or          := and ( "||" and )*                 (keyword forms And/Or/Not: to be decided)
and         := equality ( "&&" equality )*
equality    := comparison ( ("==" | "!=") comparison )*
comparison  := additive ( (">" | ">=" | "<" | "<=") additive )*
additive    := multiplicative ( ("+" | "-") multiplicative )*
multiplicative := unary ( ("*" | "/" | "%") unary )*
unary       := ("-" | "!") unary | primary
primary     := number | string | "true" | "false" | "null"
             | path | call | "(" expression ")"
path        := identifier ( "." identifier )*
call        := identifier "(" [ expression ( "," expression )* ] ")"
```

**Types:** null, boolean, number, string, date/time, list, object (data node). Numbers are
`decimal`, not `double` — this is a product for invoices; `0.1 + 0.2` must be `0.3`.

**Identifiers** may contain Unicode letters: data fields named in Arabic must be addressable.

**`If` is lazy** (only the chosen branch is evaluated); it is a special form, not an ordinary function.

## 6. Functions

A fixed, whitelisted table: name → implementation written by us. No discovery by reflection, no way
for a template to reach a .NET type or method that is not in the table. First candidates: `If`,
`Sum`, `Count`, `Avg`, `Min`, `Max`, `FormatDate`, `FormatNumber`, plus basic string functions.

Host-registered custom functions (SDK users adding their own) are plausible later; that is an
explicit opt-in by the *host*, never something a template can do.

**Aggregates and scope.** `Sum(Items.Total)` means "evaluate `Total` for each element of `Items` and
add them up". Evaluation therefore happens in a *scope*: inside a data band iterating
`Invoice.Items`, a bare `Quantity` resolves against the current item, then outward. The exact scope
rules interact with band design and are specified together with data bands, not before.

**Engine variables** (`PageNumber`, `TotalPages`, …) are provided by the layout engine through the
evaluation context. `TotalPages` is only available at command emission (rendering-pipeline.md §5).

## 7. Safety properties (the contract of ADR-004)

1. No access to anything but the supplied data and the whitelisted functions.
2. Object data is read through public properties of the supplied graph only. No methods, statics,
   indexers with side effects, or type names.
3. No I/O, no clock, no environment, no randomness. "Now" and culture are explicit inputs, which
   also keeps rendering deterministic and testable.
4. Bounded resources: maximum expression length, nesting depth and evaluation steps, so a hostile
   template cannot hang or exhaust a server (`((((…))))`, giant aggregates).
5. Errors are values of our own (position, message), never leaked .NET exceptions or stack traces.

## 8. Semantics that must be decided explicitly (by tickets, not by accident)

- Null propagation: is `null + 1` null or an error? Is a missing path null or an error?
  (Proposal: missing path = error at validation time when a data schema is known, null at run time.)
- Case sensitivity of identifiers and function names.
- String concatenation operator (`+` vs `&`) and implicit conversions (proposal: almost none).
- Equality across types; string comparison culture (proposal: ordinal by default).
- Number formatting with Arabic-Indic vs Latin digits — a formatting/culture concern, not a
  language concern, but it must be reachable from `FormatNumber`.
- Error presentation in the rendered report (fail the render vs. show `#ERROR` in the box).

## 9. Project boundary

`Reporting.Expressions` will reference at most `Reporting.Data` (for the value/data-node model). It
never references the schema, layout or any host. The layout engine is the one that finds templates
in the definition, asks the expression engine to parse and evaluate them, and supplies the context.
