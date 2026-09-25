# ADR-015: Pagination of laid-out text — whole lines, greedy, no reflow

## Status

Accepted — 2026-09-25 (ticket PAG-1, with its frame-rule correction). Builds on ADR-011 (rendered model: positions relative to the run origin, so a
finished run can be moved) and ADR-014 (a text block's lines, line boxes and line gaps).

## Context

LAY-2 produces a `LaidOutTextBlock`: lines already broken (LB-1), shaped, measured and positioned, stacked at
`next top = Bottom + LineGap` from the block's top. A report needs that block split over pages whose content areas may
differ (a first page with more header space than the continuation pages). What must be decided once:

- what may change when a line moves to a page, and what must not;
- how "fits" is measured, and at what precision;
- where the first line of a continuation page goes, given that LAY-2's line gap is the space *between* two lines
  (`LaidOutLine.LineGap`: "recommended extra space below this line before the next one"; no gap after a block's last
  line);
- what happens when a page cannot hold even one line;
- what happens when a page area has another left edge or another width than the block was laid out for.

## Decision

1. **Pagination never re-breaks, reshapes or reflows text.** It distributes existing `LaidOutLine`s over pages.
   `TextPaginator` holds no shaper, line breaker or BiDi resolver: it cannot. A moved line keeps its source range,
   metrics, widths and hanging width; each run keeps font, size, colour, direction, source, advance and every glyph
   (id, relative position, cluster). A moved line is TRANSLATED: deltaX = the page area's left − the block's left,
   deltaY = the line's new top − its old top; the line's area and content left move by deltaX, every run's origin by
   (deltaX, deltaY) - new objects, the originals untouched (`LaidOutLine.MovedTo`, runs rebuilt with the public
   `DrawGlyphRun` constructor; `Reporting.Rendering` is unchanged).
2. **Greedy whole-line fitting on line boxes.** Lines i..j fit a page of height H when
   `lines[j].Bottom − lines[i].Top ≤ H`, in the block's own coordinates: their line boxes and the gaps between them,
   never the gap after the last, never ink, never a font size. As many lines as fit, in order. No tolerance is added:
   the required height is exactly that difference, so an area of that height fits and one a hair smaller does not.
3. **The first line on a page starts at the content area's top.** The gap that separated it from the previous page's
   last line belonged between two lines that are no longer adjacent and is dropped. Lines below it keep their
   block-relative spacing: `top = area.Top + (line.Top − first.Top)`. When the area's top is the first line's own top,
   the lines are reused as they are.
4. **Progress is guaranteed.** A page always takes at least one line. A line taller than an empty page is placed
   there, and the page reports `Overflows` / `Overflow`; it is never deleted, re-broken, scaled or clipped. Only a
   single-line page can overflow.
5. **A fixed layout width.** A `LaidOutTextBlock` has a fixed layout width. Pagination may translate it horizontally
   between page content areas with the same width. A different page content width is incompatible because it requires
   text reflow: it is rejected (`ArgumentException`), never silently reused.
6. **Results are page slices, not pages.** `PaginatedTextBlock` → `TextPageSlice`s (page index, area, first line
   index, the moved lines, used / remaining height, overflow). No `RenderedPage` is created: report/page layout owns
   physical pages. A block always has at least one line (LAY-2 lays empty text out as one empty line), so a pagination
   always has at least one slice; an explicit blank line is a real line and takes its height.
7. **No typographic policies in V1.** No widow/orphan control, no keep-together, no keep-with-next, no page breaks.
   The choice of a page's last line is one function (`PageEnd`), where such a policy would later adjust the choice.

### Rejected

| Alternative | Why not |
|---|---|
| Re-running `TextBoxLayout` per page with the remaining height | Line boundaries would depend on page geometry, and shaping would be repeated; LAY-2's lines are final. |
| Accumulating tops per page (`page.Top + h1 + g1 + …`) for the fit test | A second arithmetic path whose rounding can disagree with the block's coordinates by an ulp - "exact fit" would fail by accident. |
| An epsilon in the fit comparison | Would admit lines that do not fit; the block's own coordinates make it unnecessary. |
| Carrying the previous line gap to the top of the next page | The gap separates two lines; at a page top there is no line above. |
| Dropping or clipping a line that cannot fit an empty page | Loses content; forward progress with reported overflow is explicit and visible. |
| Reusing the same lines on a page area of another width | Pretends a layout is correct for a width it was not made for. |
| Requiring the block's left edge as well (the first PAG-1 draft) | A left edge is a position, not a layout constraint: translating costs nothing and needs no layout work. |
| Creating `RenderedPage`s here, or a translate method in `Reporting.Rendering` | Pages belong to report layout; the public constructor already moves a run without new API (it copies and re-validates the glyphs: O(glyphs), linear). |

## Consequences

- Pagination is O(lines + pages) decisions plus one copy of each moved line's glyph runs; pure and static, so one block
  can be paginated concurrently with different areas.
- Page geometry of a moved line is `area.Top + (line.Top − first.Top)` vertically and `+ (area.Left − block left)`
  horizontally; its runs' origins follow its baseline exactly; distances between lines on a page are the block's up to floating-point rounding of that one subtraction.
- Report layout will convert page slices into `RenderedPage`s, add headers/footers, and later decide keep-together,
  widows/orphans and page breaks around `PageEnd`.
