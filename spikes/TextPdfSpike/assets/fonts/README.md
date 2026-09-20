# Test font

| | |
|---|---|
| Font | **Amiri Regular**, version 1.002 (TrueType outlines, 6,710 glyphs, 1000 units/em) |
| Why this font | Covers Arabic **and** Latin in one file, and is a demanding test: a classical Naskh design with heavy use of OpenType GSUB/GPOS (contextual forms, ligatures, kerning, cursive positioning). If shaping is faked, Amiri shows it. |
| Copyright | Copyright 2010-2022 The Amiri Project Authors (https://github.com/aliftype/amiri) |
| Licence | SIL Open Font License 1.1 — full text in [OFL.txt](OFL.txt), which must stay next to the font |
| Source | `https://raw.githubusercontent.com/google/fonts/main/ofl/amiri/Amiri-Regular.ttf` (the official Google Fonts repository), downloaded 2026-09-19 |
| SHA-256 | `AB391C4147D054C48976E98322AD0EEFE1427AA0E0502A12A4C75D80A70CFCD7` |
| Redistribution | Permitted by the OFL (bundled with software, provided the copyright notice and licence accompany it; the font may not be sold by itself). That is why it may be committed here. |
| Embedding in PDFs | Permitted. The OFL places no restriction on documents created with the font, and the font's own `OS/2.fsType` field is `0` ("installable embedding", no restrictions) — read from the file, not assumed. |
| Reserved Font Name | The OFL's Reserved Font Name rule applies to *modified* versions. We do not modify the font. Note for later: a PDF exporter that **subsets** fonts should be reviewed against the OFL FAQ's position that subsetting for document embedding is not a "Modified Version". |

The spike loads this file explicitly from disk as bytes. No operating-system font API, font directory or
installed font (Arial, Tahoma, Segoe UI, …) is involved in any candidate.
