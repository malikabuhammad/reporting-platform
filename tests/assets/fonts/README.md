# Test fonts

Fonts used by automated tests. They are loaded **from these files, as bytes** — never by family name and
never from the operating system — and identified by content hash (`FontFace.Id`).

| | |
|---|---|
| Font | **Amiri Regular**, version 1.002 (TrueType outlines, 6,710 glyphs, 1000 units/em) |
| File | `Amiri/Amiri-Regular.ttf` |
| `FontFace.Id` | `sha256:ab391c4147d054c48976e98322ad0eefe1427aa0e0502a12a4c75d80a70cfcd7#0` |
| Why this font | One file covers Arabic **and** Latin, and it is a demanding shaping test: contextual forms, mark attachment, kerning, Latin `fi`/`ffi` ligatures, language-specific digit forms (Urdu, Sindhi), and one supplementary-plane block (Arabic Mathematical Alphabetic Symbols). |
| Copyright | Copyright 2010-2022 The Amiri Project Authors (https://github.com/aliftype/amiri) |
| Licence | SIL Open Font License 1.1 — full text in `Amiri/OFL.txt`, which must stay next to the font. The OFL permits bundling and redistribution with software; the font may not be sold by itself. |
| Source | `https://raw.githubusercontent.com/google/fonts/main/ofl/amiri/Amiri-Regular.ttf`, downloaded 2026-09-19. The same file as `spikes/TextPdfSpike/assets/fonts/` (the spike keeps its own copy so that it stays self-contained and frozen). |

## This file is pinned

The golden shaping results (`tests/Reporting.Text.HarfBuzz.Tests/Goldens/`) record this font's hash. Replacing
the file — even with a newer Amiri — changes glyph ids and advances and fails those tests, on purpose. To
upgrade the font: replace it, update the id above and in `TestData.AmiriId`, regenerate the goldens
(`UPDATE_GOLDENS=1`) and review the diff.
