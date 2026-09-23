# Unicode data

Everything the engine knows about Unicode character properties comes from the files in this folder —
never from the .NET runtime, the operating system or ICU. That is what makes **BiDi level resolution**,
**script itemisation** and **line breaking** deterministic: the same input gives the same levels, the same shaping
items and the same break opportunities on Windows, Linux and macOS, today and after a runtime upgrade.

This guarantee covers our own algorithms only. Shaping — including bidi mirroring of brackets (rule L4),
composition and mark reordering — is done by HarfBuzz with HarfBuzz's own Unicode data and the selected font,
so glyph-level results are reproducible only for a pinned HarfBuzz version and pinned font bytes. (Which
*script* a run is shaped with is decided here, by the pinned Script data, since ITEM-1.) See "Determinism
boundary" in `docs/text-layout.md`.

| | |
|---|---|
| Pinned version | **Unicode 18.0.0** (the latest final release on 2026-09-20) |
| Source | `https://www.unicode.org/Public/18.0.0/ucd/` — the Unicode Character Database, authoritative |
| Licence | Unicode License v3, [LICENSE-UNICODE.txt](LICENSE-UNICODE.txt). It permits use and redistribution of the data files and of software derived from them, provided the notice accompanies them. Keep that file next to the data. |
| Committed? | **Yes — both the source files and the generated C#.** Builds and tests are hermetic: no network access, ever. |

## Files

| File (in `18.0.0/`) | Origin under `/ucd/` | Used for | SHA-256 |
|---|---|---|---|
| `DerivedBidiClass.txt` | `extracted/DerivedBidiClass.txt` | `Bidi_Class` of every code point, **including the `@missing` defaults** that give unassigned code points in right-to-left blocks the class R/AL | `d9e23222522551348ea1ccfbb4f62efbf98982afb95840f8959c08ed992c5607` |
| `BidiBrackets.txt` | `BidiBrackets.txt` | `Bidi_Paired_Bracket` and `Bidi_Paired_Bracket_Type` (rule N0) | `4b3b62e4a14b84ee752808c810c602534921c09a4a1bf78cfbee566d66c125b3` |
| `BidiTest.txt` | `BidiTest.txt` | conformance test, 490,846 data lines → 770,241 cases | `9af2f882a4ab50912e388f069a673b94eacd82fa6d07d20a3ff7f3c759e905aa` |
| `Scripts.txt` | `Scripts.txt` | `Script` of every code point (itemisation); default `Unknown` from its `@missing` line | `0071fd81b6aeae25f6e8bce8efec3066a6476a91b49bdb2f52dc76e817862a6a` |
| `PropertyValueAliases.txt` | `PropertyValueAliases.txt` | the ISO 15924 code of each script (`sc ; Arab ; Arabic`) - the form HarfBuzz and OpenType expect | `06c4c8eaf7b0bf34abe73b113da1215bd784ac254d4c223600b90267caa4bbbd` |
| `DerivedGeneralCategory.txt` | `extracted/DerivedGeneralCategory.txt` | itemisation class: Mark (Mn, Mc, Me), Transparent (Cf, Cc, Zl, Zp), Other | `d6b151d2d40ee9b1876d26f417980f45ffae47b6055ccf7203cb31f07a030f94` |
| `BidiCharacterTest.txt` | `BidiCharacterTest.txt` | conformance test, 91,707 cases | `045b24d2c8ab066951bd32fe8c6b4de34647f72b5b1c7df0265f24ab53573e01` |
| `DerivedLineBreak.txt` | `extracted/DerivedLineBreak.txt` | `Line_Break` of every code point (UAX #14), **including the `@missing` defaults** (unassigned code points in the ideographic blocks are ID, in the currency block PR) | `e015a6d4bde8dd0f8b72bf15ac9a4f588146ce6bc0bf8980e9dae8302cdbdc28` |
| `DerivedEastAsianWidth.txt` | `extracted/DerivedEastAsianWidth.txt` | the `$EastAsian` set of UAX #14 (`East_Asian_Width` F, W or H; rules LB19a, LB30), with its `@missing` defaults | `f4c7bc4537a71e12452f6347ecbbc71c31cba21b5190c92be1ae296b0ef32b09` |
| `emoji-data.txt` | `emoji/emoji-data.txt` | `Extended_Pictographic` (rule LB30b); the file's other properties are not read | `80d00f8e616a0ef27fd6b8de3b758c06383b5d917e2977709578e68baf733bf1` |
| `LineBreakTest.txt` | `auxiliary/LineBreakTest.txt` | conformance test, 19,346 cases (default rules) | `fd9ff9eca411080085b41471bba79ae19d9db2e16924f9770b8509f1affd3f95` |

`DerivedGeneralCategory.txt` (above) also serves line breaking: Mn/Mc for rule LB1, Pi/Pf for LB15a/b and LB19, Cn
for LB30b.

Why `DerivedBidiClass.txt` rather than `UnicodeData.txt`: the derived file lists the property for the
whole code space with its defaults spelled out. Deriving the defaults ourselves from block ranges is
exactly the kind of hand-maintained table this setup exists to avoid.

Not used: `BidiMirroring.txt` - mirroring glyphs (rule L4) is performed by the shaper, which knows the font.
Not used yet: `ScriptExtensions.txt` - see "Script resolution" in `docs/text-layout.md` for what it would refine.
`DerivedCoreProperties.txt` (Default_Ignorable_Code_Point) was deliberately avoided: the itemiser's
"needs no glyph" class is an approximation built from General_Category, which costs no extra 1 MB file.

## Why the .NET runtime is not used

Checked for this ticket: .NET exposes `UnicodeCategory`, numeric values and normalisation, but **no public
API for `Bidi_Class`, paired brackets or mirroring** (as far as we could determine, `CharUnicodeInfo`
keeps its bidi category internal). Even if it did, the runtime's Unicode version changes with the
runtime, and globalization features such as normalisation are delegated to platform libraries (ICU or
the operating system) — both would break determinism. The product code
therefore uses only `char`/`string` surrogate helpers from the BCL, which are pure arithmetic.

## What is generated, and how

```bash
dotnet run unicode/GenerateBidiData.cs -- 18.0.0
```

```bash
dotnet run unicode/GenerateScriptData.cs -- 18.0.0
```

```bash
dotnet run unicode/GenerateLineBreakData.cs -- 18.0.0
```

All three are single-file .NET apps (no project, not in the solution; development-time tools, not part of the
product). [`GenerateScriptData.cs`](GenerateScriptData.cs) writes
`src/Reporting.Text/Itemization/UnicodeScriptData.g.cs`: the 179 ISO 15924 script codes, `Script` as 1,732
contiguous ranges and the itemisation class as 704 ranges, in the same numeric, commented format as below.
[`GenerateLineBreakData.cs`](GenerateLineBreakData.cs) writes `src/Reporting.Text/LineBreaking/UnicodeLineBreakData.g.cs`:
`Line_Break` as 3,644 ranges (the raw property; rule LB1 is applied at run time) and, as 2,250 ranges, a flags byte
with the six other facts the rules need (East_Asian_Width F/W/H, Extended_Pictographic, Cn, Mn/Mc, Pi, Pf). It
refuses a `Line_Break` value it does not know - a new class needs a rule, not a table entry - and checks that
`PropertyValueAliases.txt` and the `LineBreakClass` enum list exactly the same 49 classes.
[`GenerateBidiData.cs`](GenerateBidiData.cs) reads the two BiDi property files and writes
`src/Reporting.Text/Bidi/UnicodeBidiData.g.cs`:

- `Bidi_Class` as 1,272 contiguous ranges covering U+0000..U+10FFFF, one per line, each line carrying a
  readable comment (`0x00060006, // 0600..0605 AN`). Looked up by binary search. Numeric on purpose: the
  file contains no literal characters, so nothing in it is invisible or reordered by an editor.
- the 130 paired brackets as three parallel tables.

Tables are emitted as `static readonly` arrays, not as `ReadOnlySpan<T> X => [...]` properties: measured, the
latter allocate on every access in Debug builds (the JIT folds `RuntimeHelpers.CreateSpan` only when optimising).

The generators refuse files whose first line does not name the requested version, and refuses unknown
`Bidi_Class` values (a new class would need a decision in the algorithm, not just a table entry).

## What protects the generated file

`tests/Reporting.Text.Tests/Bidi/UnicodeBidiDataTests.cs`, `.../Itemization/UnicodeScriptDataTests.cs` and
`.../LineBreaking/UnicodeLineBreakDataTests.cs` parse the Unicode files again, independently of the generators, and
compare **every one of the 1,114,112 code points by name** (Bidi_Class, Script, itemisation class, Line_Break) and
each line-break flag against its own source file, plus every bracket. A test also requires the BiDi, script and
line-break data to be the same Unicode version.
A stale, hand-edited or mis-numbered table fails the test run. A further test asks the runtime's
normaliser (in tests only) whether the two hard-coded canonical bracket equivalences (U+2329 → U+3008,
U+232A → U+3009) are still the complete list.

## Updating to a new Unicode version

1. Read the "Modifications" sections of the new UAX #9 **and UAX #14** revisions. Data updates are mechanical;
   **rule changes are not** and need code changes plus this checklist (Unicode 18's UAX #14 revision 57, for
   example, changed rule LB12a and moved the soft hyphen to class HH).
2. `mkdir unicode/<version>` and download the eleven files from `https://www.unicode.org/Public/<version>/ucd/`
   (`extracted/DerivedBidiClass.txt`, `BidiBrackets.txt`, `BidiTest.txt`, `BidiCharacterTest.txt`, `Scripts.txt`,
   `PropertyValueAliases.txt`, `extracted/DerivedGeneralCategory.txt`, `extracted/DerivedLineBreak.txt`,
   `extracted/DerivedEastAsianWidth.txt`, `emoji/emoji-data.txt`, `auxiliary/LineBreakTest.txt`).
   Refresh `LICENSE-UNICODE.txt` from `https://www.unicode.org/license.txt`. Record the SHA-256 of each file above.
3. Run **all three** generators for `<version>` and review the diffs of the three `.g.cs` files (new ranges, not a
   rewrite). New scripts get new ids; ids are assigned in ISO-code order, so existing ones may shift - harmless,
   they are never persisted. A new `Line_Break` class stops the generator: add it to `LineBreakClass` and to the
   rules first.
4. Update the expected version in `UnicodeBidiDataTests`, `UnicodeScriptDataTests` and `UnicodeLineBreakDataTests`,
   the table above, and `docs/text-layout.md`.
5. `dotnet test`. All three conformance files must pass completely, with 0 skipped.
6. Delete the old version folder in the same change. One version is pinned at a time.
7. Tell whoever owns the shaping project: HarfBuzz carries its own Unicode data, and the two should not
   drift far apart. Glyph-level golden tests may change.
