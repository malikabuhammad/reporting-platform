# ADR-013: Line breaking — our own UAX #14 on pinned data, legal breaks only, measured by the production pipeline

## Status

Accepted — 2026-09-23 (ticket LB-1). Refines ADR-010 (which decided that the Unicode algorithms are our own code)
and ADR-011 (the rendered model stays untouched). Supersedes nothing. Section 4 is amended by ADR-014 (accepted,
LAY-2): trailing whitespace hangs instead of counting toward the width.

## Context

A report engine must wrap text. Wrapping is two different questions that are easy to conflate:

1. **Where may a line legally end, and where must it?** A Unicode question (UAX #14): after a space, after a
   hyphen, never inside a number or a combining sequence, always after a newline.
2. **Given a width, which legal end do we use?** A layout question: it needs the *shaped* width of candidate lines,
   so it depends on fonts and on HarfBuzz.

Constraints already in force: no OS or runtime Unicode data (determinism across Windows and Linux, ADR-010,
`unicode/README.md`); text is never reordered or copied and every index is an absolute UTF-16 index into the
original string (TXT-2, RD-1, LAY-1); the report treats text as literal source content; `Reporting.Text` references
nothing; the rendered model carries no layout intent (ADR-011). LAY-1 had a minimal hard-break rule of its own
(paragraph separators and U+2028) that was declared provisional pending this ticket.

Measured facts that shaped the decision: the shaped width of a line is not the sum of its glyphs' nominal widths
(TXT-1), so fitting cannot be decided from character counts; cutting a shaped run changes shaping
(`UnsafeToBreak`, TXT-2); the Unicode 18 test suite for line breaking has 19,346 cases and the Unicode 18 revision of
UAX #14 changed the hyphen classes (U+00AD SOFT HYPHEN became HH, U+2012/U+2013 became BA) and rule LB12a.

## Decision

### 1. Two layers, in two projects

- **Legality lives in `Reporting.Text`** (`Reporting.Text.LineBreaking`): `LineBreakResolver` implements UAX #14
  (Unicode 18.0.0, revision 57) rule by rule and returns `LineBreakOpportunity`s — absolute UTF-16 boundary indices,
  `Allowed`, `ConditionalHyphen` (§7) or `Mandatory`, with the length of the hard break that caused a mandatory one. It knows nothing about
  fonts, widths, points or pages.
- **Selection lives in `Reporting.Layout`**: `LineBreaker` takes a logical range, a `LineStyle` and a width, and
  returns `BrokenLine` ranges that `LineLayout.LayoutLine` lays out unchanged. A line breaker chooses ranges; it
  positions nothing; the two result models stay distinct.

### 2. The default algorithm, on pinned data, with the official suite as the authority

The same construction as BiDi and itemisation: `DerivedLineBreak.txt`, `DerivedEastAsianWidth.txt`,
`emoji-data.txt` (Extended_Pictographic) and the already pinned `DerivedGeneralCategory.txt` are pinned under
`unicode/18.0.0/` with their SHA-256; a development-time generator writes a committed table (the `Line_Break` class
plus the six flags the rules consult); tests compare every code point with the source files; **all of
`LineBreakTest.txt` must pass, with nothing skipped**. No tailoring: no locale rules, no dictionary segmentation for
South-East Asian scripts (they break at spaces, as the default classes say), no hyphenation, no CSS modes. Rule LB1,
the one rule that defers to "criteria outside the scope of this algorithm", has no such criteria here and applies the
standard's default table exactly: AI, SG, XX → AL; SA with General_Category Mn or Mc → CM, other SA → AL; CJ → NS
(not ID: no Japanese tailoring); CB has no default and stays CB, for LB20. The
implementation is one ordered rule chain (`Decide`), readable against the specification's numbering, so that a
future revision is a diff against the "Modifications" section, and the generator refuses unknown classes.

### 3. Supported legal breaks only; unbreakable content overflows

The selection rule: **choose the furthest supported legal break whose complete visual presentation can be measured
and fits the available width**; mandatory breaks remain mandatory. Legality (layer A) and the visual presentation of a
taken break are separate concerns: a break is *supported* when its line can be measured as it will be drawn. In LB-1
that is every UAX #14 opportunity except a conditional break after a soft hyphen (§7).

If no supported legal break fits the width, the line is the **smallest supported legal segment** and is reported as overflowing
(`IsOverflowing`). Nothing is ever broken at a prohibited boundary to make it fit, nothing is cut, scaled or given
an ellipsis, and there is no emergency character-by-character breaking. A future *tailoring* may add an explicit
overflow policy (`overflow-wrap`-style); it will be a separate, visible decision, not a fallback hidden in the breaker.

### 4. Every source character belongs to a line and counts

Line ranges tile the text exactly; nothing is trimmed, collapsed or normalised, and a trailing space counts toward
the line's width because the line will be drawn with it. Hanging trailing spaces would be an explicit later policy.

*Amended by ADR-014 (LAY-2, accepted):* that later policy is now decided, as Reporting's own layout policy - not a
requirement of UAX #14, which defines break opportunities and gives display guidance. A line's trailing whitespace
(UAX #9 L1's set) hangs: it stays in the range with its glyphs and advances, but its width is excluded from fitting and
alignment (`HangingWidth`). Tiling and "nothing is trimmed" stand.

### 5. Fitting is measured by the code that renders

Candidate lines are shaped through the same path `LineLayout` renders with (BiDi visual runs → itemisation →
HarfBuzz), so a line that fits in the breaker fits on the page; character counts and average widths are never
used. `UnsafeToBreak` is not a legality rule: it says whether shaping can be *reused* across a boundary, and LB-1
does not reuse shaping at all — every candidate is shaped from the line's start (O(m × L) per line). Correct first;
reuse is a later optimisation with its own measurements.

### 6. One line, two structural authorities

A line ends at a UAX #14 mandatory break (BK: VT, FF, LS, PS; CR; LF; NL; CR LF) or at the end of a UAX #9
paragraph, whichever comes first. The two algorithms disagree on U+001C..U+001E (paragraph separators to BiDi,
combining marks to UAX #14): the paragraph wins, because a line never spans paragraphs. Hard-break knowledge lives
in `LineBreakResolver`; `LineLayout` consults it (and the paragraph's separator) instead of keeping a list of its
own, and its accepted behaviour is unchanged except that VT and FF — provisional "shaped as they are" before — are
now hard breaks, as the standard says. TAB is still refused by layout: UAX #14 classifies around it, tab stops do
not exist.

### 7. A break after a SOFT HYPHEN is conditional; V1 width selection does not take it

U+00AD SOFT HYPHEN (HH in Unicode 18) makes a legal break after it, but taking that break may change the text's
appearance - a hyphen whose shape depends on the script, a hyphen at the start of the next line, a spelling change,
or nothing (UAX #14 §5.4) - while not taking it leaves SHY an invisible format character. So:

- **Layer A: legality is unchanged** and fully conformant. The break is reported as `LineBreakKind.ConditionalHyphen`,
  a distinct kind decided by the character, not the class (U+2010 HYPHEN is also HH, and visible: `Allowed`).
- **Layer B: not selectable by the default policy** until a conditional-break presentation policy exists. Measuring
  `shape(source[..SHY])` would be incomplete: HarfBuzz shapes the characters it is given - an unbroken SHY becomes an
  invisible zero-advance glyph, and a range broken at the SHY gets no hyphenation presentation, because producing one
  is not HarfBuzz's job (measured: `co<SHY>` is exactly as wide as `co`). So a normal supported break that fits may be
  selected, a mandatory break must be, a conditional break is skipped, and a word whose only breaks are soft hyphens
  overflows whole until the next supported break - never broken anywhere illegal instead. A paragraph end that
  follows a soft hyphen still ends the line.
- **This is a known capability limitation, not a Unicode conformance failure.** Layer A remains conformant; V1 width
  layout deliberately does not take SHY opportunities because language/script-sensitive presentation is not
  implemented.
- **The model keeps the distinction.** `ConditionalHyphen` is never collapsed into `Allowed`; `BreakKind.ConditionalHyphen`
  stays in the Layout model, unproduced in LB-1, for the future capability: conditional break → language/script-aware
  presentation (an inserted hyphen glyph, a spelling transformation, or no visible glyph) → re-measure the final line.
  The opportunities stay visible in layer A's result for diagnostics.
- **Not in LB-1:** a hyphenator, a hyphen-glyph provider, a conditional-break renderer, language dictionaries, U+2010
  insertion, spelling transformations. They belong to a future conditional-hyphen/hyphenation ticket.

### Rejected

| Alternative | Why not |
|---|---|
| ICU, `System.Globalization` or an OS API for break opportunities | Not deterministic across platforms and runtime versions, and none exposes UAX #14 as data we pin (ADR-010). |
| A pair table plus special cases | The current specification has multi-character regular-expression rules (LB15a/b, LB19a, LB20a, LB21a, LB25, LB28a, LB30a); a rule chain over LB9-collapsed elements matches the text of the standard and passed the suite. |
| Tailoring U+001C..U+001E to BK so that the two algorithms agree | Would silently alter the conformance-tested algorithm; honouring both algorithms in the layer that owns "a line" is explicit and costs nothing. |
| Emergency character breaking for unbreakable content | Invents behaviour the standard leaves to tailoring; a report engine's overflow policy deserves its own ticket. |
| Trimming trailing spaces or excluding them from the width | Would make the breaker and the renderer disagree about the same line. |
| Reusing shaped runs across candidates via `UnsafeToBreak` | Premature; it confuses a shaping-reuse hint with a legality rule. |
| Treating a break after SHY as an ordinary allowed break | Hides that the line's appearance, and so its width, is not final; a consumer could never tell. |
| Selecting SHY breaks measured on the source, with the limitation documented (the first LB-1 draft) | Claims a fit for a line whose presentation is unknown: `shape(source[..SHY])` is incomplete by construction. Rejected. |
| Drawing and measuring U+2010 at every taken SHY break | The hyphen's shape (and whether there is one) depends on language and script (UAX #14 §5.4); a universal choice would be invented behaviour. |
| Removing SHY opportunities in layer A until a presentation exists | A tailoring that would make layer A non-conformant; the opportunities are reported, and only selection skips them. |
| A conditional flag beside `Allowed` instead of a kind | A flag beside `Allowed` can be ignored silently; a distinct kind is never equal to `Allowed` / `Wrap`, so code written for ordinary breaks cannot treat it as one without saying so. |

## Consequences

- `Reporting.Text` gains `LineBreaking` (four small public types); `Reporting.Layout` gains `LineBreaker` and
  `BrokenLine`. No new project, no package, no change to `Reporting.Rendering`.
- The engine now owns three Unicode algorithms on one pinned version, verified by 861,948 + 19,346 official cases.
- Text that relies on soft hyphens to fit (long words in narrow columns) overflows in LB-1 instead of hyphenating
  (§7) - visible, reported by `IsOverflowing`, and lifted by the future conditional-hyphen ticket.
- A Unicode upgrade is a reviewed change with a checklist (`unicode/README.md`): regenerate, re-run the suite, read
  the "Modifications" section for rule changes.
- Breaking a paragraph shapes every candidate of every line: measured in Debug, 0.9 ms for the ticket's 77-character
  Arabic paragraph, 9.9 ms for ten copies (20 lines), 88 ms for a hundred (200 lines) - linear in lines. Laying the
  chosen lines out is where time goes today, because `LineLayout.LayoutLine` re-resolves BiDi and re-itemises the
  whole text per line (1.3 s for those 200 lines in Debug); hoisting that per-text work is the first optimisation
  to make, after a report needs it. Stacking lines and everything above (report layout, pagination) remain later
  tickets.
