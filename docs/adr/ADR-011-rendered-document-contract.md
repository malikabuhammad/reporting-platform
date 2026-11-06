# ADR-011: The RenderedDocument contract — points, final glyph positions, content-derived font identity, shared logical source text

## Status

Accepted — 2026-09-20 (ticket RD-1). Refines ADR-003 and ADR-010; supersedes nothing.

## Context

ADR-003 decided that exporters consume a neutral `RenderedDocument`; ADR-010 decided that text crosses that
boundary as engine-shaped glyph runs. RD-1 had to turn those into an actual contract, and four questions had
to be answered in a way that will be very expensive to change once exporters and viewers exist:

1. In which unit and coordinate system are rendered coordinates expressed?
2. Does a glyph run carry what the shaper produced (advances and offsets) or where the glyphs finally are?
3. How does a glyph run name its font, given that glyph ids are meaningless in any other font?
4. How does a glyph run keep its relationship to Unicode text, given that glyph ids are not characters?

Constraints: `Reporting.Rendering` must be a leaf that references nothing (so that exporters cannot reach
the schema, shaping, BiDi, layout or HarfBuzz); PDF, viewer and print must produce the same placement; the
TXT-2 cluster contract must not be weakened; the model must be safe to cache and export concurrently.

## Decision

### 1. One unit: the point. Origin top-left, Y down, `double`

Every number in a `RenderedDocument` — page sizes, positions, sizes, stroke widths, font sizes — is a `double`
count of typographic **points** (1/72 inch). There is no second unit, no DPI, no pixel and no device in the
model. The origin is the page's top-left corner; X grows right, Y grows **down**.

The report schema stays in millimetres (ADR-009): that is an authoring decision about files people edit. The
rendered model is the typographic output space, where everything else already lives in points — font sizes,
glyph advances once scaled, and PDF user space. Keeping millimetres here would put a unit conversion inside
every glyph position and inside every exporter. Instead the conversion happens **once**, in layout, with exact
constants (`RenderUnits.PointsPerMillimetre` = 72 / 25.4). Consumers convert trivially: PDF = points with Y
flipped; screen pixels = points × dpi / 72; CSS px = points × 96 / 72.

Y down matches the schema, the page as people think of it, canvases and printing. PDF and font design space
are Y up; whoever crosses into them flips once at that boundary (shaping → layout already does, PDF-1 will).

### 2. Glyph positions are final; exporters do not accumulate

A `DrawGlyphRun` has an origin on the page (the start of its baseline) and, per glyph, a position relative to
that origin with advances, kerning and GPOS offsets **already applied**. A consumer draws glyph *i* at
`(OriginX + X[i], OriginY + Y[i])` and computes nothing else. Advances and offsets do not exist in the rendered
model.

Rejected: carrying advances and offsets and letting each exporter walk the pen. That is three implementations
of the same arithmetic (PDF, viewer, print) with three opportunities for rounding and sign errors — invisible
in Latin, visible as drifting marks and broken cursive joins in Arabic.

Positions are relative to the run origin rather than absolute page coordinates because that is exactly what
the consumers take (a PDF text matrix plus per-glyph positions; a canvas text blob drawn at x, y), and because
layout can then move a finished run (alignment, repeated headers) without rewriting its glyph array.

The run also carries `AdvanceWidth`, because positions alone cannot say where the *last* glyph ends, and
selection, search highlighting and decoration need that.

Glyph order is paint order and carries no meaning; producers emit visual order.

### 3. Font identity is derived from font content

`FontResourceId` = `sha256:<SHA-256 of the complete font file>#<face index>`.

The invariant it protects: **the font an exporter draws with must be exactly the face that produced the glyph
ids.** Shaping with font A and drawing with font B — another version, a subset, another face of a collection —
yields wrong glyphs and nothing else in the pipeline would notice. A family name ("Amiri", "Arial") identifies
nothing. A content hash cannot be satisfied by the wrong bytes, and makes the mismatch *detectable*:
`FontResourceId.Matches(bytes)` recomputes the hash, and an exporter must call it on whatever it resolved
before drawing.

The textual form equals `Reporting.Text.FontFace.Id`. The two are defined independently, because Rendering
references nothing; layout converts with `FontResourceId.Parse(fontFace.Id)`, and a test keeps the two
definitions in agreement. `RenderedDocument.FontResources` lists each font a document needs, once, in a stable
order.

### 4. The logical source text is authoritative, referenced and shared

A `DrawGlyphRun` holds `SourceText` — a **reference** to the original logical string of the paragraph — plus
`SourceStart` / `SourceLength` (UTF-16), and each glyph holds a `Cluster`: the **absolute UTF-16 index into
that string** of the first code unit of its cluster. This is the TXT-2 contract, unchanged; the constructor
enforces range, surrogate-pair safety and monotonicity, exactly as `ShapedRun` does.

Ownership: every run cut from a paragraph (all its lines, all its directional runs) shares the same string
instance. .NET strings are immutable, so sharing is safe and costs one reference per run; nothing is copied
however long the text is. Holding the original string is also what keeps an absolute index meaningful.

Rejected: a substring per run (copies, and would force clusters to become run-relative); a reordered "visual
text" (it is not the text, and every consumer would have to undo it); a document-level string table (a
serialization concern — see below). The logical order of the runs on a line is recovered by sorting on
`SourceStart`; ADR-010's sketched `logicalIndex` and `bidiLevel` fields are therefore not needed.
`Direction` is kept as **information only** — for extraction, accessibility, selection and debugging — and is
explicitly not permission to reorder, mirror or reshape.

### 5. Immutable, closed, in-memory

Everything is immutable after construction: collections are copied in and exposed as `ImmutableArray`/spans;
invariants are validated once, at construction (finite geometry, positive page sizes, glyph ids 0..65535,
source ranges, clusters, a non-default font id), so consumers never validate. One instance can be cached and
exported to several formats from several threads at once.

The command vocabulary is closed (`DrawGlyphRun`, `DrawLine`, `DrawRectangle`; the base constructor is
inaccessible outside the assembly) and grows only when a feature needs it. There is no table or text-box
command: layout reduces those to primitives.

`RenderedDocument` is an **in-memory engine contract, not a file format**: no serializer, no schema version,
free to change between engine versions — the opposite of `ReportDefinition`. A test fails if a serializer
appears in the assembly.

`RenderColor` is an independent primitive; reusing the schema's colour would have made the output contract
depend on the input contract.

## Consequences

- Exporters need no text library and no layout knowledge; "draw glyph ids at given positions with a verified
  font" is the whole text job. A new exporter cannot introduce an Arabic bug.
- PDF-1 has what it needs for a text layer: per-glyph clusters into logical text give ToUnicode / ActualText
  mappings, per cluster, without reshaping.
- Layout owns `ShapedRun → DrawGlyphRun`: scale design units to points, flip Y, walk the pen, convert the
  font identity. It is the only place that knows both models.
- Documents are larger than a text-only model (24 bytes per glyph plus run overhead). Accepted.
- A `RenderedDocument` is tied to exact font files; with a different font file the same report is a different
  document, and the identity says so.
- Because there is no wire format, a remote web viewer cannot receive a `RenderedDocument` yet. When that is
  needed it becomes its own decision (format, versioning, a string table to de-duplicate `SourceText`, font
  delivery).
- Glyph ids are limited to 16 bits, as in TrueType/OpenType and PDF CID fonts. Widening later is compatible.

## Open questions (deliberately not decided here)

1. **Where do the font bytes come from at export time?** The model carries identities only, and no font
   registry exists. Candidates: (a) the document carries a resource table id → bytes (self-contained, natural
   for serialization, costs memory per document); (b) exporters receive a font source next to the document,
   e.g. `Export(document, fonts)` (no duplication, but two things must travel together); (c) both — (b) in
   process, (a) when serialized. Layout already holds the `FontFace` bytes, so either is cheap to supply.
   To be decided by the first ticket that needs it (LAY-1 produces the ids, PDF-1 consumes the bytes).
   **Answered for in-process export by [ADR-017](ADR-017-pdf-export-with-skia.md) §2: option (b)** - the exporter
   receives the font files next to the document; (a)/(c) remain open for a serialized document.
   Whatever is chosen, `FontResourceId.Matches` is the mandatory check at the point of use.
2. **Font subsetting and the OFL** (carried over from ADR-010): subsetting is an exporter concern, invisible
   to this model.
3. **Semantic structure** for Excel/HTML/tagged PDF (carried over from ADR-003): future optional annotations;
   nothing in this contract prevents them.
