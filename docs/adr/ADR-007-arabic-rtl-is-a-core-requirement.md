# ADR-007: Arabic/RTL support is a core requirement

## Status

Accepted — 2026-09-19

## Context

The first serious sample report is an Arabic invoice, and Arabic-speaking customers are a primary
market. Arabic is not "LTR text drawn from the other side":

- Letters change shape depending on their neighbours (joining forms), with ligatures and
  diacritic positioning. Turning characters into glyphs requires a **shaping engine** reading the
  font's OpenType tables.
- Real content is **bidirectional**: Arabic with embedded Latin words, invoice numbers, amounts,
  dates. Ordering follows the Unicode Bidirectional Algorithm (UAX #9), per paragraph, with a base
  direction.
- Line breaking must happen in logical order, with reordering per line; widths are only known
  after shaping.
- PDF has no notion of any of this: the PDF must contain the final glyphs, with the fonts
  embedded, *and* a mapping back to Unicode so text can be searched and copied.

Engines that assume `width = sum(char widths)` and `DrawString(text, x, y)` cannot be fixed later;
text measurement sits underneath layout, which sits underneath pagination. Retrofitting means
rewriting all three. Common "shortcuts" — reversing strings, substituting Arabic Presentation Forms
code points — break on mixed-direction text, numbers, diacritics and most fonts, and corrupt
copy/paste and search.

## Decision

1. Arabic, RTL and BiDi are requirements of the **first** text implementation, not a later epic of
   fixes. The hello-world sample already contains Arabic and an `rtl` direction.
2. Text layout uses a real pipeline: itemization (script/direction/font fallback) → UAX #9 BiDi →
   OpenType shaping with a HarfBuzz-class engine → UAX #14 line breaking → visual reordering per line.
3. **String reversal and presentation-form substitution are forbidden** as implementations of RTL.
4. The schema expresses direction as a text property (`direction: ltr|rtl`) and alignment logically
   (`start|center|end`). Page coordinates remain physical (x to the right).
5. The RenderedDocument carries shaped glyph runs plus the original logical-order text (ADR-003), so
   every exporter reproduces the engine's shaping exactly and can still emit searchable text.
6. Fonts are explicit, embeddable resources. The engine does not depend on fonts installed on the
   rendering machine.
7. The shaping/font library is infrastructure: it sits behind an interface owned by the layout
   engine and never appears in core models (ADR-008).

## Consequences

- The text stack is the first major technical risk and must be settled by a spike *before* layout
  code is written: shaping library, BiDi implementation, font loading, and a PDF backend that can
  draw glyph ids with embedded subsetted fonts. These choices are coupled and must be made together.
- Native dependencies (HarfBuzz) are likely; they must be packaged for Windows, Linux and macOS,
  and their licences must allow commercial redistribution.
- Text measurement is more expensive than naive measurement; shaping results will need caching.
- The test suite must include Arabic, mixed-direction and digit-handling cases from the first text
  ticket onwards, including visual/golden tests, because these bugs are invisible to anyone who
  cannot read the script.
- Further RTL-market needs are expected and become simple additions rather than rewrites:
  Arabic-Indic digits, Hijri dates, kashida justification, mirrored table column order.
- The web designer cannot reproduce this text stack exactly (ADR-002): design-time text is approximate.
