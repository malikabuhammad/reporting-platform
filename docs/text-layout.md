# Text Layout

How a string from a report becomes positioned glyphs. This document is the map of the text layer;
the decision record behind it is [ADR-010](adr/ADR-010-text-stack-and-glyph-run-boundary.md).

Status: stage 1 (paragraph BiDi resolution) and the run-ordering part of stage 3 are **implemented**
(`src/Reporting.Text`, ticket BIDI-1). Everything else is planned.

## 1. The stages, and who owns each

```text
Text (logical order, never modified)
  │
  ▼
1. Paragraph BiDi resolution      UAX #9  P1-P3, X1-X10, W1-W7, N0-N2, I1-I2, L1(1-3)     ✅ Reporting.Text
  │   → one embedding level per character
  ▼
2. Logical line breaking          UAX #14 opportunities + measured widths                  ⏳ future (LB-1)
  │   → line ranges [start, length) in LOGICAL order
  ▼
3. Per-line visual run ordering   UAX #9  L1(4), L2                                        ✅ Reporting.Text
  │   → directional runs, ordered left to right as they appear on the page
  ▼
4. Shaping each run               HarfBuzz: one run, one direction, one font               ⏳ TXT-2
  │   → glyph ids, advances, offsets, clusters (L3 and L4 happen here)
  ▼
5. Glyph positioning              place shaped runs left to right; alignment; baseline     ⏳ LAY-1
      → DrawGlyphRun commands in the RenderedDocument
```

Two sentences that prevent most misunderstandings about this pipeline:

> **BiDi does not shape text.** It only assigns levels and orders runs. It knows nothing about fonts,
> glyphs, joining forms or widths, and it never changes a single character.

> **HarfBuzz does not perform paragraph BiDi resolution.** It shapes exactly one run in exactly one
> direction. Hand it a whole mixed-direction string and it mirrors the Latin and the digits
> (`INV-2026-00125` → `52100-6202-VNI`, proven in the TXT-1 spike).

### Why the order of the stages is what it is

- **BiDi is resolved per paragraph, before line breaking**, because the rules look at context across the
  whole paragraph (a number's direction depends on the last strong character, which may be on the
  previous line).
- **Lines are broken in logical order**, because that is reading order; a line is "the next N characters",
  not "the next N centimetres of the visual string".
- **Visual order exists only per line.** Reordering the whole paragraph first and wrapping afterwards puts
  the *end* of a right-to-left sentence on the first line. This is why `BidiResolver` does not return
  reordered text and why `GetVisualRuns` takes a line range.
- **Shaping comes after run ordering** because a shaper needs to be told the direction of what it shapes.
  (Measuring a candidate line needs shaping too, so stages 2-4 iterate; see rendering-pipeline.md §3.)

## 2. Stage 1 and 3: the BiDi API

Namespace `Reporting.Text.Bidi`. Four public types, no interfaces, no configuration objects.

```csharp
BidiResult result = BidiResolver.Resolve(text, ParagraphDirection.RightToLeft);

result.Text          // the same string instance, untouched
result.Levels        // ReadOnlySpan<byte>, one level per UTF-16 position; even = LTR, odd = RTL
result.Paragraphs    // BidiParagraph(Start, Length, Level) — text may contain several paragraphs
result.GetParagraphAt(index)

// later, once a line [lineStart, lineStart + lineLength) is known:
IReadOnlyList<BidiRun> runs = result.GetVisualRuns(lineStart, lineLength);   // visual order, left to right
result.GetLineLevels(lineStart, lineLength, destination);                    // the line's final levels
```

| Type | Meaning |
|---|---|
| `ParagraphDirection` | `LeftToRight`, `RightToLeft` (the caller decides: UAX #9 HL1), or `Auto` (rules P2/P3: first strong character; LTR if none). The report schema's `direction` maps to the first two. |
| `BidiResolver` | `Resolve(string, ParagraphDirection)`. Static, stateless, thread-safe. Also `UnicodeVersion` and `MaxDepth`. |
| `BidiResult` | Immutable. Levels + paragraphs + the per-line helpers. Safe to cache and share between threads. |
| `BidiParagraph` | `Start`, `Length`, `Level`, `IsRightToLeft`. The separator that ends a paragraph belongs to it; CR LF stays together. |
| `BidiRun` | `Start`, `Length`, `Level`, `IsRightToLeft`. Always a **logical** range of `Text`. |

How the next stages use it:

```text
for each line [start, length) chosen by the line breaker:
    x = left edge
    for each run in result.GetVisualRuns(start, length):          // already in page order
        glyphs = shaper.Shape(text, run.Start, run.Length, run.IsRightToLeft, font)
        draw glyphs at x;  x += width(glyphs)
```

A run is never reversed by us. For a right-to-left run the shaper receives the characters in logical
order together with the direction, and returns glyphs in visual order — reversing is the shaper's job,
and it does it with knowledge of ligatures and marks that a string reversal would destroy.

### Indices: code points inside, UTF-16 outside

The algorithm runs on **code points**: a supplementary-plane character (an Adlam letter, an emoji, a
mathematical digit) is one character with one class. The public API speaks **UTF-16 indices**, because
that is how .NET strings, the future line breaker and HarfBuzz clusters address text. Both code units
of a surrogate pair always get the same level, so a run can never split a pair. A lone surrogate is
treated as the code point it is (class L) rather than rejected: report text is user data.

### Characters that UAX #9 "removes"

Rule X9 removes embedding/override controls, PDF and BN characters from consideration. They still
occupy a position in the string, so they need a level: following UAX #9 §5.2 each takes the level of the
character before it (never splitting a run), and for L1 they are treated like whitespace. They are
default-ignorable and produce no visible glyph.

## 3. UAX #9 coverage

Implemented in `BidiResolver.cs` (paragraph) and `BidiResult.cs` (line), rule by rule, in the order and
with the numbering of the specification so that the code can be read next to it.

| Rules | What | Where |
|---|---|---|
| P1 | Split into paragraphs; separator stays with its paragraph; CR LF together | `ParagraphSetResolver.Run` |
| P2, P3, HL1 | Paragraph level: first strong character, skipping isolates — or imposed by the caller | `FirstStrongLevel`, `ResolveParagraph` |
| BD9 | Matching isolate initiators and PDIs | `MatchIsolates` |
| X1-X8 | Directional status stack, embeddings, overrides, isolates (LRI, RLI, FSI, PDI), PDF, overflow counters, `max_depth` = 125 | `ResolveExplicitLevels` |
| X9 (§5.2) | "Removed" characters are retained in place and skipped by later rules | `CollectRetainedCharacters`, `AssignLevelsToRemovedCharacters` |
| X10, BD7, BD13 | Level runs, isolating run sequences, sos/eos | `ResolveIsolatingRunSequences`, `ResolveSequence` |
| W1-W7 | Weak types | `ResolveWeakTypes` |
| N0, BD14-BD16 | Paired brackets: 63-deep stack, canonical equivalence, NSM after a changed bracket | `ResolvePairedBrackets` |
| N1, N2 | Neutral and isolate formatting characters | `ResolveNeutrals` |
| I1, I2 | Implicit levels | `ResolveImplicitLevels` |
| L1 (items 1-3) | Separators, and whitespace before them, return to the paragraph level — independent of line breaks, so applied once per paragraph | `ResetSeparatorsAndPrecedingWhitespace` |
| L1 (item 4) | Whitespace at the end of a **line** returns to the paragraph level | `BidiResult.GetLineLevels` |
| L2 | Reordering — of **runs**, per line | `BidiResult.GetVisualRuns` |

### Deliberately not here

| Rule | Why | Owner |
|---|---|---|
| L3 (combining marks follow their base in visual order) | Depends on glyphs and the font's mark positioning. | the shaper (TXT-2) |
| L4 (mirrored glyphs such as parentheses in RTL runs) | Depends on the font (it may have mirrored glyphs or an `rtlm` feature). HarfBuzz mirrors automatically when told a run is right-to-left — seen working in the TXT-1 spike (case D). Hence `BidiMirroring.txt` is not part of our data. | the shaper (TXT-2) |
| HL2-HL6 (higher-level overrides, e.g. markup-driven) | No current requirement. | — |

### Deviations from UAX #9

None in results: all 861,948 official conformance cases pass, none skipped. Two implementation choices are
worth knowing, both sanctioned by the specification:

1. L1 is split in two (see the table) because lines are not known at resolution time. Items 1-3 cannot
   depend on line breaks; applying them early is equivalent.
2. Canonical equivalence of brackets (BD16) is implemented as a fixed two-entry mapping (U+2329 → U+3008,
   U+232A → U+3009) rather than by normalising, to stay independent of platform normalisation data.
   A test verifies against the runtime's normaliser that the list is complete for the pinned Unicode version.

### A performance shortcut that is not a deviation

A left-to-right paragraph that contains only L, European numbers, separators, marks and neutrals resolves
to level 0 everywhere under the full rules; such paragraphs skip the rules. The conformance suites
exercise this path like any other.

## 4. Unicode data

Unicode **18.0.0**, generated from the Unicode Character Database and committed; nothing is read from the
.NET runtime or the operating system. Details, licence and update procedure: [unicode/README.md](../unicode/README.md).

## 5. Tests

| Suite | What it establishes |
|---|---|
| `UnicodeConformanceTests` | Every case of `BidiTest.txt` (770,241) and `BidiCharacterTest.txt` (91,707) through the public API; levels **and** visual order; prints executed / failed / skipped; fails if the parser reads implausibly few cases. |
| `UnicodeBidiDataTests` | The generated table equals the Unicode files for all 1,114,112 code points and all brackets. |
| `BidiResolverTests` | Readable behaviour the engine relies on, including what the Unicode files exclude by design: rule P1 (several paragraphs), line ranges, end-of-line whitespace, UTF-16 positions, argument validation. |
| `BidiRobustnessTests` | 20,000 random hostile strings (unbalanced controls, lone surrogates, separators anywhere): never throws; runs tile each line exactly; pairs never split; deterministic; a 60,000-character paragraph resolves quickly. |

The conformance harness was checked by mutation when it was written: disabling N0, changing the bracket
stack depth or `max_depth`, removing the isolate guard in X7, or dropping the NSM-after-bracket rule each
made it fail.

**Source hygiene.** BiDi test code is where invisible and display-reordered characters hide. In these
sources every control character and every Arabic word is built from numeric code points with a comment;
the generated table is numeric; the only right-to-left literal is the one sentence quoted from the ticket.

## 6. What this layer still needs (later tickets)

- **Line breaking (UAX #14)** — own managed implementation, same data approach (LB-1).
- **Itemisation**: splitting runs further by script and by font (fallback) before shaping. A `BidiRun` is a
  direction boundary only.
- **Shaping interface + HarfBuzz implementation** (TXT-2). The shaping interface and its neutral types
  belong in `Reporting.Text`, so that the HarfBuzz project references this small leaf project and nothing else.
