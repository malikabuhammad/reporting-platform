using System.Text;
using System.Text.RegularExpressions;
using Docnet.Core;
using Docnet.Core.Models;
using Reporting.Engine;
using Reporting.Rendering;
using Reporting.Schema;
using Reporting.Text.HarfBuzz;
using Reporting.Text.Shaping;
using UglyToad.PdfPig;

namespace Reporting.Export.Pdf.Tests.Support;

/// <summary>
/// Real documents for the exporter: reports rendered by the engine with HarfBuzz and the pinned Amiri font - the
/// production path, not hand-made glyph ids - and two independent PDF readers to check what came out.
/// </summary>
internal static class PdfTestSupport
{
    public static string U(params int[] codePoints) => string.Concat(codePoints.Select(char.ConvertFromUtf32));

    public static readonly Lazy<byte[]> AmiriBytes = new(() => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "fonts", "Amiri", "Amiri-Regular.ttf")));

    public static readonly Lazy<FontFace> Amiri = new(() => new FontFace(AmiriBytes.Value));

    public static ReadOnlyMemory<byte>[] AmiriFiles => [AmiriBytes.Value];

    /// <summary>"marhaban bil-alam" (hello world).</summary>
    public static readonly string ArabicHello = U(0x645, 0x631, 0x62D, 0x628, 0x627) + " " + U(0x628, 0x627, 0x644, 0x639, 0x627, 0x644, 0x645);

    /// <summary>"Muhammad" - four letters, four different contextual forms.</summary>
    public static readonly string Muhammad = U(0x645, 0x62D, 0x645, 0x62F);

    public const string Naskh = "Naskh";

    public static TextComponent TextBox(string text, double x, double y, double width, double height, TextDirection direction = TextDirection.Ltr,
        double size = 16, Color? color = null, string name = "Text") => new()
    {
        Name = name,
        Position = new Position(x, y),
        Size = new Size(width, height),
        Text = text,
        Style = new TextStyle { FontFamily = Naskh, FontSize = size, Direction = direction, Color = color ?? Color.Black },
    };

    public static PageDefinition Page(double width, double height, params ReportComponent[] components) => new() { Size = new Size(width, height), Components = components };

    public static ReportDefinition Report(params PageDefinition[] pages) => new() { Name = "Pdf", Pages = pages };

    /// <summary>Renders with the real shaper and Amiri as "Naskh".</summary>
    public static RenderedDocument Render(ReportDefinition report)
    {
        using var shaper = new HarfBuzzTextShaper();
        return ReportEngine.Render(report, new ReportRenderContext(shaper, [new FontMapping(Naskh, false, false, [Amiri.Value])]));
    }

    public static RenderedDocument RenderLine(string text, TextDirection direction = TextDirection.Ltr) =>
        Render(Report(Page(210, 297, TextBox(text, 20, 20, 170, 20, direction))));

    public static byte[] ToPdf(RenderedDocument document, PdfExportOptions? options = null) => PdfExporter.Export(document, AmiriFiles, options);

    // ------------------------------------------------------------------ readers

    /// <summary>PDFium's text of one page (0-based).</summary>
    public static string PdfiumText(byte[] pdf, int page = 0)
    {
        lock (DocLib.Instance) // PDFium is not thread-safe; xUnit runs test classes in parallel.
        {
            using var reader = DocLib.Instance.GetDocReader(pdf, new PageDimensions(1.0));
            using var pageReader = reader.GetPageReader(page);
            return pageReader.GetText();
        }
    }

    public static int PdfiumPageCount(byte[] pdf)
    {
        lock (DocLib.Instance)
        {
            using var reader = DocLib.Instance.GetDocReader(pdf, new PageDimensions(1.0));
            return reader.GetPageCount();
        }
    }

    /// <summary>PdfPig's characters of one page (1-based), in content order.</summary>
    public static string PdfPigText(byte[] pdf, int page = 1)
    {
        using var document = PdfDocument.Open(pdf);
        return string.Concat(document.GetPage(page).Letters.Select(l => l.Value));
    }

    /// <summary>Without whitespace and the invisible BiDi controls readers like to insert.</summary>
    public static string Compact(string text) => Regex.Replace(text, @"[\s‎‏‪-‮⁦-⁩﻿]", "");

    /// <summary>The characters of <paramref name="text"/> as a sorted multiset, for order-insensitive recall.</summary>
    public static string Multiset(string text) => string.Concat(Compact(text).Normalize(NormalizationForm.FormC).Order());
}
