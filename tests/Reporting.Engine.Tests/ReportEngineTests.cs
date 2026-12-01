using Reporting.Engine.Tests.Support;
using Reporting.Rendering;
using Reporting.Schema;
using Reporting.Text.HarfBuzz;
using Reporting.Text.Itemization;
using Reporting.Text.Shaping;
using static Reporting.Engine.Tests.Support.EngineTestSupport;

namespace Reporting.Engine.Tests;

/// <summary>
/// The report engine (RLAY-1) with the real shaper and synthetic fonts whose numbers are exact: at 10 pt every glyph
/// advances 5 pt and every line box is 8 pt ascent + 2 pt descent. Schema geometry is millimetres; everything the
/// engine emits is points.
/// </summary>
public sealed class ReportEngineTests : IDisposable
{
    private readonly HarfBuzzTextShaper _shaper = new();

    public void Dispose() => _shaper.Dispose();

    private RenderedDocument Render(ReportDefinition report, string language = "und") => ReportEngine.Render(report, Context(_shaper, language));

    private ReportRenderException Refused(ReportDefinition report) => Assert.Throws<ReportRenderException>(() => Render(report));

    /// <summary>Twelve "aaaa" words: at 10 pt each "aaaa " is 20 pt, so a 10 mm (28.3 pt) wide box holds one per line.</summary>
    private static readonly string TwelveWords = string.Join(" ", Enumerable.Repeat("aaaa", 12));

    // ------------------------------------------------------------------ units, pages, documents

    [Fact]
    public void Schema_millimetres_become_points_at_the_engine_boundary()
    {
        var document = Render(Report(Page(210, 297, TextBox("Hello", x: 20, y: 30, width: 170, height: 12))));

        var page = Assert.Single(document.Pages);
        Assert.Equal((Pt(210), Pt(297)), (page.Width, page.Height));         // A4 in points: 595.28 × 841.89
        Assert.Equal(595.2755905511812, page.Width, 12);

        var run = Assert.Single(Runs(page));
        Assert.Equal(Pt(20), run.OriginX);                                    // left-aligned at the component's x
        Assert.Equal(Pt(30) + 8, run.OriginY);                                // the first line box starts at y; baseline = y + ascent
        Assert.Equal(10, run.FontSize);                                       // font size is already points in the schema
        Assert.Equal([0.0, 5, 10, 15, 20], run.Glyphs.ToArray().Select(g => g.X));
        Assert.Equal("Hello", run.GetSourceString());
    }

    [Fact]
    public void An_empty_report_has_no_pages_and_a_blank_page_is_one_blank_rendered_page()
    {
        var empty = Render(Report());
        Assert.Empty(empty.Pages);
        Assert.Empty(empty.FontResources);

        var blank = Render(Report(Page(100, 50)));
        var page = Assert.Single(blank.Pages);
        Assert.Equal((Pt(100), Pt(50)), (page.Width, page.Height));
        Assert.Empty(page.Commands);
    }

    [Fact]
    public void An_empty_text_component_renders_its_page_without_commands()
    {
        var page = Assert.Single(Render(Report(Page(100, 50, TextBox("", 10, 10, 50, 10)))).Pages);

        Assert.Empty(page.Commands);                                          // one empty line: a box, nothing to draw
    }

    [Fact]
    public void Literal_text_is_shown_exactly_as_written_braces_included()
    {
        const string literal = "Total {including tax} {{ Quantity * Price }}";
        var runs = Runs(Render(Report(Page(210, 297, TextBox(literal, 10, 10, 190, 20)))));

        Assert.Equal(literal, string.Concat(runs.OrderBy(r => r.SourceStart).Select(r => r.GetSourceString())));
        Assert.All(runs, r => Assert.Same(literal, r.SourceText));
    }

    // ------------------------------------------------------------------ several components

    [Fact]
    public void Components_are_laid_out_at_their_own_positions_and_painted_in_schema_order_overlaps_included()
    {
        var document = Render(Report(Page(210, 297,
            TextBox("First", 10, 10, 100, 10, name: "A"),
            TextBox("Second", 10, 40, 100, 10, name: "B"),
            TextBox("Third", 12, 11, 100, 10, name: "C"))));                     // overlaps A: painted over it, not moved

        var runs = Runs(Assert.Single(document.Pages));
        Assert.Equal(["First", "Second", "Third"], runs.Select(r => r.GetSourceString()));
        Assert.Equal([Pt(10), Pt(10), Pt(12)], runs.Select(r => r.OriginX));
        Assert.Equal([Pt(10) + 8, Pt(40) + 8, Pt(11) + 8], runs.Select(r => r.OriginY));
    }

    // ------------------------------------------------------------------ style

    [Theory]
    [InlineData(TextDirection.Ltr, HorizontalAlignment.Start, "left")]
    [InlineData(TextDirection.Ltr, HorizontalAlignment.End, "right")]
    [InlineData(TextDirection.Rtl, HorizontalAlignment.Start, "right")]
    [InlineData(TextDirection.Rtl, HorizontalAlignment.End, "left")]
    [InlineData(TextDirection.Ltr, HorizontalAlignment.Center, "center")]
    [InlineData(TextDirection.Rtl, HorizontalAlignment.Center, "center")]
    public void Logical_alignment_is_resolved_by_direction(TextDirection direction, HorizontalAlignment alignment, string edge)
    {
        var run = Assert.Single(Runs(Render(Report(Page(210, 297, TextBox("abc", 20, 20, 50, 10, Style(direction: direction, alignment: alignment)))))));
        double left = Pt(20), right = Pt(20) + Pt(50);

        var expected = edge switch { "left" => left, "right" => right - 15, _ => left + (Pt(50) - 15) / 2 };
        Assert.Equal(expected, run.OriginX, 9);                              // "abc" is 15 pt wide
    }

    [Fact]
    public void Colour_is_carried_channel_by_channel()
    {
        var run = Assert.Single(Runs(Render(Report(Page(100, 50, TextBox("x", 10, 10, 50, 10, Style(color: new Color(0x1F, 0x29, 0x37, 0x80))))))));

        Assert.Equal(new RenderColor(0x1F, 0x29, 0x37, 0x80), run.Color);
    }

    [Fact]
    public void Language_comes_from_the_context_and_is_und_by_default()
    {
        var recording = new RecordingShaper(_shaper);
        var report = Report(Page(100, 50, TextBox("abc", 10, 10, 50, 10)));

        ReportEngine.Render(report, Context(recording));
        Assert.All(recording.Requests, r => Assert.Equal("und", r.Language));

        var arabic = new RecordingShaper(_shaper);
        ReportEngine.Render(report, Context(arabic, language: "ar"));
        Assert.All(arabic.Requests, r => Assert.Equal("ar", r.Language));
        Assert.NotEmpty(arabic.Requests);
    }

    // ------------------------------------------------------------------ fonts

    [Fact]
    public void Fonts_come_only_from_the_hosts_font_set()
    {
        var bold = Assert.Single(Runs(Render(Report(Page(100, 50, TextBox("x", 10, 10, 50, 10, Style(bold: true)))))));
        Assert.Equal(FontResourceId.Parse(LatinBold.Id), bold.Font);        // (Latin, bold) is its own mapping

        Assert.Contains("'Unknown'", Refused(Report(Page(100, 50, TextBox("x", 10, 10, 50, 10, Style(family: "Unknown"))))).Message);
        Assert.Contains("bold: True", Refused(Report(Page(100, 50, TextBox("x", 10, 10, 50, 10, Style(family: Naskh, bold: true))))).Message); // no synthetic bold, no fallback to regular
        Refused(Report(Page(100, 50, TextBox("x", 10, 10, 50, 10, Style(family: "latin")))));                                                 // exact name: no case folding
    }

    [Fact]
    public void The_document_lists_exactly_the_fonts_its_runs_use()
    {
        // The font set maps four entries; the report uses the Latin primary and, by fallback for Arabic, Amiri.
        var document = Render(Report(Page(210, 297,
            TextBox("Total " + Marhaba, 10, 10, 190, 20, Style(family: "Latin+Naskh")),
            TextBox("plain", 10, 40, 190, 20))));

        var used = Runs(document).Select(r => r.Font).Distinct().ToArray();
        Assert.Equal(2, used.Length);
        Assert.Equal(used.OrderBy(f => f.ContentHash, StringComparer.Ordinal).ThenBy(f => f.FaceIndex), document.FontResources);
        Assert.Contains(FontResourceId.Parse(Amiri.Value.Id), document.FontResources);
        Assert.DoesNotContain(FontResourceId.Parse(LatinBold.Id), document.FontResources); // mapped but unused
        Assert.All(Runs(document), r => Assert.Contains(r.Font, document.FontResources)); // no orphan reference
    }

    // ------------------------------------------------------------------ pagination

    [Fact]
    public void A_long_text_component_continues_on_pages_of_the_same_size_in_the_same_frame()
    {
        // 12 one-word lines of 10 pt in a 12 mm (34.0 pt) tall box: 3 lines per page, 4 physical pages.
        var document = Render(Report(Page(100, 150, TextBox(TwelveWords, 20, 30, 10, 12))));

        Assert.Equal(4, document.Pages.Length);
        Assert.All(document.Pages, p => Assert.Equal((Pt(100), Pt(150)), (p.Width, p.Height)));
        Assert.All(document.Pages, p => Assert.Equal(3, Runs(p).Length));
        Assert.All(document.Pages, p => Assert.Equal(Pt(30) + 8, Runs(p)[0].OriginY)); // every page's first line at the box top
        Assert.All(Runs(document), r => Assert.Equal(Pt(20), r.OriginX));          // same frame x on every page

        var ranges = Runs(document).Select(r => (r.SourceStart, r.SourceEnd)).ToArray();
        Assert.Equal(0, ranges[0].SourceStart);
        Assert.All(ranges.Zip(ranges.Skip(1)), p => Assert.Equal(p.First.SourceEnd, p.Second.SourceStart)); // contiguous, absolute
    }

    [Fact]
    public void A_box_that_extends_past_the_page_bottom_gets_the_room_left_on_the_page()
    {
        // Page 50 mm tall, box from y = 40 mm, 30 mm tall: only 10 mm (28.3 pt) are on the page - two lines per page.
        var document = Render(Report(Page(100, 50, TextBox(string.Join(" ", Enumerable.Repeat("aaaa", 6)), 20, 40, 10, 30))));

        Assert.Equal(3, document.Pages.Length);
        Assert.All(document.Pages, p => Assert.Equal(2, Runs(p).Length));
    }

    [Fact]
    public void A_page_with_several_components_may_not_paginate()
    {
        var error = Refused(Report(Page(100, 150,
            TextBox("title", 10, 10, 50, 10, name: "Title"),
            TextBox(TwelveWords, 20, 30, 10, 12, name: "Body"))));

        Assert.Contains("'Body'", error.Message);
        Assert.Contains("2 components", error.Message);
    }

    [Fact]
    public void Schema_pages_render_in_order_each_with_its_own_continuations()
    {
        var document = Render(Report(
            Page(100, 100, TextBox("one", 10, 10, 50, 10)),
            Page(120, 120, TextBox(string.Join(" ", Enumerable.Repeat("aaaa", 6)), 10, 10, 10, 12)),  // 3 lines per page: 2 pages
            Page(140, 140, TextBox("three", 10, 10, 50, 10))));

        Assert.Equal([Pt(100), Pt(120), Pt(120), Pt(140)], document.Pages.Select(p => p.Width));
        Assert.Equal(["one", "aaaa ", "aaaa ", "three"], document.Pages.Select(p => Runs(p)[0].GetSourceString()));
    }

    // ------------------------------------------------------------------ refusals

    public static TheoryData<string, PageDefinition> InvalidGeometry => new()
    {
        { "page width 0", Page(0, 100) },
        { "page width negative", Page(-10, 100) },
        { "page height 0", Page(100, 0) },
        { "page width NaN", Page(double.NaN, 100) },
        { "page height infinite", Page(100, double.PositiveInfinity) },
        { "component width 0", Page(100, 100, TextBox("x", 10, 10, 0, 10)) },
        { "component height negative", Page(100, 100, TextBox("x", 10, 10, 50, -1)) },
        { "component x NaN", Page(100, 100, TextBox("x", double.NaN, 10, 50, 10)) },
        { "component y infinite", Page(100, 100, TextBox("x", 10, double.PositiveInfinity, 50, 10)) },
        { "component left of the page", Page(100, 100, TextBox("x", -1, 10, 50, 10)) },
        { "component below the page", Page(100, 100, TextBox("x", 10, 100, 50, 10)) },
        { "component right of the page", Page(100, 100, TextBox("x", 100, 10, 50, 10)) },
        { "component past the right edge", Page(100, 100, TextBox("x", 60, 10, 50, 10)) },
    };

    [Theory]
    [MemberData(nameof(InvalidGeometry))]
    public void Invalid_geometry_is_refused_with_a_clear_message(string description, PageDefinition page)
    {
        var error = Refused(Report(page));

        Assert.Contains("page 1", error.Message);
        Assert.False(string.IsNullOrWhiteSpace(description));
    }

    [Fact]
    public void Boundary_geometry_is_accepted()
    {
        Assert.Single(Render(Report(Page(100, 100, TextBox("", 50, 50, 50, 0)))).Pages);   // zero height, box ending exactly at the right edge
        Assert.Single(Render(Report(Page(100, 100, TextBox("x", 0, 0, 100, 100)))).Pages); // the whole page
    }

    private sealed record ImageComponent : ReportComponent;

    [Fact]
    public void A_component_type_this_engine_does_not_render_is_refused_not_skipped()
    {
        var image = new ImageComponent { Name = "Logo", Position = new Position(10, 10), Size = new Size(20, 20) };

        var error = Refused(Report(Page(100, 100, TextBox("before", 10, 40, 50, 10), image)));

        Assert.Contains("'Logo'", error.Message);
        Assert.Contains("ImageComponent", error.Message);
    }

    [Fact]
    public void Other_invalid_input_is_refused_too()
    {
        Refused(Report(Page(100, 100, TextBox("x", 10, 10, 50, 10, Style(size: 0)))));
        Refused(Report(Page(100, 100, TextBox("x", 10, 10, 50, 10, Style(size: double.NaN)))));
        Assert.Contains("TAB", Refused(Report(Page(100, 100, TextBox("a\tb", 10, 10, 50, 10)))).Message);   // tabs are still unsupported
        Assert.Throws<ArgumentNullException>(() => ReportEngine.Render(null!, Context(_shaper)));
        Assert.Throws<ArgumentNullException>(() => ReportEngine.Render(Report(), null!));
    }

    [Fact]
    public void The_context_refuses_an_ambiguous_or_empty_font_set()
    {
        Assert.Throws<ArgumentException>(() => new ReportRenderContext(_shaper, [new FontMapping("A", false, false, [LatinOnly]), new FontMapping("A", false, false, [LatinBold])]));
        Assert.Throws<ArgumentException>(() => new ReportRenderContext(_shaper, [new FontMapping("A", false, false, [])]));
        Assert.Throws<ArgumentException>(() => new ReportRenderContext(_shaper, [new FontMapping(" ", false, false, [LatinOnly])]));
        Assert.Throws<ArgumentNullException>(() => new ReportRenderContext(null!, []));
    }

    /// <summary>
    /// The context checks, when it is built, what layout would otherwise reject in the middle of a report: the language
    /// and the length of a fallback list, by itemisation's own rules. Render then never throws ArgumentException for the
    /// host's configuration - only ReportRenderException for the report.
    /// </summary>
    [Fact]
    public void The_context_refuses_a_language_or_a_fallback_list_itemisation_would_reject_when_it_is_built()
    {
        var language = Assert.Throws<ArgumentException>(() => new ReportRenderContext(_shaper, [new FontMapping(Latin, false, false, [LatinOnly])], "ar_JO"));
        var tooMany = Assert.Throws<ArgumentException>(() =>
            new ReportRenderContext(_shaper, [new FontMapping(Latin, false, false, [.. Enumerable.Repeat(LatinOnly, TextItemizer.MaxFonts + 1)])]));

        Assert.Equal("language", language.ParamName);
        Assert.Contains("'ar_JO' is not a BCP 47 language tag", language.Message, StringComparison.Ordinal);
        Assert.Equal("fonts", tooMany.ParamName);
        Assert.Contains($"'{Latin}' (bold: False, italic: False)", tooMany.Message, StringComparison.Ordinal);

        // The limits themselves are accepted, and such a context renders.
        var atTheLimit = new ReportRenderContext(_shaper, [new FontMapping(Latin, false, false, [.. Enumerable.Repeat(LatinOnly, TextItemizer.MaxFonts)])], "ar-JO");
        Assert.Single(ReportEngine.Render(Report(Page(100, 50, TextBox("Hello", 10, 10, 50, 10))), atTheLimit).Pages);
    }

    /// <summary>
    /// A font the shaper cannot load (FontFace accepts any bytes; HarfBuzz decides) fails when the context is built,
    /// naming the mapping and the font - before any report is rendered, and also when it is only a fallback.
    /// </summary>
    [Fact]
    public void Every_mapped_font_is_loaded_when_the_context_is_built_so_an_unusable_font_never_reaches_layout()
    {
        var broken = new FontFace("this is not a font"u8);
        var recording = new RecordingShaper(_shaper);

        var error = Assert.Throws<ArgumentException>(() => new ReportRenderContext(recording, [new FontMapping(Latin, false, false, [LatinOnly, broken])]));

        Assert.Equal("fonts", error.ParamName);
        Assert.Contains(broken.Id, error.Message, StringComparison.Ordinal);
        Assert.Contains($"'{Latin}' (bold: False, italic: False)", error.Message, StringComparison.Ordinal);
        Assert.Empty(recording.Requests); // loading is not shaping
    }

    // ------------------------------------------------------------------ the shipped sample

    [Fact]
    public void The_shipped_sample_renders_through_the_serializer_and_the_engine()
    {
        var report = ReportSerializer.Deserialize(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "hello-report.json")));
        var context = new ReportRenderContext(_shaper, [new FontMapping("Noto Naskh Arabic", true, false, [Amiri.Value])]);

        var document = ReportEngine.Render(report, context);

        var page = Assert.Single(document.Pages);
        Assert.Equal((Pt(210), Pt(297)), (page.Width, page.Height));
        Assert.Contains(Runs(page), r => r.Direction == GlyphRunDirection.RightToLeft);
        Assert.Contains(Runs(page), r => r.Direction == GlyphRunDirection.LeftToRight);
        Assert.Equal([FontResourceId.Parse(Amiri.Value.Id)], document.FontResources.ToArray()); // an array: two ImmutableArrays compare by reference
    }
}
