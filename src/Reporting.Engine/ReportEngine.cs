using Reporting.Layout;
using Reporting.Rendering;
using Reporting.Schema;
using Reporting.Text.Bidi;

namespace Reporting.Engine;

/// <summary>
/// Renders a report definition into the engine's output contract (ticket RLAY-1):
/// <code>
///     ReportDefinition
///       → per schema page: validate, millimetres → points ONCE (ADR-009, RenderUnits)
///       → per text component: style + fonts resolved → TextBoxLayout (LAY-2) → TextPaginator (PAG-1)
///       → RenderedPage(s): the lines' DrawGlyphRuns, in component order
///     RenderedDocument (it collects the font identities its runs use)
/// </code>
///
/// It orchestrates; it implements no text algorithm - BiDi, itemisation, shaping, line breaking, positioning and
/// pagination all come from the layers below and are used as they are (no Arabic- or direction-specific code here).
/// Everything below this class is in points.
///
/// RLAY-1 SCOPE, stated so nothing is assumed: literal text components only - the text is shown exactly as written,
/// braces included (no expressions, no data binding); no images, lines, rectangles, tables, headers or footers; no
/// PDF. Anything else is refused with a <see cref="ReportRenderException"/>, never skipped.
///
/// PAGES AND COMPONENTS (ADR-016):
///   - a schema page with no component is one blank rendered page; a report with no page is a document with none;
///   - components are laid out independently at their own positions and painted in schema order (overlaps are not
///     resolved: later components paint over earlier ones);
///   - a component's box is its text frame: its width is the layout width, its height the room on the page - cut to
///     the page's bottom edge when the box extends past it. Text that needs more room is paginated (PAG-1) with the
///     SAME frame repeated on continuation pages of the same physical size;
///   - a page with several components must not paginate: only a page with exactly one text component may continue
///     onto further pages. Multi-component flow belongs to bands, later;
///   - text is never shrunk, clipped, truncated or given an ellipsis; horizontal overflow of unbreakable content stays
///     as layout reports it.
/// </summary>
public static class ReportEngine
{
    /// <exception cref="ReportRenderException">The report cannot be rendered by this engine: invalid geometry, an unsupported component, a font the host did not map, or a page layout RLAY-1 does not define.</exception>
    public static RenderedDocument Render(ReportDefinition report, ReportRenderContext context)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(context);
        if (report.Pages is null) throw new ReportRenderException("The report has no page list.");

        var layout = new TextBoxLayout(context.Shaper);
        var pages = new List<RenderedPage>();
        for (var index = 0; index < report.Pages.Count; index++)
        {
            pages.AddRange(RenderPage(report.Pages[index], index, layout, context));
        }

        return new RenderedDocument(pages);
    }

    private static IEnumerable<RenderedPage> RenderPage(PageDefinition page, int pageIndex, TextBoxLayout layout, ReportRenderContext context)
    {
        if (page is null) throw new ReportRenderException($"Page {pageIndex + 1} is missing.");
        var where = $"page {pageIndex + 1}";
        RequirePositive(page.Size.Width, $"{where}: page width");
        RequirePositive(page.Size.Height, $"{where}: page height");

        // THE unit boundary: schema millimetres become points here, and nowhere else.
        var pageWidth = RenderUnits.FromMillimetres(page.Size.Width);
        var pageHeight = RenderUnits.FromMillimetres(page.Size.Height);

        var components = page.Components ?? [];
        if (components.Count == 0) return [new RenderedPage(pageWidth, pageHeight, [])];

        var blocks = new List<PaginatedTextBlock>(components.Count);
        foreach (var component in components)
        {
            blocks.Add(LayOut(component, page, where, pageHeight, layout, context));
        }

        var continuing = blocks.FindIndex(block => block.PageCount > 1);
        if (continuing < 0)
        {
            // Everything fits: one physical page, components in schema order (paint order).
            return [new RenderedPage(pageWidth, pageHeight, blocks.SelectMany(block => block.Pages[0].Lines).SelectMany(line => line.GlyphRuns))];
        }

        if (components.Count > 1)
        {
            throw new ReportRenderException(
                $"{where}: text component '{components[continuing].Name}' needs {blocks[continuing].PageCount} pages, but the page has " +
                $"{components.Count} components. RLAY-1 continues a page only when it holds a single text component; with several " +
                "components every one must fit its box on the page (flowing several components across pages needs bands).");
        }

        // One component, several physical pages of the schema page's size: one per page slice.
        return blocks[0].Pages.Select(slice => new RenderedPage(pageWidth, pageHeight, slice.Lines.SelectMany(line => line.GlyphRuns)));
    }

    private static PaginatedTextBlock LayOut(ReportComponent component, PageDefinition page, string where, double pageHeight, TextBoxLayout layout, ReportRenderContext context)
    {
        if (component is null) throw new ReportRenderException($"{where}: a component is missing.");
        if (component is not TextComponent text)
        {
            throw new ReportRenderException(
                $"{where}: component '{component.Name}' is a {component.GetType().Name}, which this engine does not render. RLAY-1 renders text components only.");
        }

        where = $"{where}, component '{text.Name}'";
        Geometry(text, page, where);
        var style = Style(text, where, context);

        // Millimetres → points, once. Below this line everything is points.
        var x = RenderUnits.FromMillimetres(text.Position.X);
        var y = RenderUnits.FromMillimetres(text.Position.Y);
        var width = RenderUnits.FromMillimetres(text.Size.Width);
        var height = RenderUnits.FromMillimetres(text.Size.Height);

        LaidOutTextBlock block;
        try
        {
            block = layout.LayoutTextBox(text.Text ?? throw new ReportRenderException($"{where}: the text is missing."), 0, text.Text.Length, style, new LineArea(x, y, width));
        }
        catch (NotSupportedException ex)
        {
            throw new ReportRenderException($"{where}: {ex.Message}", ex);
        }

        // The frame on this page: the component's box, cut to the page's bottom edge. Continuation pages repeat it.
        var frame = new PageContentArea(x, y, width, Math.Min(y + height, pageHeight) - y);
        return TextPaginator.Paginate(block, frame, frame);
    }

    /// <summary>
    /// The geometry the engine owns, checked in the schema's own unit (millimetres) before any conversion: finite
    /// numbers, a positive width, a height that is not negative, an origin on the page, and a box that does not extend
    /// past the page's right edge (the width is the layout width: cutting it would mean another layout). A box that
    /// extends past the page's BOTTOM is allowed: the room is cut to the page and the rest paginates.
    /// </summary>
    private static void Geometry(TextComponent text, PageDefinition page, string where)
    {
        RequireFinite(text.Position.X, $"{where}: x");
        RequireFinite(text.Position.Y, $"{where}: y");
        RequirePositive(text.Size.Width, $"{where}: width");
        RequireFinite(text.Size.Height, $"{where}: height");
        if (text.Size.Height < 0) throw new ReportRenderException($"{where}: height is {text.Size.Height} mm; it must not be negative.");

        if (text.Position.X < 0 || text.Position.Y < 0 || text.Position.X >= page.Size.Width || text.Position.Y >= page.Size.Height)
        {
            throw new ReportRenderException(
                $"{where}: the position ({text.Position.X}, {text.Position.Y}) mm is not on the {page.Size.Width} × {page.Size.Height} mm page. " +
                "Content outside the page would be invisible.");
        }

        if (text.Position.X + text.Size.Width > page.Size.Width)
        {
            throw new ReportRenderException(
                $"{where}: the box ends at x = {text.Position.X + text.Size.Width} mm, past the page's right edge at {page.Size.Width} mm.");
        }
    }

    /// <summary>
    /// The schema's text style mapped to layout's: fonts from the host's font set (with the context's language - the
    /// schema has none - already validated as layout's ItemizationContext), size in points (the schema's only
    /// non-millimetre length), colour channel by channel, base direction, and the LOGICAL alignment resolved to a
    /// physical one by that direction (start = left for LTR, right for RTL).
    /// </summary>
    private static LineStyle Style(TextComponent text, string where, ReportRenderContext context)
    {
        var style = text.Style ?? throw new ReportRenderException($"{where}: the style is missing.");
        if (!(style.FontSize > 0) || !double.IsFinite(style.FontSize)) throw new ReportRenderException($"{where}: font size {style.FontSize} pt must be a positive, finite number.");
        if (style.FontFamily is null || !context.TryGetItemization(style.FontFamily, style.Bold, style.Italic, out var itemization))
        {
            throw new ReportRenderException(
                $"{where}: the font set has no fonts for '{style.FontFamily}' (bold: {style.Bold}, italic: {style.Italic}). Map it in the " +
                "ReportRenderContext: there is no OS font lookup and no implicit fallback.");
        }

        var rtl = style.Direction switch
        {
            TextDirection.Ltr => false,
            TextDirection.Rtl => true,
            _ => throw new ReportRenderException($"{where}: unknown text direction {style.Direction}."),
        };

        var alignment = style.HorizontalAlignment switch
        {
            HorizontalAlignment.Start => rtl ? LineAlignment.Right : LineAlignment.Left,
            HorizontalAlignment.End => rtl ? LineAlignment.Left : LineAlignment.Right,
            HorizontalAlignment.Center => LineAlignment.Center,
            _ => throw new ReportRenderException($"{where}: unknown horizontal alignment {style.HorizontalAlignment}."),
        };

        return new LineStyle(
            itemization, // validated with the context: the language and the fallback list cannot fail here
            style.FontSize,
            rtl ? ParagraphDirection.RightToLeft : ParagraphDirection.LeftToRight,
            alignment,
            new RenderColor(style.Color.R, style.Color.G, style.Color.B, style.Color.A));
    }

    private static void RequireFinite(double value, string what)
    {
        if (!double.IsFinite(value)) throw new ReportRenderException($"{what} is {value}; it must be a finite number of millimetres.");
    }

    private static void RequirePositive(double value, string what)
    {
        if (!(value > 0) || !double.IsFinite(value)) throw new ReportRenderException($"{what} is {value}; it must be a positive, finite number of millimetres.");
    }
}

/// <summary>Thrown when a report cannot be rendered by this engine. The message names the page and component.</summary>
public sealed class ReportRenderException : Exception
{
    public ReportRenderException(string message) : base(message) { }

    public ReportRenderException(string message, Exception innerException) : base(message, innerException) { }
}
