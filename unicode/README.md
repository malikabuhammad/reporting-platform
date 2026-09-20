# Unicode data

Everything the engine knows about Unicode character properties comes from the files in this folder —
never from the .NET runtime, the operating system or ICU. That is what makes **BiDi level resolution**
deterministic: the same input gives the same levels on Windows, Linux and macOS, today and after a
runtime upgrade.

This guarantee covers our own algorithms only. Shaping — including bidi mirroring of brackets (rule L4)
and script detection — is done by HarfBuzz with HarfBuzz's own Unicode data and the selected font, so
glyph-level results are reproducible only for a pinned HarfBuzz version and a pinned font file. See
"Determinism boundary" in `docs/text-layout.md`.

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
| `BidiCharacterTest.txt` | `BidiCharacterTest.txt` | conformance test, 91,707 cases | `045b24d2c8ab066951bd32fe8c6b4de34647f72b5b1c7df0265f24ab53573e01` |

Why `DerivedBidiClass.txt` rather than `UnicodeData.txt`: the derived file lists the property for the
whole code space with its defaults spelled out. Deriving the defaults ourselves from block ranges is
exactly the kind of hand-maintained table this setup exists to avoid.

Not used: `BidiMirroring.txt`. Mirroring glyphs (rule L4) is performed by the shaper, which knows the
font; see `docs/text-layout.md`.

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

[`GenerateBidiData.cs`](GenerateBidiData.cs) is a single-file .NET app (no project, not in the solution;
it is a development-time tool, not part of the product). It reads the two property files and writes
`src/Reporting.Text/Bidi/UnicodeBidiData.g.cs`:

- `Bidi_Class` as 1,272 contiguous ranges covering U+0000..U+10FFFF, one per line, each line carrying a
  readable comment (`0x00060006, // 0600..0605 AN`). Looked up by binary search. Numeric on purpose: the
  file contains no literal characters, so nothing in it is invisible or reordered by an editor.
- the 130 paired brackets as three parallel tables.

The generator refuses files whose first line does not name the requested version, and refuses unknown
`Bidi_Class` values (a new class would need a decision in the algorithm, not just a table entry).

## What protects the generated file

`tests/Reporting.Text.Tests/Bidi/UnicodeBidiDataTests.cs` parses the Unicode files again, independently of
the generator, and compares **every one of the 1,114,112 code points by class name**, plus every bracket.
A stale, hand-edited or mis-numbered table fails the test run. A further test asks the runtime's
normaliser (in tests only) whether the two hard-coded canonical bracket equivalences (U+2329 → U+3008,
U+232A → U+3009) are still the complete list.

## Updating to a new Unicode version

1. Read the "Modifications" section of the new UAX #9 revision. Data updates are mechanical; **rule changes
   are not** and need code changes plus this checklist.
2. `mkdir unicode/<version>` and download the four files from `https://www.unicode.org/Public/<version>/ucd/`
   (`extracted/DerivedBidiClass.txt`, `BidiBrackets.txt`, `BidiTest.txt`, `BidiCharacterTest.txt`).
   Refresh `LICENSE-UNICODE.txt` from `https://www.unicode.org/license.txt`.
3. `dotnet run unicode/GenerateBidiData.cs -- <version>` and review the diff of `UnicodeBidiData.g.cs`
   (it should show new ranges, not a rewrite).
4. Update the expected version in `UnicodeBidiDataTests.Data_files_are_the_pinned_unicode_version`, the
   table above, and `docs/text-layout.md`.
5. `dotnet test`. Both conformance files must pass completely, with 0 skipped.
6. Delete the old version folder in the same change. One version is pinned at a time.
7. Tell whoever owns the shaping project: HarfBuzz carries its own Unicode data, and the two should not
   drift far apart. Glyph-level golden tests may change.
