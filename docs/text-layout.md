# Text Layout

How a string from a report becomes positioned glyphs. This document is the map of the text layer;
the decision record behind it is [ADR-010](adr/ADR-010-text-stack-and-glyph-run-boundary.md).

Status: **implemented** - paragraph BiDi resolution and per-line run ordering (BIDI-1), itemisation (ITEM-1),
shaping of one item (TXT-2), static layout of one line into `DrawGlyphRun`s (LAY-1), line breaking: UAX #14
break opportunities plus width-constrained line selection (LB-1), and multi-line text layout: a range of text becomes
a block of measured, positioned lines stacked vertically (LAY-2, §12). **LAY-2 performs multi-line text layout but not
page pagination**: components, pages and page breaks belong to the report layout above it. **PAG-1 paginates
already-laid-out lines; it never reflows or reshapes text** (§13).

## 1. The stages, and who owns each

```text
Text (logical order, never modified)
  │
  ▼
1. Paragraph BiDi resolution      UAX #9  P1-P3, X1-X10, W1-W7, N0-N2, I1-I2, L1(1-3)     ✅ Reporting.Text
  │   → one embedding level per character
  ▼
2. Logical line range             UAX #14 opportunities (Reporting.Text) + shaped widths    ✅ Reporting.Text + Reporting.Layout
  │   → [start, length) in LOGICAL order                                                       (section 7)
  ▼
3. Visual BidiRuns of the line    UAX #9  L1(4), L2                                        ✅ Reporting.Text
  │   → directional runs, left to right as they appear on the page
  ▼
4. Script / font / language       each BidiRun → one or more ShapingItems                  ✅ Reporting.Text
   itemisation                    (pinned script data, font coverage, explicit fallback list)
  │   → homogeneous items: one direction, one script, one language, one exact font
  ▼
5. HarfBuzz shaping               one item per call                                        ✅ Reporting.Text (contracts)
  │                                                                                           + Reporting.Text.HarfBuzz
  │   → glyph ids, advances, offsets, clusters (UAX #9 L3 and L4 happen here)
  ▼
6. Glyph positioning              place shaped items; line box; alignment; baseline        ✅ Reporting.Layout
  │   → one LaidOutLine: DrawGlyphRuns at final positions (points)                            (section 6)
  ▼
7. Vertical line stacking         next line's top = previous Bottom + LineGap               ✅ Reporting.Layout
  │   → LaidOutTextBlock (TextBoxLayout)                                                      (section 12)
  ▼
8. Pagination of the block        whole lines onto page content areas, translated            ✅ Reporting.Layout
      → PaginatedTextBlock (TextPaginator)                                                     (section 13)
```

Stages 2 to 5 **iterate**: to know whether a candidate line fits, the line breaker must itemise and shape it
(see "Line breaking and shaping interact" in §4). Stage 1, the itemiser's analysis and the break opportunities are
computed once per text box; the chosen candidate's shaping is placed as it is (§12).

The canonical multi-line pipeline (LAY-2):

```text
Paragraph (logical text of the box)
  ↓ BiDi                                   once per text box
  ↓ LB opportunities (UAX #14)             once per text box
  ↓ candidate width selection using shaping   per line: visual runs → itemisation → HarfBuzz, context = the level run
  ↓ selected logical line                  absolute UTF-16 [start, length)
  ↓ visual BidiRuns → itemisation → HarfBuzz  (the chosen candidate's shaped runs, not shaped again)
  ↓ static horizontal layout               line box, alignment of the measured width, hanging trailing whitespace
  ↓ vertical line stacking
  ↓ LaidOutTextBlock
```

Two sentences that prevent most misunderstandings about this pipeline:

> **BiDi does not shape text.** It only assigns levels and orders runs. It knows nothing about fonts,
> glyphs, joining forms or widths, and it never changes a single character.

> **HarfBuzz does not perform paragraph BiDi resolution.** It shapes exactly one run in exactly one
> direction. Passing a mixed-direction paragraph to HarfBuzz as one RTL shaping run causes LTR segments
> such as Latin identifiers and numbers to be emitted in the wrong visual order, because the buffer was
> incorrectly treated as one RTL run (`INV-2026-00125` came out as `52100-6202-VNI` in the TXT-1 spike).
> That is a caller error, not a HarfBuzz defect.

Terminology: in this project **"mirroring" means Unicode bidi mirroring only** (UAX #9 rule L4: a
parenthesis or bracket in a right-to-left run is drawn with its mirrored glyph). It is never used for
wrongly ordered text.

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
| `BidiParagraph` | `Start`, `Length`, `Level`, `IsRightToLeft`. The separator that ends a paragraph belongs to it; CR LF stays together. `SeparatorLength` (0, 1, or 2 for CR LF) says how long that separator is, so that layout can leave it out of shaping (§6). |
| `BidiRun` | `Start`, `Length`, `Level`, `IsRightToLeft`. Always a **logical** range of `Text`. |

How the next stages use it:

```text
for each line [start, length) chosen by the line breaker:
    x = left edge
    for each run in result.GetVisualRuns(start, length):          // already in page order
        for each item in itemizer.Itemize(run):                   // section 4; LOGICAL order inside the run
            shaped = shaper.Shape(item.ToShapingRequest(fontSize))  // section 5
        place the shaped items of the run (right to left inside an RTL run); x += their advance widths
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
| L3 (combining marks follow their base in visual order) | Depends on glyphs and the font's mark positioning. | the shaper |
| L4 (mirrored glyphs such as parentheses in RTL runs) | Depends on the font (it may have mirrored glyphs or an `rtlm` feature). HarfBuzz mirrors automatically when told a run is right-to-left, using its own Unicode mirroring data — verified by `ShapingTests.Brackets_are_mirrored_in_right_to_left_runs`. Hence `BidiMirroring.txt` is not part of our data. | the shaper |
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

## 4. Stage 4: itemisation

Namespace `Reporting.Text.Itemization` (in `Reporting.Text`: pure managed code, no new project, no dependency).
It shapes nothing, measures nothing, breaks no lines, and never copies or reorders text.

### BidiRun ≠ ShapingItem

| | `BidiRun` | `ShapingItem` |
|---|---|---|
| Means | a logical source range with **one resolved BiDi direction/level** | a range that can be shaped with **one HarfBuzz call** |
| Homogeneous in | direction only | direction **and** script **and** language **and** exact font face |
| Produced by | `BidiResult.GetVisualRuns(line)` | `TextItemizer.Itemize(bidiRun)` |
| May contain | several scripts; characters its font lacks | neither |

A BidiRun is *not* a range that can necessarily be shaped in one go. Itemisation splits each BidiRun into
one or more ShapingItems; every item lies inside its run, inherits its direction, and refers to the
original logical string by absolute UTF-16 indices. Items carry no glyphs.

```csharp
var bidi     = BidiResolver.Resolve(text, ParagraphDirection.RightToLeft);
var itemizer = new TextItemizer(text, new ItemizationContext(fonts: [primary, fallback1, fallback2], language: "ar"));

foreach (var run in bidi.GetVisualRuns(lineStart, lineLength))        // visual order
    foreach (var item in itemizer.Itemize(run))                        // LOGICAL order inside the run
        shaped = shaper.Shape(item.ToShapingRequest(fontSize));        // TXT-2, unchanged
```

`ShapingItem`: `Text`, `Start`, `Length`, `Direction`, `Script` (ISO 15924), `Language` (BCP 47), `Font` (the
exact `FontFace`). Invariants, enforced by the item's constructor and by tests (including 3,000 random hostile
strings): length > 0; inside the BidiRun; the items of a run tile it exactly — no gaps, no overlaps; no item
starts or ends inside a surrogate pair; direction is the run's; script, language and font are always explicit.

**Why the analysis is per text, not per run.** Script and font of a character depend on context *outside*
its BidiRun: BiDi puts the `125` of `رقم 125` into a run of its own, yet its script must come from the Arabic
before it. So `TextItemizer` analyses the whole text once (three byte arrays: script, font, flags per UTF-16
position) and `Itemize(run)` merely cuts that analysis along a run. One itemizer per text; call it for every
run of every line. Immutable and thread-safe.

### Script resolution (Common / Inherited)

Source: the Unicode **Script** property from the pinned Unicode Character Database (`Scripts.txt`, with
ISO 15924 codes from `PropertyValueAliases.txt`), generated into a table exactly like the BiDi data — not
the .NET runtime, not the OS, not ICU, and not HarfBuzz. Rules, following UAX #24 §5 and common practice
(ICU's script runs, Chromium, Pango):

1. A character with a real script has that script.
2. **Common, Inherited and Unknown** characters — spaces, digits, punctuation, symbols, emoji — take the script
   of the text **before** them. `Invoice INV-2026-00125` and `العميل: أحمد - رقم 125` are therefore single
   items: the colon, hyphens, spaces and digits start nothing.
3. At the **start of a paragraph** there is nothing before them, so they take the first real script **after**
   them (`(123) abcd` is all Latin). A paragraph with no real script at all stays Common (`Zyyy`).
4. A **closing bracket takes the script of its opening bracket**, and the text after it continues from there
   (`abc (кириллица) def` → Latin, Cyrillic, Latin — the brackets are not split between two items). Uses the
   Bidi_Paired_Bracket data already pinned for BiDi, with canonical equivalents; 32 levels deep.
5. A **combining mark always takes the script of the character it follows**, whatever its own Script value
   (Arabic marks are mostly `Inherited`, but some are `Arabic`, and a mark can follow a base of another
   script). A mark never starts an item. The same goes for characters that need no glyph (joiners, directional
   marks, controls).
6. Context does **not cross a paragraph separator**; CR LF stays with the paragraph it ends.
7. **Inside one BidiRun, neutral characters at the very start of the run attach forward**, to the item after
   them (if that item's font can draw them). What precedes them lies in a *different directional run*, so it is
   the weaker context. Without this rule `abc ARABIC def` would give the space before `def` an item of its own,
   and ` - العميل أحمد محمد - ` would start with a three-character "Latin" item.

Not used: **Script_Extensions**. It refines rule 2 for characters shared by a few scripts (Arabic comma,
tatweel, some marks). With "take the script before" those characters already land in the right item whenever
they follow text of their own script — the normal case. The known imperfect case is such a character at the
very start of a paragraph or directly after text of an unrelated script. Adding `ScriptExtensions.txt` later
changes only this resolver.

### Font selection and fallback

**The only fonts are the ones the caller lists, in the caller's order** — primary first, then explicit
fallbacks (`ItemizationContext.Fonts`). There is no operating-system lookup, no "similar font", no hidden last
resort. A character that no listed font covers stays with the primary font and shapes to glyph 0: visibly, and
identically on every machine. A font registry (family/style → `FontFace`) is a later, separate concern; no
`IFontResolver` was introduced because nothing needs one yet.

**Coverage** — "can font X represent code point Y?" — is read from the font's own `cmap` table by a small
managed reader (`FontFace.Supports`), never by shaping and looking for tofu. It is parsed **once per
`FontFace`**, lazily and thread-safely, into sorted ranges cached on the `FontFace`; a query is a binary search
and allocates nothing. Subtable priority mirrors HarfBuzz's, formats 0/4/6/12/13 are read, and a test confirms
that for the real test font the answer equals HarfBuzz's nominal-glyph lookup for **all 1,114,112 code points**.

Rules:

1. The unit of font choice is a **base character with everything attached to it** — combining marks, joiners,
   variation selectors. One font for the whole unit: a mark is never shaped apart from its base.
2. Fonts are chosen **per word** (consecutive units of one real script), not per character: the word gets the
   first listed font that covers **all** of it. A word is never split between two fonts when one font can draw
   it, because a font boundary inside a word stops Arabic letters joining across it. (Primary font lacks the
   Arabic marks → the whole vocalised word moves to the fallback, not just the marked letters.)
3. Only if no single font covers the word is it split: each unit gets the first font covering all of it; failing
   that, the first covering its base (an emoji keeps its variation selector even if the emoji font lacks it);
   failing that, the primary font.
4. Characters that need no glyph never cause a font change.
5. A neutral unit (space, digit, punctuation) **stays with the font of the unit before it** when that font
   covers it, so a fallback phrase is one item rather than "word, space, word". If the fallback font lacks the
   character (say, a hyphen), it must come from another font and the run is split — that is the fonts' doing,
   and real Arabic fonts carry basic punctuation.

An item boundary appears exactly where the resolved script or the chosen font changes.

### Language

`ItemizationContext.Language` — from the report / text style — is copied to every item; `"und"` when
unspecified. It is never detected from the text and never read from the process or OS culture (a test switches
the culture to prove it). It reaches HarfBuzz through the item, where it selects localised glyph forms.

### Combining marks, emoji, supplementary characters

All positions are UTF-16 indices; both halves of a surrogate pair carry the same script and font, so no
boundary can fall inside a pair, and runs that would split one are refused. Tested: Arabic marks stay with their
bases (and keep their GPOS offsets when shaped); an emoji that needs a fallback font produces boundaries exactly
around its two code units; `emoji + VS16 + ZWJ + emoji` stays one item; supplementary characters before the
text shift indices by two. Colour emoji *rendering* is out of scope — this is about boundaries.

### Line breaking and shaping interact

Itemisation does not depend on where lines break, which is why it can be computed once per text. Line breaking
does depend on shaping: to decide whether a candidate line fits, the line breaker (LB-1) will take the candidate
range, get its visual BidiRuns, itemise them and **shape the items to measure them** — then either accept the
break or try a shorter range. Stages 2 to 5 of the pipeline therefore iterate; the itemiser and the BiDi result
are the parts that stay fixed across iterations.

## 5. Stage 5: shaping

Namespace `Reporting.Text.Shaping` holds the neutral contracts; `Reporting.Text.HarfBuzz` is the one
implementation. No HarfBuzz type, and no native handle, appears in any public API (a test enforces it).

### The production boundary

```text
BidiRun                       a DIRECTION boundary on one line (from GetVisualRuns)
   │
   ▼
ShapingItem                   one direction AND one script AND one language AND one font   (section 4)
   │
   ▼
ITextShaper.Shape(ShapingRequest)
   │
   ▼
ShapedRun                     glyphs in visual order + clusters + units
```

**`BidiRun` ≠ `ShapingItem`.** A BiDi run only says "these characters share a direction". What the shaper
gets is a `ShapingItem` produced by itemisation (§4), which additionally fixes script, language and the exact
font - `item.ToShapingRequest(fontSize)` is the whole hand-over. `ShapingRequest.ForRun(bidiRun, ...)` remains
for tests and tools that shape a run they already know to be homogeneous; production code goes through the
itemiser.

### Input: `ShapingRequest`

| Field | Meaning |
|---|---|
| `Text`, `Start`, `Length` | The **original logical string** and a UTF-16 range in it — the same indexing as `BidiRun`. The caller never reverses or copies text for a right-to-left run. The whole string is passed so the shaper sees the characters around the range as context (Arabic joining across run boundaries). A range may not split a surrogate pair. |
| `Direction` | `LeftToRight` / `RightToLeft`. Always explicit, always from BiDi. |
| `Font` | A `FontFace`: font **bytes** + face index, identified by content (`sha256:…#0`). No family names, no OS fonts, no font manager yet. |
| `FontSize` | **Points.** |
| `Script` | ISO 15924 (`"Arab"`, `"Latn"`). Optional *for now* — see "What is set explicitly". Will be supplied by itemisation. |
| `Language` | BCP 47 (`"ar"`, `"ur"`). Optional; `null` means `"und"`. |

### Output: `ShapedRun`

```text
ShapedRun
├── Text, Start, Length        the source range, still pointing into the untouched logical string
├── Direction, Font, FontSize
├── Script, Language           what was actually used (requested or inferred)
├── UnitsPerEm, Scale          Scale = FontSize / UnitsPerEm  (points per design unit)
├── AdvanceX, AdvanceY         totals, design units          AdvanceWidth = AdvanceX × Scale  (points)
└── Glyphs[]                   VISUAL order, left to right
      GlyphId                  index in the font; 0 = the font has no glyph for this character
      Cluster                  ABSOLUTE UTF-16 index into the ORIGINAL logical string (never run-relative)
      AdvanceX, AdvanceY       pen movement, design units
      OffsetX, OffsetY         placement relative to the pen, design units, Y UP
      UnsafeToBreak            cutting the run before this glyph requires reshaping
```

**Glyph order.** Always visual, left to right — draw in array order, moving the pen right. For an RTL run
the first glyph belongs to the *last* characters of the range.

**Clusters.** Never assume one character = one glyph:

| Case | Characters → glyphs | Cluster values |
|---|---|---|
| Arabic joining | 1 → 1, but a *different* glyph per context: the letter MEEM takes different glyph ids at the start, in the middle and at the end of a word | one per letter |
| Ligature, `office` | `ffi`: 3 characters → 1 glyph | `0, 1, 4, 5` |
| Base + marks, vocalised "Muhammad" | 8 characters → 8 glyphs in 4 clusters; mark glyphs have advance 0 and GPOS offsets | `7, 4, 4, 4, 2, 2, 0, 0` |
| Supplementary character | 2 UTF-16 code units → 1 glyph | `0, 1, 3` |

A cluster is the smallest group of consecutive characters whose glyphs cannot be attributed to the
characters individually.

**The cluster contract (normative).** `ShapedGlyph.Cluster` is the **absolute UTF-16 index, into the
original logical .NET string, of the first code unit of the glyph's cluster.** It is never an index
relative to the shaped range, to a `BidiRun`, to a substring or to a shaper's internal buffer, and never a
count of code points.

```text
source text   "ABC " + <Arabic word> + " XYZ"
UTF-16 index   0123     4 ...
                        ^ the Arabic run begins at 4

glyph of the first Arabic letter:   Cluster = 4      (NOT 0)
```

Consequences, all enforced:

- For every glyph of a run: `run.Start <= Cluster < run.Start + run.Length`.
- A multi-character cluster is named by the index of its **first** code unit: the `ffi` ligature of
  `"Total: office rent"` has `Cluster = 8` and `GetClusterRange` = (8, 3); a base with two marks at 8 gives
  three glyphs that all carry 8.
- Indices are UTF-16 code units, exactly like `string`, `BidiRun` and `ShapingRequest`. Two emoji before an
  Arabic word put its first letter at 5, not at 3. A cluster never points at the low half of a surrogate
  pair, and a request that would split a pair is refused.
- Values are monotonic: non-decreasing for LTR runs, non-increasing for RTL runs (glyphs are in visual order).

This is a property of **our model, not of HarfBuzz**. `ShapedRun`'s constructor verifies it for every glyph
and throws otherwise, so a shaper — or a future version of a binding — that reported relative, scalar or
out-of-range values fails immediately and loudly instead of corrupting text extraction, selection and line
breaking later. In `HarfBuzzTextShaper` the translation is one named value (`clusterOrigin`), which happens
to be 0 because the whole string is handed to HarfBuzz with an item range. `ShapedRunContractTests` prove
the enforcement without any shaping library; `AbsoluteClusterTests` prove that HarfBuzz delivers it, always
on ranges that do not start at zero.

`ShapedRun.GetClusterRange(glyphIndex)` returns the cluster's characters. Clusters are what PDF text
extraction, hit testing, selection and line breaking will be built on. The cluster level is *graphemes*: a
mark is never separated from its base.

### Units — how 12 pt becomes numbers

```text
font file         glyph advance = 471 design units, unitsPerEm = 1000
HarfBuzz font     scale is set to unitsPerEm  →  HarfBuzz reports 471, unchanged   (no ppem, no ptem, no DPI)
ShapedGlyph       AdvanceX = 471                                       integer, lossless, size-independent
ShapedRun         Scale = FontSize / UnitsPerEm = 12 / 1000 = 0.012
                  471 × 0.012 = 5.652 pt
layout            stays in points: the rendered model is points (ADR-011), and LAY-1 takes its geometry in points.
                  Report geometry arrives in millimetres (ADR-009) and will be converted once, by the report
                  layout above LAY-1 (× 72 / 25.4). Device pixels = points × dpi / 72, in a viewer only
```

Shaping never sees pixels or DPI. Font size does not influence which glyphs are chosen (no hinting, no
device tables, no optical sizing), so the same shaping result is valid at every size. All offsets use the
font's coordinate system, **Y up**; the page is Y down — the flip happens once, in layout, next to the
unit conversion.

### Measurement: six different things

| | What it is | Where it comes from | Used for |
|---|---|---|---|
| **Advance** | how far the pen moves: per glyph (`ShapedGlyph.AdvanceX`) and per run (`ShapedRun.AdvanceWidth`, the sum). Marks have advance 0. | shaping | line breaking, alignment, placing the next run. **The** width of text for layout. |
| **Glyph bounds** | the box around the *ink* of one glyph. It can be narrower than the advance or overhang it on either side; a space has no ink at all, yet has an advance. | `ITextShaper.TryGetGlyphBounds` → `GlyphBounds` | clipping and overflow checks. Never line breaking, never line height. |
| **Ascender** | the font's recommended distance from the baseline **up** to the top of the line's content area | `FontMetrics.Ascent` | the line box |
| **Descender** | the same, **down** from the baseline. Exposed as a positive distance (font files store it negative). | `FontMetrics.Descent` | the line box |
| **Line gap** | extra space the font recommends between one line's descent and the next line's ascent. Often 0. | `FontMetrics.LineGap` | default line spacing |
| **Line height** | a **layout decision**, not a font property: by default ascent + descent + line gap (`FontMetrics.DefaultLineHeight`); a report may later override it (fixed leading, a spacing factor). | layout | distance between baselines |

Ascender, descender and line gap are **font-wide**: they are the same for every line set in that font at
that size, whatever characters the line contains. They come from `ITextShaper.GetFontMetrics(font)`, in
design units, from HarfBuzz's font extents (which choose between the font's `hhea` and `OS/2` tables the
standard way); the TXT-1 spike showed Skia reports identical numbers, so PDF output and layout agree.
Amiri at 12 pt: ascender 13.488 pt, descender 7.608 pt, line gap 0 → default line height 21.096 pt.

**Line height is never "the tallest glyph on the line".** A line of `aaa` and a line of `Ajg` in the same
font have the same height; computing it from glyph bounds makes lines jitter with their content and
breaks baseline alignment across columns. When a line mixes fonts, layout takes the maximum ascender, descender and
line gap of the fonts on it, the style's primary font always included (§6) — still font metrics, still not ink.

Shaped width ≠ sum of the glyphs' nominal widths (contextual forms, kerning): text cannot be measured
without shaping it.

### Cutting a shaped run (for the future line breaker)

Shaping uses context *across* the range boundary for joining, but the font's contextual substitutions only
match glyphs *inside* the buffer. Measured: cutting the word "Muhammad" after its second letter gives that
letter a joined form — but not the special "before meem" form it has in the whole word. HarfBuzz flags the
glyph after such a point `UnsafeToBreak`. Consequence: a line breaker may slice a shaped run only at safe
points and must **reshape** otherwise. The flag is carried in the model for that purpose.

### What is set explicitly, and what HarfBuzz may infer

| Buffer property | How it is set | Why |
|---|---|---|
| direction | explicit, from the request | BiDi decided it. Never guessed. |
| language | explicit: the request's, else `"und"` | HarfBuzz's default comes from the **process locale**, and language changes glyphs (measured: Urdu and Sindhi select different digit forms). It is never taken from the culture, the environment or the OS. |
| cluster level | explicit: monotone graphemes | stable cluster semantics, see above |
| text flags | explicit: beginning / end of text when the range touches the ends of the string | correct contextual behaviour at text edges |
| font scale | explicit: unitsPerEm | results in design units; no DPI |
| **script** | explicit: **supplied by itemisation** from the pinned Unicode Script data (§4). If a caller passes no script, HarfBuzz infers one from its own Unicode data - a fallback kept for tools and tests, not used by the production path | Measured: with no script, or the wrong one, Arabic is **not joined at all**. Supplying it removes the last dependency on HarfBuzz's Unicode data for *choosing* the shaping engine. |

`Language.Default` and every other locale-derived default are never used. Script and language reach the shaper
through the `ShapingItem`: the script from itemisation, the language from `ItemizationContext.Language` (the
report / text style; `"und"` when unspecified). A `BidiRun` is a direction boundary only and is not a shaping run.

### Resource ownership and thread-safety model

```text
font bytes / blob     reusable immutable data      an unmanaged COPY owned by the shaper; blob made immutable
       ↓
face                  reusable after creation      made immutable
       ↓
font                  IMMUTABLE AFTER CONFIGURATION (OpenType functions, scale = unitsPerEm), enforced natively
       ↓              with hb_font_make_immutable. Nothing request-specific is ever written to it.
buffer                ALWAYS per shaping operation  created, filled, shaped, read and destroyed inside one
                                                    Shape call, on one thread. Never shared, pooled or reused.
```

| Object | Owner | Lifetime | Mutable? | Crosses threads? |
|---|---|---|---|---|
| `FontFace` (managed bytes) | the caller | any | no | yes |
| native font memory, blob | the shaper | until `Dispose` | no | yes (read-only) |
| face | the shaper, one per `FontFace.Id` | until `Dispose` | no, after creation | yes |
| font | the shaper, one per `FontFace.Id` | until `Dispose` | **no, after configuration** | yes |
| buffer | one `Shape` call | that call | yes | **never** |
| `ShapedRun` | the caller | any; holds nothing native; outlives the shaper | no | yes |

**The shared font carries no size.** Results are in design units and size is applied afterwards as a
number (`ShapedRun.Scale`), so one immutable font serves every size and its key is `FontFace.Id` alone.
If font state ever grows — variable-font axes, a point size for optical sizing or tracking, synthetic
styles — that state becomes part of the key of the immutable font (conceptually
`FontFace.Id + FontSize + VariationAxes`), or a font is created per configuration. **A shared font is
never mutated between requests.** The public API already permits either choice: a request carries the font
and the size, the shaper decides how to map them to native objects, and no caller can observe sharing.
No cache beyond "one font per face" exists, and none is needed yet.

**What is guaranteed about threads, and on what grounds.** The methods of *one `HarfBuzzTextShaper`* may
be called concurrently. That is a statement about this class — not a claim that HarfBuzz objects may be
shared freely. It rests on the model above: blob, face and font are immutable before a second thread can
see them (the condition under which HarfBuzz documents them as usable concurrently); buffers, the only
mutable objects, are confined to one call; the table of loaded fonts is guarded by a lock; `Dispose` takes
a write lock, so it waits for calls in flight, and later calls throw `ObjectDisposedException`. The stress
test (16 threads, one shaper, identical results) is supporting evidence for this reasoning, not a
substitute for it. Create one shaper per application or rendering session and dispose it at the end.

The unmanaged copy of the font exists because letting the binding manage font memory (`Blob.FromStream`)
crashed inside `hb_shape` after a garbage collection in the spike; a test forces compacting collections
between calls to guard it.

Performance, sanity level only: a 26-character Arabic line shapes in single-digit microseconds; 100,000
calls show no memory growth.

### Deployment: native HarfBuzz library

HarfBuzz is a native library. **Which native binary gets deployed is the application's decision, not this
library's**, so `Reporting.Text.HarfBuzz` references the managed binding (`HarfBuzzSharp`) and nothing else.

| Platform | Where the native library comes from | What an application must do |
|---|---|---|
| Windows (x86, x64, arm64) | `HarfBuzzSharp.NativeAssets.Win32`, a dependency of the `HarfBuzzSharp` package itself | nothing |
| macOS | `HarfBuzzSharp.NativeAssets.macOS`, likewise a dependency of `HarfBuzzSharp` | nothing |
| **Linux** (glibc and musl/Alpine; x64, arm64, arm, …) | `HarfBuzzSharp.NativeAssets.Linux` — **not** referenced by `HarfBuzzSharp` | **add the package to the executable**, at exactly the binding's version: `<PackageReference Include="HarfBuzzSharp.NativeAssets.Linux" Version="[14.2.1.201]" />` |

This applies to every deployable: `Reporting.Cli` (which references it, with SkiaSharp's Linux natives), the future `Reporting.Server`, a desktop host, a
customer application using the SDK — and test projects that must run on Linux CI.
`Reporting.Text.HarfBuzz.Tests` does exactly this today and a test checks that its version equals the
library's pin. Without the package, the first shaping call on Linux fails with `DllNotFoundException` for
`libHarfBuzzSharp`. After deployment, `HarfBuzzTextShaper.NativeVersion` reports the engine that was
actually loaded; applications should log it at start-up and may compare it with
`HarfBuzzTextShaper.ExpectedNativeVersion`.

CI (CI-1, `.github/workflows/ci.yml`) runs the whole suite on Windows and on Linux (`ubuntu-latest`: glibc, x64).
macOS, musl/Alpine and arm64 have not been run. Two Linux findings so far:
- Skia's Linux native library needs fontconfig on the machine (`libfontconfig1`). `ubuntu-latest` has it; the
  `mcr.microsoft.com/dotnet/sdk:10.0` image does not, and the PDF-writing tests fail there until it is installed.
- Skia on Linux loads fonts with FreeType, which rejects a TrueType font without `loca`/`glyf` that Skia on Windows
  and HarfBuzz accept. Real fonts have those tables; the synthetic test fonts now do too.

## 6. Stage 6: static line layout (LAY-1)

> **`LineLayout` lays out ONE line whose range the caller has chosen. It does not perform line breaking.** Where a
> line ends is decided by `LineBreaker` (§7), from UAX #14 break opportunities and shaped widths, and each chosen
> range is handed here as it is. A range may *end* with one hard break; it may not contain one (see "Separators").

`Reporting.Layout` references `Reporting.Text` and `Reporting.Rendering` only - no shaping library, no report schema
(the report engine that reads a `ReportDefinition` is a later ticket and sits above this). One class does the work:

```csharp
var layout = new LineLayout(shaper);                                   // any ITextShaper; HarfBuzzTextShaper in production
var style  = new LineStyle(new ItemizationContext([primary, fallback], language: "ar"),
                           fontSize: 12, ParagraphDirection.RightToLeft, LineAlignment.Right);

LaidOutLine line = layout.LayoutLine(text, start, length, style, new LineArea(left: 56.7, top: 56.7, width: 481.9));

line.GlyphRuns                                  // ImmutableArray<DrawGlyphRun>: page order, final positions - what goes on a RenderedPage
line.Left, line.Right, line.Width               // where the content is, points
line.Top, line.Ascent, line.Baseline, line.Descent, line.Bottom, line.Height, line.LineGap
line.Overflows, line.Overflow                   // wider than the area? by how many points?
line.SourceStart, line.SourceLength, line.SeparatorLength, line.ContentLength, line.IsRightToLeft
```

Everything the caller gives and gets is in **points**, page coordinates, Y down. Style and geometry are separate
inputs: the fonts, size, base direction, alignment and colour describe the text; the `LineArea` says where it goes.
`LaidOutLine` is a layout-layer result: the rendered model receives only the glyph runs, never the intermediate
numbers. The class holds no state, so one instance may be used from several threads provided the shaper allows
concurrent calls (the `ITextShaper` contract asks for it; `HarfBuzzTextShaper` provides it).

### What one call does

```text
1. BidiResolver.Resolve(text, style.Direction)           the WHOLE text: BiDi looks at context outside the line
2. the paragraph the range lies in                        the range must not cross a paragraph separator (else: refused)
3. the range without its trailing hard break              structure, not text to draw (see below); a break inside: refused
4. bidi.GetVisualRuns(start, length)                      the line's directional runs, LEFT TO RIGHT as on the page
5. for each run: itemizer.Itemize(run)                    ShapingItems in LOGICAL order (script / font / language)
6. for each item: shaper.Shape(item.ToShapingRequest(size))
7. line box from the participating fonts' metrics; alignment inside the area; the pen walked once along the line
8. one DrawGlyphRun per shaped item, at (pen x, baseline), glyphs at final positions
```

Each call resolves BiDi and itemises the whole text. A caller laying out many lines of one text should not call it
per line: `TextBoxLayout` (§12) does that work once per text box and places each line with the same internal steps.

### Order on a line

Page order comes from `GetVisualRuns` (UAX #9 L2); it is **not** `SourceStart` order, and no string is ever reversed:

```text
for each BidiRun of the line, in VISUAL order (left to right):
    items = itemizer.Itemize(run)            LOGICAL order inside the run
    shape every item                         each ShapedRun's glyphs are in visual order already
    right-to-left run: place its items in REVERSE - the first item in reading order is the RIGHTMOST one
```

Verified with the production APIs (`TextPipelineIntegrationTests`): `marhaba aalam` in a primary font that lacks AIN is
one right-to-left BidiRun that itemisation splits into two items - `[0,6)` primary, `[6,10)` Amiri - in logical order;
on the page the Amiri item is the left one. Sorting items by `Start` would draw the words the wrong way round.

### The line box and the baseline

Text is positioned on its **baseline**, never by the top-left of glyph bounds, and the line box is made of **font
metrics**, never of the ink of the glyphs that happen to be present (§5, "Measurement"):

```text
Top ─────────────────────────  the top of the line box: LineArea.Top, given by the caller
   ↓ Ascent                     the largest ascent among the participating fonts
Baseline ────────────────────  Top + Ascent - every run of the line sits on it
   ↓ Descent                    the largest descent among the participating fonts
Bottom ──────────────────────  Top + Height,  Height = Ascent + Descent

LineGap                         the largest line gap among the participating fonts, reported separately: the
                                recommended extra space BELOW this line before the next. Not part of the line box.
```

**Participating fonts** are the style's primary font - always, so that an empty line has a height and the box never
shrinks below the font the text is set in - plus every font a run on the line actually uses. A fallback font that is
taller than the primary makes the whole line taller, not just its own run; a fallback that is not used on this line
takes no part. A line therefore never invents a baseline per run. The caller who stacks lines (LB-1, page layout) puts
the next line's top at `Bottom + LineGap` - which for a single-font line equals `FontMetrics.DefaultLineHeight` at
that size. Numbers: Amiri at 12 pt has ascent 13.488 pt, descent 7.608 pt, line gap 0; the synthetic test fonts
9.6 / 2.4 / 0.

`Top`, `Baseline`, `Ascent`, `Descent` and `Bottom` are the five vertical notions to keep apart; a component's top
(a report concept) will be the caller's business, and glyph bounds (ink) are never used for positioning.

### Units: one formula

Shaping delivers integers in font design units (§5); the rendered model is points. LAY-1 owns the conversion, and
there is one formula, used for glyph positions, advances and metrics alike:

```text
points = designUnits × FontSize / UnitsPerEm             (= designUnits × ShapedRun.Scale; FontMetrics.ToPoints)
```

No DPI, no pixels, no screen scale anywhere. `UnitConversionTests` prove it at eight sizes and with a 2048-unit em.

### ShapedRun → DrawGlyphRun

`GlyphRunConversion` is the production version of the transformation RD-1 sketched, done here once for every
exporter and viewer (ADR-011: positions in a `RenderedDocument` are final):

```text
penX = 0, penY = 0                         integers, design units
for each glyph in the ShapedRun's order:  (visual order; never re-sorted, never reversed by us)
    X =  (penX + OffsetX) × Scale          points, relative to the run's origin
    Y = -(penY + OffsetY) × Scale          Y down; a raised mark gets a negative Y; a zero is 0, never -0
    Cluster unchanged                      absolute UTF-16 index into the same string instance
    penX += AdvanceX;  penY += AdvanceY    the pen moves AFTER the glyph; marks (advance 0) do not move it
```

The run's origin is `(pen x on the line, Baseline)` and its `AdvanceWidth` moves the line's pen to the next run. The
pen stays in integer design units and each glyph is scaled on its own, so rounding does not build up along a run.
The font identity crosses by its text form (`FontResourceId.Parse(font.Id)`); no exporter repeats any of this.

### Alignment and direction

Alignment is **physical** - `Left`, `Center`, `Right` - inside the given width:

```text
Left = Area.Left + (Area.Width - Width) × { 0 | 0.5 | 1 }
```

Direction and alignment are separate properties. A right-to-left paragraph does **not** mean right alignment: an RTL
line with the default `Left` alignment starts at the left edge, its glyphs still in right-to-left visual order. The
report schema's logical `start` / `end` will be resolved to a physical value by the report layout above this
(`start` = `Right` for an RTL style), not here. No justification, no distributed alignment.

### Overflow

`Width` is the line's MEASURED width: every advance except its trailing whitespace, which hangs (ADR-014, §12);
`HangingWidth` is that whitespace's advance, drawn beyond the measured content on the paragraph's end side.

When `Width > Area.Width` the line is laid out **at its real width** and says so: `Overflows` is true and `Overflow`
is the excess in points. It is not wrapped (that is LB-1), not truncated, not scaled, not given an ellipsis, and not
clipped - the rendered model has no clip command, and one is added only with the first feature that needs it and the
exporter support that draws it (RD-2). The overflow goes where the alignment implies: right for `Left`, left for
`Right`, both sides for `Center`.

### Separators and control characters

Structural characters must not be drawn as glyphs - a font has no glyph for them (measured with Amiri: LF, CR, TAB,
NEL and U+001C all shape to glyph 0, a visible box 364 units wide). Two rules exist, stated in layout and not hidden
in the shaper; the characters they concern come from the two Unicode algorithms, never from a list of our own, and
the source text is never edited to apply them:

| Character(s) | In the range | Layout |
|---|---|---|
| **Structural hard break**: a UAX #14 mandatory break - BK (VT, FF, U+2028, U+2029), CR, LF, NL, CR LF as one unit - from `LineBreakResolver`, or the separator that ends a UAX #9 paragraph (the same characters plus U+001C..U+001E) from `BidiParagraph.SeparatorLength` | at the **end**, once | **accepted, not drawn**: the units stay in the line's source range (`SeparatorLength`), no glyph run covers them; the same for a range that ends inside CR LF |
| Structural hard break | anywhere else, or a second one before the end | **refused** (`ArgumentException`): the caller supplied more than one line. `LineBreaker` never produces such a range |
| TAB, U+0009 | anywhere in the content | **refused** (`NotSupportedException`, with the index), in `LineLayout` and `LineBreaker` alike: UAX #14 classifies around it (BA), tab stops are not defined; deferred to a ticket of its own rather than invented |
| every other character, including other controls (U+0001, U+001F, DEL, ZWSP, ...) | anywhere | **shaped as it is** with whatever glyph the font has; never discarded silently. A complete control-character policy is deliberately not part of this |

Since LB-1 the hard-break classification is `LineBreakResolver`'s (UAX #14), and LAY-1's provisional rule (paragraph
separators plus U+2028) delegates to it; the one visible change is that VT and FF, "shaped as they are" before, are
hard breaks now, as the standard says. Where the two algorithms disagree - U+001C..U+001E end a paragraph to UAX #9 but
are class CM to UAX #14 - the paragraph wins, because a line never spans paragraphs.

Indices are never renumbered: `"ABC\n" + arabic` laid out as `[4, 9)` gives clusters 8..4, exactly as in the string,
and `"ABC" + U+2028 + "DEF"` laid out as `[4, 7)` gives clusters 4, 5, 6.

### Fonts

Fonts reach layout as the text pipeline's own objects: `ItemizationContext` = the ordered `FontFace` list (primary
first, then fallbacks, ADR-012) plus the language. Nothing maps a family name to files yet - the caller has bytes -
and no OS font is ever involved. The output names fonts by identity only (`FontResourceId`); the bytes stay with the
`FontFace` the host owns. How font bytes reach an exporter is still ADR-011's open question.

### What LAY-1 does not do

Choosing where lines end (§7) · anything about components, pages, margins or millimetres (the report layout above) · tab stops ·
a control-character policy beyond the table · clipping · vertical alignment (text is set from the line top; the
schema has none yet) · a language from the report (the caller passes one; `"und"` otherwise) · justification.

## 7. Stage 2: line breaking (LB-1)

Two questions, kept apart in two projects:

```text
logical text (never reordered, reversed, trimmed or copied)
  │
  ▼  A. Where may a line end, and where must it?     UAX #14                         Reporting.Text.LineBreaking
  │     → LineBreakOpportunity[]: absolute UTF-16 boundaries, Allowed | ConditionalHyphen | Mandatory
  ▼  B. Given a width, which legal end do we use?    shaped widths                   Reporting.Layout.LineBreaker
  │     → BrokenLine[]: logical source ranges, why each ended, whether it overflows
  ▼  for each chosen range: LineLayout.LayoutLine    BiDi → visual runs → itemisation → shaping → positioning (§6)
```

**Line breaking happens in logical order.** Ranges are chosen on the unreordered text; BiDi runs per chosen line,
afterwards, inside `LayoutLine`. No visual string exists at any point.

### A. Break opportunities: `LineBreakResolver` (Reporting.Text)

```csharp
LineBreakResult breaks = LineBreakResolver.Resolve(text);     // or Resolve(text, start, length): the range is its own text
breaks.Opportunities          // ImmutableArray<LineBreakOpportunity>, increasing Index; never at Start (LB2), always at End (LB3)
breaks.IsBreakOpportunity(i)  // O(1)
```

`LineBreakOpportunity(Index, Kind, HardBreakLength)`: `Index` is a **boundary** - the absolute UTF-16 index of the
first code unit of the line that would start there (`"ABC DEF"` → 4) - and never lies inside a surrogate pair; `Kind`
is `Allowed` (÷), `ConditionalHyphen` (÷ after a SOFT HYPHEN, below) or `Mandatory` (!); `HardBreakLength` is 1 or 2
when a hard line break - BK, CR, LF, NL, or CR LF as one unit - ends just before the index, and 0 otherwise, including
at the end of the text. The end of the range is always a mandatory opportunity (LB3); a hard break at the very end
coincides with it.

**LB1, the default resolution** - the one place where UAX #14 lets "criteria outside the scope of this algorithm"
decide. There are none here (no locale, no dictionary, no object), so the standard's default table applies exactly:
AI, SG and XX → AL; SA with General_Category Mn or Mc → CM, every other SA → AL; CJ → NS. CB has no row in that table
and stays CB, for LB20 to break before and after it. Consequences, each pinned by a focused test that first checks the
unresolved class in the table: `a§b` and a lone surrogate between letters do not break (AL, not ID); a Thai, Khmer or
Myanmar mark stays with an ideograph before it (CM); a Thai, Lao or Khmer run without spaces has no break inside (AL
× AL - no dictionary); a small kana cannot start a line after an ideograph (NS, not the "loose" Japanese ID);
`a<U+FFFC>b` breaks on both sides of the object.

**SOFT HYPHEN is a conditional break.** U+00AD is HH in Unicode 18, so the rules allow a break after it (never before
it, and not after a word-initial one). Legally that break is like any other, but it is not an ordinary one: when the
line does not break there, SHY is an invisible format character; when it does, the line end may need a visible
presentation - a hyphen of some shape, a hyphen at the start of the next line, a spelling change ("tug<SHY>gummi" →
"tugg- / gummi"), or nothing - which depends on language and script (UAX #14 §5.4). The resolver does not decide that;
it reports the break as `ConditionalHyphen` so that no consumer can take it for an ordinary break (layer B does not
select it in LB-1, see B). The kind comes from
the character (SHY, with any marks LB9 attaches to it), not from the class: U+2010 HYPHEN is HH too and visible, so a
break after it is `Allowed`. A break after the space that follows a SHY, the end of the text, and a hard break are not
conditional. The conformance harness checks the kind of every opportunity in the suite independently (65 breaks after
a soft hyphen in Unicode 18).

The implementation is the Unicode 18.0.0 revision of UAX #14 (revision 57), rule by rule, in the order of the
standard, in `LineBreakResolver.Analysis.Decide` so that it reads next to the specification: LB1 resolves AI, SG,
XX → AL, SA → CM or AL by General_Category, CJ → NS, and leaves CB for LB20 (above); LB4-LB8a look at code points; LB9 and LB10 are applied
structurally first - a base character with its combining marks and joiners is one *element*, an unattached mark is
an AL element with the properties of U+0041 - and LB11-LB31 look at elements, the multi-element rules (LB15a/b,
LB19a, LB20a, LB21a, LB25, LB28a, LB30a) served by three precomputed arrays (number chains, regional-indicator run
lengths, the element before a run of spaces). Data: `Line_Break` from `DerivedLineBreak.txt` plus six flags -
`$EastAsian` (East_Asian_Width F/W/H), Extended_Pictographic, Cn, Mn/Mc, Pi, Pf - generated into
`UnicodeLineBreakData.g.cs` (§9). Default rules only: no tailoring, no locale, no dictionary segmentation (Thai, Lao
and Khmer words are unbreakable inside, as the SA classes resolve to AL/CM), no hyphenation. Tailoring can be added
later in front of the rule chain without rewriting it.

**Unicode 18** (revision 57): U+00AD SOFT HYPHEN moved from BA to HH (Unambiguous Hyphen) - a break after a word-initial
soft hyphen is no longer allowed (LB20a), nor after a Hebrew letter's soft hyphen before non-Hebrew (LB21a) -,
U+2012 FIGURE DASH and U+2013 EN DASH moved from HH to BA, and LB12a became `[^SP HY HH] × GL`: no break between an
EN DASH and a NO-BREAK SPACE. Focused tests cover them, and the suite exercises them: reverting the LB12a change fails
9 cases, treating HH as BA fails 28.

**Acceptance:** all **19,346** cases of `LineBreakTest.txt` pass, none skipped (`LineBreakConformanceTests` prints
executed / passed / failed / skipped and fails on implausibly few cases). The harness was checked by mutation:
weakening LB21 (481 failures), LB18 (7,255), LB30a (2), LB9 or the Unicode 18 rules each fails it.

What it is not: not a grapheme segmenter (UAX #14's own CM and ZWJ rules decide, and the tests cover Arabic and Latin
marks, emoji ZWJ sequences and supplementary characters); not a paragraph splitter (U+001C..U+001E are class CM here;
UAX #9's paragraphs are a separate concept that layer B honours); not aware of TAB semantics (TAB is class BA; layout
refuses it).

### B. Width selection: `LineBreaker` (Reporting.Layout)

```csharp
ImmutableArray<BrokenLine> lines = new LineBreaker(shaper).BreakLines(text, start, length, style, width);
foreach (var line in lines)
    layout.LayoutLine(text, line.Start, line.Length, style, area);   // accepted as it is
```

`BrokenLine(Start, Length, BreakKind, IsOverflowing)`: a logical source range; `BreakKind` is `Wrap` (an allowed
opportunity chosen for width), `Mandatory` (a hard break, or the end of a UAX #9 paragraph) or `EndOfText`; a fourth
value, `ConditionalHyphen`, is reserved for the future conditional-break presentation and is **never produced in
LB-1** (below). The lines tile the range exactly; an empty range is one empty line; a hard break at the end of the
range ends the last line and starts no empty one; an empty paragraph (`"a\n\nb"`) is a line of its own.

**Unicode line-break legality and visual break presentation are separate concerns.** Layer A answers the first, for
every opportunity. Layer B may only take a break whose line it can measure *completely*, as it will be drawn - a
**supported** break. The rule is: *choose the furthest supported legal break whose complete visual presentation can be
measured and fits the available width* - not every legal Unicode opportunity regardless of whether its presentation
exists. In LB-1 every opportunity is supported except a conditional break (a soft hyphen). Mandatory breaks remain
mandatory.

The rule, per line from the current position:

1. the candidates are the supported opportunities ahead, in order, up to and including the first mandatory one - a
   hard break, or the end of the paragraph or of the range (the paragraph end is a candidate even where UAX #14 has
   none: U+001C..U+001E, including right after a soft hyphen);
2. each candidate is measured by the production pipeline - the same `ShapeLine` that `LayoutLine` renders with - over
   its content, i.e. without its trailing structural break; the walk stops at the first candidate that does not fit
   (extending a line never makes it narrower: advances are not negative);
3. the furthest candidate that fits ends the line; a mandatory candidate ends it as soon as it is reached;
4. if not even the first candidate fits, the line is that smallest supported legal segment and is `IsOverflowing`. No
   prohibited boundary is ever used, nothing is cut, and there is no emergency character-by-character breaking
   (ADR-013).

Every source character belongs to exactly one line. Every character counts toward its width except the line's
**trailing whitespace, which hangs** - Reporting's layout policy (ADR-014, amending ADR-013 §4), informed by Unicode
line-layout guidance (UAX #14 notes that spaces at the end of a line are ordinarily not measured for fit; it defines
break opportunities, and line fitting is higher-level layout). For the characters UAX #9 rule L1 returns to the
paragraph level at the end of the line: the characters stay in the source range; their glyphs and advances stay in the glyph runs (a SPACE has an advance and usually no ink - nothing is deleted); their width is excluded from fitting and alignment and reported as `HangingWidth`. So `"aaa "` fits where `"aaa"` fits. Leading whitespace is
measured. Nothing is trimmed, collapsed or normalised. `UnsafeToBreak` plays no part: it says whether shaping can be
*reused* across a boundary, not whether a break is legal, and LB-1 reuses no shaping.

**Soft hyphen - V1 policy, a known capability limitation (not a Unicode conformance failure).** LB-1 implements
Unicode SHY opportunity detection (layer A, conformant, reported as `ConditionalHyphen`), but V1 width layout
deliberately does **not** take SHY opportunities, because language/script-sensitive break presentation has not been
implemented yet. Why measuring the source is not enough - measured with HarfBuzz 14.2.1 and Amiri at 12 pt:

- an **unbroken** SHY is invisible and adds nothing: HarfBuzz turns this default-ignorable character into the font's
  blank space glyph with zero advance, so `co<SHY>op` is exactly as wide as `coop` (22.86 pt, kerning unchanged);
- a source range **broken** at the SHY, `co<SHY>`, shapes to exactly the width of `co` (10.92 pt): HarfBuzz shapes the
  characters it is given and creates no hyphenation presentation - that is not its job. The real line end might need
  a hyphen (U+2010 would add 4.43 pt here; other scripts use other shapes), a spelling change, or nothing (UAX #14
  §5.4). A fit measured on the source would be a claim about a line that is not known.

So a `ConditionalHyphen` opportunity is **not a candidate**: the line runs on to the next supported break; if a word's
only breaks are soft hyphens and it does not fit, the word overflows whole (`IsOverflowing`) - never broken anywhere
illegal instead, never broken at the SHY as if it were a zero-width break. The source is untouched either way.
`BreakKind.ConditionalHyphen` stays in the model, unproduced, and layer A's `LineBreakResult` keeps every conditional
opportunity visible for diagnostics. A future ticket adds the capability: conditional break → language/script-aware
presentation (an inserted hyphen glyph, a spelling transformation, or no visible glyph) → re-measure the final line.
Not in LB-1: no hyphenator, no hyphen-glyph provider, no dictionaries, no U+2010 insertion, no spelling changes.

**Cost.** BiDi and itemisation once per call; shaping O(m × L) per line (m candidates, L characters), since every
candidate is shaped from the line's start. Measured in Debug with HarfBuzz and Amiri at 200 pt: the ticket's Arabic
paragraph (77 characters, 2 lines) breaks in 0.9 ms, ten copies (779 characters, 20 lines) in 9.9 ms, a hundred
(7,799 characters, 200 lines) in 88 ms - linear in the number of lines, about 0.45 ms per line; the UAX #14
resolution alone is 0.05 / 0.44 / 3.0 ms. The known cost is elsewhere: `LayoutLine` still resolves BiDi and itemises
the whole text per line, so laying out those 200 lines that way takes 1.5 s in Debug (0.44 s in Release) -
quadratic in the text length. LAY-2's `TextBoxLayout` hoists that work (§12): the same 200 lines now take 0.1 s. The
test bound for breaking the 779-character paragraph is 2 s.

**Diagnostics** (`LineBreakingIntegrationTests`, HarfBuzz + Amiri): the ticket's Arabic paragraph at 1000 / 200 / 120 /
80 / 40 pt gives at least ⌈width of the whole paragraph ÷ width⌉ lines, every wrap after a space (words intact), no
overflow, every character drawn exactly once, every line right-aligned at the given width with absolute clusters, lines
stacked at `Bottom + LineGap`; the mixed invoice line at 200 / 120 / 70 pt gives two or more lines, none ending inside
`INV-2026-00125` or `1,250.75`, every LTR run's glyphs in increasing cluster and X order, every character drawn once.

## 8. Determinism boundary

Our BiDi implementation is pinned to **Unicode 18.0.0** (tables generated from the Unicode Character
Database and compiled in). **HarfBuzz contains its own Unicode-property implementation**, compiled into the
native library, and it may correspond to a *different* Unicode version. HarfBuzz uses it for
shaping-related behaviour:

| HarfBuzz uses its own data for | Effect on shaping | Verified by test |
|---|---|---|
| script properties | choosing the shaping engine when no script is supplied; segment properties | yes (`GetScript`) |
| bidi mirroring | which glyph a bracket gets in an RTL run (UAX #9 rule L4) | yes (`GetMirroring`, and shaped output) |
| canonical composition / decomposition | finding a glyph when the font has only the composed or only the decomposed form | yes (`TryCompose`, `TryDecompose`) |
| combining classes | reordering marks before positioning them | yes (`GetCombiningClass`) |
| general category | default-ignorable and mark handling | — |

Measured: HarfBuzz's data recognises scripts first encoded in Unicode 16 and 17, so it is *at least*
Unicode 17. Whether it equals our 18.0.0 was not determined and **must not be assumed**. The two data sets
are independent: BiDi classes and bracket pairs come from ours; everything in the table above from
HarfBuzz's. For long-established scripts (Arabic, Latin) they cannot disagree in practice; for recently
encoded characters they can.

What is reproducible, and under which condition:

| Stage | Depends on | Guarantee |
|---|---|---|
| BiDi levels and run order | our code + our Unicode 18.0.0 tables | identical on every platform and runtime |
| Shaping: glyph ids, advances, offsets, clusters, mirroring | the **native HarfBuzz version** (its shaping logic *and* its Unicode data) + the **font bytes** | identical for the same native HarfBuzz and the same font bytes |
| Script inference (only when no script is supplied) | HarfBuzz's Unicode data | as shaping; supplying the script removes the dependency |

We do **not** claim that text layout is stable across arbitrary HarfBuzz or font upgrades. Therefore:

> A released layout result depends on exactly these, all of which a release pins or the caller states
> explicitly: **pinned BiDi Unicode data** · **pinned script-property data** (both Unicode 18.0.0) · **pinned font
> bytes** (identified by content hash) · **the explicit fallback order** of the font list · **the pinned HarfBuzz
> version**. Changing any of them is a deliberate, reviewed change that regenerates the golden shaping results -
> never a transitive update. No machine-specific font, no system fallback, no OS culture and no runtime Unicode
> table can silently take part.

Since ITEM-1 the script of every shaped run comes from our pinned data, so HarfBuzz's own Unicode data no longer
decides which shaping engine runs; it still governs mirroring, composition/decomposition and mark reordering
*inside* shaping, as listed above.

**Two versions, not one.** The NuGet package version is not the engine version, and neither is inferred
from the other:

| | Value | Where it is asked | Checked against |
|---|---|---|---|
| managed binding (`HarfBuzzSharp` package) | **14.2.1.201** | `HarfBuzzTextShaper.BindingVersion` (the loaded assembly) | `ExpectedBindingVersion`, and the exact pin `[14.2.1.201]` in the project file |
| native HarfBuzz engine | **14.2.1** | `HarfBuzzTextShaper.NativeVersion` (`hb_version_string` of the loaded library) | `ExpectedNativeVersion` |

A package revision can ship a different engine; and on Linux the engine comes from a package the
*application* chooses (see "Deployment"). Both values are written into every golden file's header.

Other findings:

- A HarfBuzz upgrade **can** change results (shaping fixes, new Unicode data, changed cluster or
  unsafe-to-break behaviour). So can a font upgrade — that is what a font upgrade is for.
- The binding allows replacing HarfBuzz's Unicode functions with callbacks. We deliberately did **not** do
  that in TXT-2: nothing observed requires it, and it would make us responsible for HarfBuzz-internal
  behaviour. Revisit only if a concrete disagreement between the two data sets causes a defect.
- A quirk to know: the binding's buffer `Language` *getter* returns an empty value even after a set. The
  setter works (it changes glyphs). The shaper never reads the property back.

Fonts supplied by customers are outside our pin by nature: the same report with a different font file is a
different document. `FontFace.Id` (a content hash) makes that visible instead of silent.

## 9. Unicode data

Unicode **18.0.0**, one version for everything we own, generated from the Unicode Character Database and
committed; nothing is read from the .NET runtime or the operating system.

| Used by | Properties | Source files | Generator → generated table |
|---|---|---|---|
| BiDi | Bidi_Class, Bidi_Paired_Bracket(+Type) | `DerivedBidiClass.txt`, `BidiBrackets.txt` | `GenerateBidiData.cs` → `Bidi/UnicodeBidiData.g.cs` |
| Itemisation | Script; itemisation class from General_Category; paired brackets (shared with BiDi) | `Scripts.txt`, `PropertyValueAliases.txt`, `DerivedGeneralCategory.txt` | `GenerateScriptData.cs` → `Itemization/UnicodeScriptData.g.cs` |
| Line breaking | Line_Break; East_Asian_Width F/W/H; Extended_Pictographic; General_Category Cn, Mn/Mc, Pi, Pf | `DerivedLineBreak.txt`, `DerivedEastAsianWidth.txt`, `emoji-data.txt`, `DerivedGeneralCategory.txt`, `PropertyValueAliases.txt` | `GenerateLineBreakData.cs` → `LineBreaking/UnicodeLineBreakData.g.cs` |

Every table is verified against its source file for all 1,114,112 code points. Details, licence and update
procedure: [unicode/README.md](../unicode/README.md).

## 10. Tests

| Suite | What it establishes |
|---|---|
| `UnicodeConformanceTests` | Every case of `BidiTest.txt` (770,241) and `BidiCharacterTest.txt` (91,707) through the public API; levels **and** visual order; prints executed / failed / skipped; fails if the parser reads implausibly few cases. |
| `UnicodeBidiDataTests` | The generated table equals the Unicode files for all 1,114,112 code points and all brackets. |
| `BidiResolverTests` | Readable behaviour the engine relies on, including what the Unicode files exclude by design: rule P1 (several paragraphs), line ranges, end-of-line whitespace, UTF-16 positions, argument validation. |
| `UnicodeScriptDataTests`, `FontCoverageTests` | The script and itemisation-class tables equal the Unicode files for every code point; the managed `cmap` reader (formats 4 and 12, junk data, missing faces, no allocation per query). |
| `TextItemizerTests` | The itemisation scenarios: Arabic, Latin, the mixed invoice line, punctuation and digits, marks, script switch, brackets, paragraph boundaries, font fallback (per word), emoji and supplementary characters, language, invariants, 3,000 random hostile strings (tiling, surrogates, marks), allocation sanity. Fonts are synthetic, built in code, so each test states exactly what its fonts cover. |
| `ItemizationShapingTests` (HarfBuzz project) | Items go to the real shaper exactly as produced: script/language/font are used as given, no glyph 0, absolute clusters; fallback into the real font; and the `cmap` reader agrees with HarfBuzz for all code points of the real font. |
| `ShapingTests` | Structural guarantees of shaping with the pinned font: Arabic joining (the same letter takes different glyphs), mark attachment, Latin, ligature and supplementary clusters, UTF-16 ranges with context, bidi mirroring, language, measurement, font metrics vs glyph bounds, validation. |
| `BidiShapingIntegrationTests` | The real flow `Resolve → GetVisualRuns → shape each run` on the mixed invoice line; and, once, the mistake it prevents (the whole line as one RTL run). |
| `GoldenShapingTests` | Seven exact results (glyph ids, advances, offsets, clusters, flags) as reviewable text files: tripwires for HarfBuzz, font and wrapper changes. Regenerate with `UPDATE_GOLDENS=1` and review the diff. |
| `AbsoluteClusterTests` (+ `ShapedRunContractTests` in `Reporting.Text.Tests`) | The cluster contract: ranges that do not start at zero, ligature and base+marks at an offset, supplementary characters before and inside the range, refusal to split surrogate pairs; and the neutral model rejecting run-relative, scalar-based, out-of-range and non-monotonic clusters with no shaping library involved. |
| `ResourceOwnershipTests`, `DeterminismBoundaryTests` | Disposal, results outliving the shaper, forced GCs, 16 threads on one shaper, 100,000-call leak/speed sanity; the binding version and the native engine version checked independently, the library bringing no native-asset package while the executable supplies the Linux one, HarfBuzz's own Unicode data (script, mirroring, composition, combining classes), no HarfBuzz type in any public API, project reference rules. |
| `BidiRobustnessTests` | 20,000 random hostile strings (unbalanced controls, lone surrogates, separators anywhere): never throws; runs tile each line exactly; pairs never split; deterministic; a 60,000-character paragraph resolves quickly. |
| `UnicodeLineBreakDataTests` | The generated Line_Break table equals `DerivedLineBreak.txt` for every code point, and each flag equals its source file (`DerivedEastAsianWidth.txt`, `emoji-data.txt`, `DerivedGeneralCategory.txt`); the enum and the data know exactly the same 49 classes; spot checks including the Unicode 18 changes. |
| `LineBreakConformanceTests` | Every case of `LineBreakTest.txt` (19,346) through the public API; prints executed / failed / skipped; fails on implausibly few cases. |
| `LineBreakResolverTests` | The API contract: boundaries as next-line indices, sot/eot, every hard break with its length, CR LF never split, ranges inside a larger string, surrogate pairs, marks and ZWJ sequences, Thai without a dictionary, the everyday rules, the Unicode 18 hyphen cases, determinism. |
| `LineBreakerTests` (layout project) | Width selection with the fake shaper: the required width matrix (wide, narrow, exact fit, one hair less, unbreakable overflow, mandatory before exhaustion, empty, trailing hard break, paragraphs incl. U+001C), the hanging-trailing-whitespace, leading-whitespace and width-zero policies, logical order for RTL, offset ranges, every line laid out with the same fit decision, TAB refused. |
| `LineBreakingIntegrationTests` (layout project) | The Arabic paragraph and the mixed invoice line through HarfBuzz at several widths (§7, "Diagnostics"), and a timing sanity check. |
| `Reporting.Layout.Tests`: `LineLayoutTests`, `SourceRangeTests`, `UnitConversionTests` | Static line layout (§6) with a **fake shaper** - one glyph per code point, fixed advances and metrics - so every expected coordinate is exact and no native code runs: alignment × direction, overflow, the line box from metrics (primary and fallback fonts), page order in both paragraph directions, items inside an RTL run, the caller-selected range and absolute indices, every paragraph separator and U+2028 as a trailing hard break, ranges across paragraphs or with a break inside refused, TAB refused, other controls passed through, the unit formula at eight sizes and with a 2048-unit em, final positions from recorded HarfBuzz marks, repeatability. |
| `TextBoxLayoutTests` (layout project) | Multi-line layout (§12) with the fake shaper, exact coordinates: stacking by metrics and line gap, mixed-font line boxes with one baseline, mandatory breaks, empty lines, CR LF and every separator combination, hanging trailing whitespace in both directions and all alignments, leading whitespace, per-line alignment, long-token overflow, soft hyphen, surrogate pairs, offset ranges, empty text; the block's lines are exactly LB-1's ranges laid out exactly as LAY-1 lays them out, and placing them shapes nothing more than choosing them. |
| `TextBoxIntegrationTests` (layout project) | The same with HarfBuzz, Amiri and synthetic fallback fonts: Latin, Arabic (joining checked word by word against the unbroken line) and mixed-BiDi wrapping, mixed fonts within a line and across a boundary, marks next to breaks, CR LF and empty lines without any .notdef, whitespace, long tokens, an Arabic word broken at a ZWSP shaped in context, soft hyphen, surrogate pairs, an offset range, and linear shaping work (counted, not timed). |
| `TextBoxGoldenTests` (layout project) | Two exact multi-line layouts (the Arabic paragraph at 150 pt, the mixed invoice line at 100 pt) under `Goldens/`: tripwires for HarfBuzz, font and layout changes; regenerate with `UPDATE_GOLDENS=1` and review the diff. |
| `TextPaginatorTests` (layout project) | Pagination (§13) with the fake shaper, exact numbers: one page (lines reused in place), exact fit and one ulp less, the first line of a continuation page at the area top without the previous gap, many pages, first vs continuation areas, empty text, blank lines, oversized lines and zero-height areas (progress), absolute source ranges, every moved line identical but for its top (runs, glyphs, clusters, fonts, baselines), horizontal overflow preserved, another frame rejected, immutability and independence, 3,000 lines. |
| `TextPaginatorIntegrationTests` (layout project) | Real pipeline → pagination: an Arabic block and a mixed BiDi / mixed-font block over first and continuation areas; a counting shaper proves pagination shapes nothing; exact fit at Amiri's metrics. |
| `TextPipelineIntegrationTests` (layout project) | The real pipeline end to end - BidiResolver, TextItemizer, HarfBuzz with the pinned Amiri and synthetic fallback fonts - on the ticket's three strings, Arabic marks, mixed fonts on one baseline, mixed items inside one RTL run (verified with the production APIs), an offset range, separators with a real font, and the runs going into a RenderedDocument that carries font identities only. |

The conformance harness was checked by mutation when it was written: disabling N0, changing the bracket
stack depth or `max_depth`, removing the isolate guard in X7, or dropping the NSM-after-bracket rule each
made it fail. The layout tests were checked the same way: not reversing an RTL run's items, a wrong alignment factor,
drawing the separator, drawing a trailing U+2028, allowing a U+2028 inside the range, ignoring used or primary fonts
in the line box, allowing a range across paragraphs, not flipping Y, dropping GPOS offsets, or a negative overflow
each made a test fail.

The two allocation tests (`FontCoverageTests`, `TextItemizerTests`) take the **best of three** measured passes. Under the
whole solution's parallel test run, the runtime occasionally allocates a few KB on the test thread while tiered
compilation promotes hot methods: measured, 3-6 KB in about one full run in four, never with the text tests alone
(0 of 8 runs) and never with `DOTNET_TieredCompilation=0` (0 of 8). A real allocation per query or per character shows up
in every pass (checked: 3.2 MB and 381 KB).

**Source hygiene.** BiDi test code is where invisible and display-reordered characters hide. In these
sources every control character and every Arabic word is built from numeric code points with a comment;
the generated table is numeric; the only right-to-left literal is the one sentence quoted from the ticket.

## 11. What this layer still needs (later tickets)

- **Script_Extensions** for shared punctuation at the start of a paragraph or after unrelated script (§4).
- **Report layout** (LAY-2, next): `ReportDefinition` → `LineBreaker` → lines stacked at `Bottom + LineGap` →
  `RenderedDocument` - millimetres to points once, logical `start`/`end` to physical alignment, one page per
  template, components in paint order.
- **Line-breaking performance**: reuse shaping across a line's candidates (shape the paragraph once and slice where
  `UnsafeToBreak` allows, reshaping only around unsafe boundaries). Today a line shapes each of its candidates from its
  start - O(candidates × line length), linear in the text (§12). Only after measuring a need.
- **Line spacing beyond "normal"** (ADR-014 §3): a multiplier, "exactly", "at least" - when the schema needs one; the
  place is the advance between lines in `TextBoxLayout`.
- **Overflow and tailoring** (ADR-013): an explicit overflow policy for unbreakable content, dictionary segmentation
  for Thai/Lao/Khmer, locale-specific rules, hyphenation - all deliberately absent; the rule chain takes tailoring in
  front of it.
- **Conditional-hyphen presentation** (ADR-013 §7): what a line broken at a soft hyphen draws (a language/script
  dependent hyphen, a spelling change, or nothing), measured with the line. Until then layer B does not take SHY
  breaks at all (words whose only breaks are soft hyphens overflow whole).
- **A font registry**: mapping the report's `fontFamily` / bold / italic to `FontFace` objects from registered
  font files, producing the ordered font list that itemisation consumes (ADR-012) - and, probably, a pinned
  product-supplied default fallback set. Today a `FontFace` is simply constructed from bytes, and LAY-1 takes the
  list as given.
- **Tab stops and a control-character policy** (§6): TAB is refused, other controls are shaped as they are.
- **Language and vertical alignment** from the report: the schema has neither yet (SCH work).

## 12. Multi-line text layout (LAY-2)

**LAY-2 performs multi-line text layout, not pagination.** A logical range of text, a `LineStyle` and an area become
a `LaidOutTextBlock`: lines chosen by LB-1, each placed by LAY-1's machinery, stacked top to bottom, every glyph at its
final position in points. Nothing here creates a page, splits a block, or moves text elsewhere (PAG-1).

```csharp
LaidOutTextBlock block = new TextBoxLayout(shaper).LayoutTextBox(text, start, length, style, new LineArea(left, top, availableWidth));
block.Lines            // ImmutableArray<LaidOutLine>, top to bottom; never empty
block.Width / .Height  // widest measured line; first top to last bottom
block.Overflows / .Overflow
foreach (var line in block.Lines) page.AddRange(line.GlyphRuns);   // DrawGlyphRuns, final positions
```

`LaidOutLine` is LAY-1's model, unchanged except that `Width` is the *measured* width and `HangingWidth` is new; a
line inside a block is identical to the same range laid out alone with `LineLayout.LayoutLine` (tested).

### The loop, and who owns what

```text
TextBoxLayout.LayoutTextBox
  once:      TextAnalysis (BiDi of the whole string, itemisation analysis)  +  LineBreakResolver opportunities of the range
  per line:  LineBreaker.SelectLine   → the chosen range + the chosen candidate's ShapedLine      (LB-1: legality + fit)
             LineLayout.Place         → LaidOutLine: line box, alignment, DrawGlyphRuns            (LAY-1: positioning)
             next top = line.Bottom + line.LineGap                                                  (LAY-2: stacking)
```

LB-1 is used, not duplicated: every legality decision comes from `LineBreakResolver`, every fit decision from
`LineBreaker`'s rule; there is no character test for spaces in LAY-2. LAY-1 is used, not merged: the public
`LayoutLine` and the block call the same `ShapeLine` and `Place`.

**Paragraph model.** The block's range may hold several UAX #9 paragraphs (separators: LF, CR, CR LF as one unit,
NEL, U+2029, U+001C..U+001E), each with its own base direction when the style says `Auto`; inside a paragraph, UAX #14
hard breaks (VT, FF, U+2028) end lines too. A separator ends its line, stays in that line's source range
(`SeparatorLength`) and is never shaped - no `.notdef` box. `"A\r\nB"` is two paragraphs and two lines, never three.
An empty paragraph (`"Line 1\n\nLine 3"`) is a deliberate empty line with the primary font's box, a baseline and a
source position; a final separator adds no empty line; empty text is one empty line.

### Shaping context at line boundaries (ADR-014)

**A line boundary is not a shaping-context boundary; a level-run boundary is.**

Candidate and chosen lines are shaped as ranges of the original string, never as copies, and each request carries
explicit context bounds (`ShapingRequest.ContextStart` / `ContextEnd`): the item's BiDi **level run** in the paragraph
(`BidiResult.GetLevelRun`, UAX #9 BD7), so `contextStart >= levelRun.Start` and `contextEnd <= levelRun.End`. UAX #9 §3.5
applies shaping after rule I2 and "limited to characters within the same level run" - on the paragraph, before lines
exist. Hence:

- **across a line boundary, context flows**: where a line breaks inside a joined word (after a ZERO WIDTH SPACE, which
  is transparent to joining), the letters on both sides keep their joined forms. Measured with Amiri: shaped as
  isolated substrings, `beh beh <ZWSP>` takes final forms and more than twice the width. After a space - the usual
  break - context makes no difference;
- **across a level-run boundary, it never does**: `beh <RLE> beh <PDF>` puts two Arabic letters, adjacent in backing
  store, in different level runs (levels 1 and 3). The embedding controls are transparent to joining, so an unbounded
  context would join them; bounded to their level runs, each takes its isolated form (tested, and the test fails if the
  context is unbounded - mutation-checked, as is the reverse: clamping to the line breaks the ZWSP case).

The HarfBuzz shaper passes the context span of the same string (a span, not a copy) and adds the span's start to the
clusters, so every index stays absolute. An item that spans several paragraph level runs - only possible inside a
line's trailing whitespace, which rule L1 moved to the paragraph level - gets the context from the first run's start
to the last run's end. Limit: context reaches joining, not OpenType lookups that would span a break - across a ZWSP
break the letters stay joined, but Amiri's pair variants of the unbroken word are not chosen. The chosen candidate's
shaped runs are placed as they are, so the fit decision and the glyphs emitted are one and the same.

**BiDi formatting controls** (LRE, RLE, PDF, LRO, RLO, LRI, RLI, FSI, PDI) stay in the source, its indices and the
context; HarfBuzz renders these default-ignorable characters with a blank glyph - never `.notdef`, never ink (tested in
both paragraph directions, wrapped and unwrapped).

### Line metrics, spacing, stacking, alignment

- **Metrics** per line, from LAY-1: the largest ascent, descent and line gap among the fonts on the line, the primary
  font always included; never glyph ink. A fallback font that is taller makes its whole line taller; all runs of a
  line share one baseline (`Top + Ascent`).
- **Spacing**: "normal" only - a line advances by ascent + descent + line gap (ADR-014 §3).
- **Stacking**: the first line box at the area's top; each next at the previous `Bottom + LineGap`; no gap after the
  last line; `Height` = last `Bottom` − first `Top`. Deterministic: the same input gives the same doubles.
- **Alignment** per line, physical, of the measured width: each line gets its own offset; direction does not imply
  alignment.

### Whitespace (ADR-014 §1)

Trailing whitespace - the characters UAX #9 rule L1 returns to the paragraph level at the end of a line (spaces and
other WS, isolate controls, BN) - **hangs**, by Reporting's layout policy (ADR-014), informed by Unicode line-layout
guidance rather than mandated by it. Precisely: the characters keep their source range and their UAX #9 L1 line
levels; their glyphs and advances stay in the glyph runs, with their clusters (a SPACE has an advance and usually no
ink: absence of ink is not deletion); only their width is excluded from line fitting and alignment. It lies beyond the measured content on the paragraph's end side: right of `Right` for a
left-to-right paragraph, left of `Left` for a right-to-left one (`HangingWidth`). Leading whitespace is content:
measured and drawn. A line of whitespace only measures 0. No string is trimmed anywhere.

### Overflow, soft hyphen, indices

- **Unbreakable content** (`INV-AAAA…`): LB-1's rule - the smallest supported legal segment becomes the line and is
  reported (`Overflows`, `Overflow`, and on the block); the loop always advances, nothing is cut, scaled or hyphenated.
- **Soft hyphen**: LB-1's V1 policy (ADR-013 §7) - its break is never taken; an unbroken SHY is an invisible
  zero-advance glyph (HarfBuzz); a word whose only breaks are soft hyphens overflows whole. Visible discretionary
  hyphens are a future capability.
- **Indices**: every line and run keeps absolute UTF-16 indices into the original string - for a range inside a larger
  text too; surrogate pairs are never split (LB-1 works on code points).

### Cost (measured, Debug, HarfBuzz + Amiri, 200 pt)

| Text | Lines | `TextBoxLayout` | break, then `LayoutLine` per line (the pre-LAY-2 way) |
|---|---|---|---|
| 77 characters | 2 | 0.8 ms | 4.6 ms |
| 779 characters | 20 | 8.4 ms | 22 ms |
| 7,799 characters | 200 | 96 ms | 1,505 ms |

Linear: about 0.5 ms per line (Release: 101 ms for the 200 lines; HarfBuzz dominates). What remains per line is
shaping each candidate from the line's start, O(candidates × line length); `TextBoxIntegrationTests` checks that the
shaped code units per laid-out code unit do not grow with the text. No substring is allocated per candidate. The
next optimisation, when measured to matter: shape a paragraph once and reuse slices where `UnsafeToBreak` allows.

## 13. Pagination of laid-out text (PAG-1)

**PAG-1 paginates already-laid-out lines. It never reflows or reshapes text.** It chooses which lines of a
`LaidOutTextBlock` go on which page, never where lines break; `TextPaginator` holds no shaper, line breaker or BiDi
resolver ([ADR-015](adr/ADR-015-pagination-of-laid-out-text.md)).

```text
TextBoxLayout
  ↓
LaidOutTextBlock
  ↓
TextPaginator
  ↓
PaginatedTextBlock
  ↓
future report/page layout
  ↓
RenderedPage
  ↓
RenderedDocument
```

```csharp
PaginatedTextBlock pages = TextPaginator.Paginate(block,
    new PageContentArea(left, firstTop, width, firstHeight),               // the first page's content area
    new PageContentArea(left, continuationTop, width, continuationHeight)); // every further page's
pages.Pages      // TextPageSlice: PageIndex, Area, FirstLineIndex, Lines (moved LaidOutLines), UsedHeight, RemainingHeight, Overflows / Overflow
pages.PageCount  // known once pagination is done; "Page X of Y" is report layout's
```

- **Fit** on line boxes, in the block's own coordinates: lines i..j fit a height H when `lines[j].Bottom −
  lines[i].Top ≤ H` - their boxes plus the gaps between them, not the gap after the last. No tolerance: that difference
  is the required height, so an area of exactly that height fits and one ulp less does not (tested with the fake
  shaper's integers and with Amiri's 21.096 pt lines).
- **First line on a page** at the area's top: the gap to the previous page's last line is not carried over (the gap is
  *between* lines, per LAY-2's `LineGap`). Lines below keep their spacing: `top = area.Top + (line.Top − first.Top)`.
  If the area's top is where the block already is, the lines are reused as they are.
- **Greedy**: as many whole lines as fit. No widow/orphan control, no keep-together (V1); `PageEnd` is the one place
  such a policy would adjust the choice.
- **Progress**: a page always takes a line; one taller than an empty page is placed and reported (`Overflows`).
- **Width**: a laid-out block has a fixed layout width. An area of the same width is compatible wherever its left edge
  is - the lines are translated horizontally; an area of another width is rejected, because it would need reflow.
- **What a moved line keeps**: source range (absolute UTF-16), metrics, widths, hanging width, horizontal overflow; each
  run keeps font, size, colour, direction, source, advance and every glyph (id, relative position, cluster). The line
  is translated (`LaidOutLine.MovedTo`, new objects): deltaX = area.Left − the block's left, deltaY = new top − old
  top; its area and content left move by deltaX, every run's origin by (deltaX, deltaY).
- **Empty text** is one slice holding its one empty line (LAY-2 never produces a block without lines); an explicit
  blank line takes its height like any other.
- **Cost**: O(lines) decisions plus one copy of each moved run's glyphs; 3,000 lines paginate in milliseconds. Pure
  and static: one block can be paginated concurrently with different areas.

Diagnostic (HarfBuzz + Amiri, first area top 80 / 70 pt, continuation top 40 / 95 pt): three copies of the Arabic
paragraph at 150 pt - 8 lines, 3 pages (lines 0-2, 3-6, 7), every run right-to-left, the shaper called 55 times by
layout and not once by pagination; the mixed invoice line twice at 100 pt with Latin in a synthetic font and Arabic in
Amiri - 10 lines of 12 pt and 21.096 pt boxes, 2 pages, runs L L R L L L on each.
