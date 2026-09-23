# ADR-014: Multi-line text layout — logical line ranges, level-run shaping context, hanging trailing whitespace

## Status

Accepted — 2026-09-24 (ticket LAY-2). The ZWSP contextual-glyph limit
(see Consequences) is accepted as a known limitation. Builds on ADR-011 (rendered model), ADR-012
(itemisation) and ADR-013 (line breaking). **Amends ADR-013 §4** ("a trailing space counts toward the line's width"):
trailing whitespace now hangs, by Reporting's own layout policy. Reaffirms ADR-013 §7 (soft-hyphen breaks are not
taken) unchanged.

## Context

LAY-2 turns one logical range of text into a block of lines: LB-1 chooses each line, LAY-1 places it, the block
stacks the lines. Questions that every later caller (pagination, report layout, PDF) depends on had to be answered once:

- **Shaping context at a line boundary.** A line is shaped as ranges of the original string. UAX #9 §3.5: shaping "is
  logically applied after Rule I2 … and is limited to characters within the same level run" - on the paragraph, before
  lines exist; §3.5.1: width calculations "must be based on the shaped glyphs". UAX #14, on a soft hyphen in Arabic:
  the line looks "as if … the line divided — after the contextual shapes for the line have been determined". Measured
  with HarfBuzz 14.2.1 and Amiri: an Arabic word broken after a ZERO WIDTH SPACE (a Cf character, transparent to
  joining) keeps its joined forms when the shaper sees the neighbouring characters; shaped as isolated substrings, its
  forms change and its first half is more than twice as wide. Conversely, explicit embedding controls are also
  transparent to joining, so an UNBOUNDED context lets two Arabic letters in different level runs join - measured,
  `beh <RLE> beh <PDF>` joins when the whole string is context.
- **Trailing whitespace.** ADR-013 §4 counted a line's trailing spaces toward its width and deferred "hanging" to "an
  explicit later policy". With lines aligned one by one, an invisible trailing space would push a right-aligned or
  centred line off its edge. Unicode offers guidance, not a rule: UAX #14 defines break opportunities and notes, in its
  description of SP, that spaces at the end of a line are ordinarily not measured for fit; line fitting itself is
  higher-level layout. UAX #9 rule L1 returns trailing whitespace to the paragraph level, so after reordering it sits
  together at the paragraph's end edge of the line - the right edge for a left-to-right paragraph, the LEFT edge for a
  right-to-left one.
- **Line metrics and stacking.** LAY-1 defined the line box from font metrics and reported the line gap as space below
  a line. The report schema has no line-spacing property.

## Decision

1. **LB-1 selects logical line ranges.** `TextBoxLayout` computes BiDi, the itemisation analysis and UAX #14
   opportunities once per text box; per line, `LineBreaker.SelectLine` applies ADR-013's rule and returns the range
   with the chosen candidate's shaping, and `LineLayout.Place` positions exactly those shaped runs. No legality or
   fitting rule is duplicated in LAY-2; nothing is shaped twice.
2. **Absolute UTF-16 indices survive the whole pipeline.** Lines, runs, shaping requests (range and context bounds),
   shaped clusters and rendered clusters address the original string; the lines tile the range; the string is never
   copied, trimmed or reordered.
3. **Line boundary ≠ shaping-context boundary.** The shaper sees backing-store characters beyond a line's edges, so a
   break inside a joined word (ZWSP) keeps its letters joined, and the width that selected the line is the width of
   the glyphs emitted. (Context reaches joining, not OpenType lookups spanning the break - see Consequences.)
4. **BiDi level-run boundary = shaping-context boundary.**
   `ShapingRequest` carries explicit bounds (`ContextStart`, `ContextEnd`; the whole string when unset), and layout
   sets them to the item's level run (`BidiResult.GetLevelRun`, UAX #9 BD7): `contextStart >= levelRun.Start`,
   `contextEnd <= levelRun.End`. The string passed is still the whole original string (the shaper takes a span of it,
   not a copy) and every index stays absolute. An item spanning several level runs (only inside a line's L1 trailing
   whitespace) gets the context from the first run's start to the last run's end.

   In one sentence: **line boundary ≠ shaping-context boundary; level-run boundary = shaping-context boundary.**
5. **Trailing whitespace uses `HangingWidth`** - Reporting's layout policy, informed by Unicode line-layout guidance;
   not an exact representation mandated by UAX #14, which defines break opportunities and gives display guidance. A line's trailing whitespace is the maximal run at the end of its content of the characters UAX #9
   rule L1 resets (whitespace, isolate controls, X9-removed characters; `BidiResult.GetTrailingWhitespaceStart`). It:
   - stays in the logical source range and is not trimmed;
   - receives UAX #9 L1 line levels;
   - keeps its shaped glyphs, advances and cluster mapping in the glyph runs (a SPACE has an advance and usually no
     ink - absence of ink is not deletion);
   - does not contribute to the fitted and aligned line width (`LaidOutLine.Width`);
   - is represented separately as `LaidOutLine.HangingWidth`, placed beyond the measured content on the paragraph's
     end side.

   Leading whitespace is ordinary content, measured and aligned.
6. **Line metrics come from font metrics, not ink bounds.** Each line takes the largest ascent, descent and line gap of
   its fonts, the primary font always included; all its runs share one baseline. Stacking is "normal": the next line
   starts at `Bottom + LineGap`; no gap after the last line. No line-spacing variants until a consumer needs one.
7. **LAY-2 performs multi-line layout, never pagination.** A `LaidOutTextBlock` reports its height; it never splits, moves or drops lines,
   and knows no page, band, widow or orphan (PAG-1).

### Rejected

| Alternative | Why not |
|---|---|
| Shape each line as a substring (or with inserted context) | Changes joining at intra-word breaks and so the width; contradicts UAX #9 §3.5; copies or mutates the source. |
| Unbounded whole-string context | Lets characters of another level run influence shaping (measured with an embedding), contrary to UAX #9 §3.5. |
| Bound the context to the line | Makes a line boundary a shaping boundary: breaks joining inside a word (measured). |
| A generic text-context abstraction | Two optional integers on the request express the bound; nothing else needs it. |
| Keep counting trailing spaces (ADR-013 §4 as it was) | Right-aligned and centred lines would be displaced by invisible advance. |
| Trim trailing whitespace, or drop its glyphs | Deletes source or its glyph mapping; ranges would no longer tile, extraction would lose the spaces. |
| Hang only U+0020, or only UAX #14 class SP | A second definition of "trailing whitespace" beside the one BiDi applies; L1's set is exactly what reordering moves to the line's edge. |
| Re-shape the chosen line for layout | Wasted work, and a second chance for measured and drawn glyphs to differ. |
| A line-spacing multiplier now | No consumer; would be the first speculative style property. |

## Consequences

- `ShapingRequest.ContextStart` / `ContextEnd` (optional) and `BidiResult.GetLevelRun` and
  `GetTrailingWhitespaceStart` are new public API in `Reporting.Text`; `LaidOutLine.HangingWidth` is new and
  `LaidOutLine.Width` is the measured width. A line laid out alone (`LineLayout.LayoutLine`) and inside a block are
  identical.
- ADR-013 §4's "a trailing space counts toward the line's width" is superseded by decision 5; every other LB-1 rule is
  unchanged.
- Per text box, BiDi, itemisation and break opportunities are computed once; laying out 200 lines went from 1.5 s
  (Debug; quadratic) to about 0.1 s (linear). Level-run lookups are O(log n) on boundaries computed once per BiDi result.
  Shaping still repeats per candidate within a line; reusing it across candidates is a later, measured optimisation.
- BiDi formatting controls (LRE, RLE, PDF, LRO, RLO, LRI, RLI, FSI, PDI) stay in the source, its indices and the
  shaping context; the pinned HarfBuzz renders them, as default-ignorable characters, with a blank glyph - never
  `.notdef`, never ink (tested in both directions, wrapped and unwrapped). No control-character subsystem was added.
- Known limit: context reaches joining (and HarfBuzz's other context-sensitive decisions), not OpenType lookups that
  would span a break - Amiri's contextual substitutions across a ZWSP break differ from the unbroken word although
  both halves stay joined.
