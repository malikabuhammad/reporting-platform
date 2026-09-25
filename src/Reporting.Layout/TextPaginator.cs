using System.Collections.Immutable;

namespace Reporting.Layout;

/// <summary>
/// The part of a page that text may occupy, in points, page coordinates (top-left origin, Y down). For a laid-out
/// block, <see cref="Width"/> must be the width the block was laid out for; <see cref="Left"/> and <see cref="Top"/>
/// may be anywhere - pagination translates the lines there (see <see cref="TextPaginator"/>).
/// </summary>
public readonly record struct PageContentArea(double Left, double Top, double Width, double Height);

/// <summary>
/// Pagination of text that is already laid out (ticket PAG-1): the lines of a <see cref="LaidOutTextBlock"/> are
/// distributed over a sequence of page content areas - the first page's, then the continuation pages' - and moved
/// vertically into them.
/// <code>
///     LaidOutTextBlock (lines final: broken, shaped, measured, positioned)  →  PaginatedTextBlock (page slices)
/// </code>
///
/// PAGINATION NEVER REFLOWS OR RESHAPES. It chooses which existing lines go on which page, never where lines break: it
/// holds no shaper, no line breaker and no BiDi resolver, so it cannot. Every line keeps its source range, glyphs,
/// clusters, fonts, widths and metrics; only its position changes, by a translation (<see cref="LaidOutLine.MovedTo"/>):
/// deltaX = area.Left − the block's left edge, deltaY = the line's new top − its old top; every run's origin moves by
/// (deltaX, deltaY), its glyphs stay relative to it.
///
/// THE RULES (ADR-015):
///   - FIT is decided on line boxes, never ink: lines i..j fit a page when lines[j].Bottom − lines[i].Top ≤ the area's
///     height, in the block's own coordinates - their line boxes plus the line gaps BETWEEN them, not the gap after the
///     last one (LAY-2: the gap separates a line from the next). No tolerance: the required height is the very
///     difference a caller would compute, so an area of exactly that height fits, and a hair less does not.
///   - The FIRST line on a page starts at the area's top: the gap that separated it from the previous page's last line
///     belonged between two lines that are no longer adjacent, and is not carried over. Lines below it keep their
///     block-relative spacing: top = area.Top + (line.Top − first.Top).
///   - GREEDY, whole lines: as many as fit, in order; no widow/orphan control, no keep-together (V1).
///   - PROGRESS: a fresh page always takes at least one line. A line taller than an empty page is placed there anyway
///     and the page reports its vertical overflow - never deleted, re-broken, scaled, clipped or looped over.
///   - WIDTH: a laid-out block has a fixed layout width. Areas with the same width are compatible, wherever their left
///     edge is - the lines are translated horizontally; an area of another width is rejected, because it would need
///     the text reflowed (layout's job, not pagination's).
///
/// Linear in the number of lines (each line is examined once, plus one failed check per page). Static and pure: the
/// same block can be paginated any number of times, concurrently, with different areas.
/// </summary>
public static class TextPaginator
{
    /// <summary>
    /// Distributes the lines of <paramref name="block"/> over <paramref name="firstPage"/>, then as many
    /// <paramref name="continuationPage"/>s as needed.
    /// </summary>
    /// <exception cref="ArgumentException">An area's width is not the width the block was laid out for (reflow would be needed).</exception>
    public static PaginatedTextBlock Paginate(LaidOutTextBlock block, PageContentArea firstPage, PageContentArea continuationPage)
    {
        ArgumentNullException.ThrowIfNull(block);
        Validate(block, firstPage, nameof(firstPage));
        Validate(block, continuationPage, nameof(continuationPage));

        var lines = block.Lines;
        var pages = ImmutableArray.CreateBuilder<TextPageSlice>();
        for (var first = 0; first < lines.Length;)
        {
            var area = pages.Count == 0 ? firstPage : continuationPage;
            var end = PageEnd(lines, first, area.Height);
            pages.Add(Place(pages.Count, area, lines, first, end));
            first = end;
        }

        return new PaginatedTextBlock(block, pages.DrainToImmutable());
    }

    /// <summary>
    /// The end (exclusive) of the lines that go on a page starting with line <paramref name="first"/>: greedy - every
    /// following line whose box still fits - and never fewer than one line (progress). The one place a later policy
    /// (widows, orphans, keep-together) would adjust the choice.
    /// </summary>
    private static int PageEnd(ImmutableArray<LaidOutLine> lines, int first, double height)
    {
        var top = lines[first].Top;
        var end = first + 1; // the first line always goes on the page, whether it fits or not
        while (end < lines.Length && lines[end].Bottom - top <= height) end++;
        return end;
    }

    private static TextPageSlice Place(int pageIndex, PageContentArea area, ImmutableArray<LaidOutLine> lines, int first, int end)
    {
        var top = lines[first].Top;
        var inPlace = area.Top == top && area.Left == lines[first].Area.Left;
        var placed = ImmutableArray.CreateBuilder<LaidOutLine>(end - first);
        for (var i = first; i < end; i++)
        {
            // Already there (the block laid out exactly where this page's area starts): the line itself, not a copy.
            placed.Add(inPlace ? lines[i] : lines[i].MovedTo(area.Left, area.Top + (lines[i].Top - top)));
        }

        return new TextPageSlice(pageIndex, area, first, placed.MoveToImmutable(), usedHeight: lines[end - 1].Bottom - top);
    }

    private static void Validate(LaidOutTextBlock block, PageContentArea area, string name)
    {
        if (!double.IsFinite(area.Left) || !double.IsFinite(area.Top)) throw new ArgumentOutOfRangeException(name, area, "The page area's position must be finite.");
        if (!double.IsFinite(area.Height) || area.Height < 0) throw new ArgumentOutOfRangeException(name, area, "The page area's height must be finite and not negative.");
        if (area.Width != block.Area.Width)
        {
            throw new ArgumentException(
                $"The page area's width ({area.Width}) is not the width the block was laid out for ({block.Area.Width}). Pagination " +
                "translates lines and never reflows them: lay the text out again for the other width.", name);
        }
    }
}

/// <summary>
/// A laid-out block distributed over pages: one slice per page, in order, never empty (LAY-2 blocks always have a line,
/// even for empty text, and that line box takes space). Immutable. <see cref="Block"/> is the input, unchanged.
/// </summary>
public sealed class PaginatedTextBlock
{
    internal PaginatedTextBlock(LaidOutTextBlock block, ImmutableArray<TextPageSlice> pages)
    {
        Block = block;
        Pages = pages;
    }

    /// <summary>The block that was paginated - the same instance, untouched.</summary>
    public LaidOutTextBlock Block { get; }

    /// <summary>The page slices, first page first.</summary>
    public ImmutableArray<TextPageSlice> Pages { get; }

    public int PageCount => Pages.Length;

    /// <summary>True when some page holds a line taller than its area (placed anyway, for progress).</summary>
    public bool OverflowsVertically => Pages.Any(page => page.Overflows);
}

/// <summary>
/// The lines of one page: consecutive lines of the block, moved so that the first one's line box starts at the area's
/// top and translated to the area's left edge. Source ranges, glyphs, widths and metrics are the block's; only positions
/// are page-relative.
/// </summary>
public sealed class TextPageSlice
{
    internal TextPageSlice(int pageIndex, PageContentArea area, int firstLineIndex, ImmutableArray<LaidOutLine> lines, double usedHeight)
    {
        PageIndex = pageIndex;
        Area = area;
        FirstLineIndex = firstLineIndex;
        Lines = lines;
        UsedHeight = usedHeight;
    }

    /// <summary>0 for the first page, then 1, 2, ... - the page's position in this pagination.</summary>
    public int PageIndex { get; }

    /// <summary>The content area the lines were placed in.</summary>
    public PageContentArea Area { get; }

    /// <summary>Index, in <see cref="PaginatedTextBlock.Block"/>'s lines, of this page's first line.</summary>
    public int FirstLineIndex { get; }

    /// <summary>The page's lines, at page positions. Never empty.</summary>
    public ImmutableArray<LaidOutLine> Lines { get; }

    /// <summary>The source range the page covers: absolute UTF-16 indices, as in the block - never renumbered per page.</summary>
    public int SourceStart => Lines[0].SourceStart;

    public int SourceEnd => Lines[^1].SourceEnd;

    /// <summary>Height taken from the area's top to the last line's bottom: line boxes and the gaps between them.</summary>
    public double UsedHeight { get; }

    /// <summary>What is left of the area below the last line; 0 when it overflows.</summary>
    public double RemainingHeight => Math.Max(0, Area.Height - UsedHeight);

    /// <summary>True when the page's single line is taller than the area (the only way a page can overflow).</summary>
    public bool Overflows => UsedHeight > Area.Height;

    /// <summary>By how many points the page's content exceeds the area's height; 0 when it fits.</summary>
    public double Overflow => Math.Max(0, UsedHeight - Area.Height);
}
