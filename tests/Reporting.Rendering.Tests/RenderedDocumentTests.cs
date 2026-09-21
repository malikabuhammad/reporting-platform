using System.Collections.Immutable;
using static Reporting.Rendering.Tests.TestSupport;

namespace Reporting.Rendering.Tests;

public class RenderedDocumentTests
{
    private static DrawLine Line() => new(10, 10, 100, 10, 0.5, RenderColor.Black);

    // ------------------------------------------------------------------ document and pages

    [Fact]
    public void One_page()
    {
        var document = new RenderedDocument([A4(Line())]);

        var page = Assert.Single(document.Pages);
        Assert.Single(page.Commands);
    }

    [Fact]
    public void Multiple_pages_keep_their_order_sizes_and_commands()
    {
        var portrait = A4(Line(), ArabicRun());
        var landscape = new RenderedPage(841.8898, 595.2756, [Line()]);
        var empty = new RenderedPage(100, 50, []);

        var document = new RenderedDocument([portrait, landscape, empty]);

        Assert.Equal(3, document.Pages.Length);
        Assert.Same(portrait, document.Pages[0]); // the same page objects, in the order given
        Assert.Same(landscape, document.Pages[1]);
        Assert.Same(empty, document.Pages[2]);
        Assert.Equal(2, document.Pages[0].Commands.Length);
        Assert.True(document.Pages[1].Width > document.Pages[1].Height);
        Assert.Empty(document.Pages[2].Commands); // a blank page is a real page
    }

    [Fact]
    public void A_document_without_pages_is_valid()
    {
        Assert.Empty(new RenderedDocument([]).Pages);
    }

    [Fact]
    public void Page_dimensions_are_points()
    {
        var page = A4();

        Assert.Equal(595.2756, page.Width, precision: 4);  // 210 mm
        Assert.Equal(841.8898, page.Height, precision: 4); // 297 mm
        Assert.Equal(210, RenderUnits.ToMillimetres(page.Width), precision: 10);
    }

    [Theory]
    [InlineData(0, 100)]
    [InlineData(100, 0)]
    [InlineData(-1, 100)]
    [InlineData(100, -1)]
    [InlineData(double.NaN, 100)]
    [InlineData(100, double.NaN)]
    [InlineData(double.PositiveInfinity, 100)]
    [InlineData(100, double.NegativeInfinity)]
    public void Invalid_page_sizes_are_rejected(double width, double height)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new RenderedPage(width, height, []));
    }

    [Fact]
    public void Nulls_are_rejected_at_construction()
    {
        Assert.Throws<ArgumentNullException>(() => new RenderedPage(100, 100, null!));
        Assert.Throws<ArgumentException>(() => new RenderedPage(100, 100, [Line(), null!]));
        Assert.Throws<ArgumentNullException>(() => new RenderedDocument(null!));
        Assert.Throws<ArgumentException>(() => new RenderedDocument([A4(), null!]));
    }

    // ------------------------------------------------------------------ immutability

    [Fact]
    public void Collections_are_copied_so_the_producer_cannot_change_the_result_afterwards()
    {
        var commands = new List<RenderCommand> { Line() };
        var page = new RenderedPage(100, 100, commands);
        var pages = new List<RenderedPage> { page };
        var document = new RenderedDocument(pages);

        commands.Add(Line());
        commands.Clear();
        pages.Add(A4());

        Assert.Single(page.Commands);
        Assert.Single(document.Pages);
    }

    [Fact]
    public void Nothing_in_the_model_can_be_modified_after_construction()
    {
        // Structural proof: the collection types cannot be mutated or down-cast to something mutable, and no
        // public type has a settable property or a public field.
        Assert.IsType<ImmutableArray<RenderCommand>>(A4().Commands);
        Assert.IsType<ImmutableArray<RenderedPage>>(new RenderedDocument([]).Pages);

        var assembly = typeof(RenderedDocument).Assembly;
        var settable = assembly.GetExportedTypes()
            .SelectMany(t => t.GetProperties().Where(p => p.SetMethod is { IsPublic: true } set && !IsInitOnly(set)).Select(p => $"{t.Name}.{p.Name}"));
        var publicMutableFields = assembly.GetExportedTypes()
            .Where(t => !t.IsEnum)
            .SelectMany(t => t.GetFields().Where(f => !f.IsInitOnly && !f.IsLiteral).Select(f => $"{t.Name}.{f.Name}"));

        Assert.Empty(settable);
        Assert.Empty(publicMutableFields);

        static bool IsInitOnly(System.Reflection.MethodInfo setter) =>
            setter.ReturnParameter.GetRequiredCustomModifiers().Any(m => m.FullName == "System.Runtime.CompilerServices.IsExternalInit");
    }

    [Fact]
    public void One_document_can_be_read_by_several_consumers_at_once()
    {
        // Several "exporters" walk the same instance concurrently and must all see exactly the same thing.
        // Not a stress test: immutability is established structurally above; this shows the intended usage works.
        var document = new RenderedDocument(Enumerable.Range(0, 20).Select(i => A4(Line(), ArabicRun(originY: 100 + i), new DrawRectangle(0, 0, 10, 10, RenderColor.Black))));
        var expected = Describe(document);

        var seen = new string[8];
        Parallel.For(0, seen.Length, i => seen[i] = Describe(document));

        Assert.All(seen, s => Assert.Equal(expected, s));
        Assert.Equal(expected, Describe(document)); // and reading changed nothing

        static string Describe(RenderedDocument d) => string.Join("|", d.Pages.SelectMany(p => p.Commands).Select(c => c switch
        {
            DrawGlyphRun r => $"run@{r.OriginY}:{string.Join(',', r.Glyphs.ToArray().Select(g => $"{g.GlyphId}/{g.Cluster}/{g.X}"))}:{r.GetSourceString().Length}",
            DrawLine l => $"line {l.X1},{l.Y1},{l.X2},{l.Y2}",
            DrawRectangle q => $"rect {q.Width}x{q.Height}",
            _ => throw new InvalidOperationException("unknown command"),
        }));
    }

    // ------------------------------------------------------------------ fonts used by a document

    [Fact]
    public void A_document_lists_each_font_it_needs_exactly_once()
    {
        var document = new RenderedDocument(
        [
            A4(ArabicRun(font: FontB), Line(), ArabicRun(font: FontA)),
            A4(ArabicRun(font: FontA)),
        ]);

        Assert.Equal(2, document.FontResources.Length);
        Assert.Contains(FontA, document.FontResources);
        Assert.Contains(FontB, document.FontResources);

        // Stable order (by identity), so that exporters produce the same bytes for the same document.
        Assert.Equal(document.FontResources.OrderBy(f => f.ContentHash, StringComparer.Ordinal), document.FontResources);
        Assert.Empty(new RenderedDocument([A4(Line())]).FontResources);
    }
}
