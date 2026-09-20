using Reporting.Text.Shaping;

namespace Reporting.Text.HarfBuzz.Tests;

/// <summary>
/// The pinned font and the test strings.
///
/// SOURCE SAFETY (same convention as the BiDi tests): right-to-left and combining characters are built from
/// numeric code points with the real text in a comment, so nothing in code is invisible or reordered by an
/// editor. The literals quoted from the ticket appear exactly once, in <see cref="TestDataTests"/>, where they
/// are compared with their numeric twins.
/// </summary>
internal static class TestData
{
    /// <summary>Amiri Regular 1.002, SIL OFL 1.1. Loaded from bytes; no operating-system font is ever involved.</summary>
    public static readonly FontFace Amiri =
        new(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "fonts", "Amiri", "Amiri-Regular.ttf")));

    public const string AmiriId = "sha256:ab391c4147d054c48976e98322ad0eefe1427aa0e0502a12a4c75d80a70cfcd7#0";

    public static string U(params int[] codePoints) => string.Concat(codePoints.Select(char.ConvertFromUtf32));

    // ---- Arabic words
    public static readonly string Marhaba = U(0x645, 0x631, 0x62D, 0x628, 0x627);          // "marhaba"
    public static readonly string Bikum = U(0x628, 0x643, 0x645);                          // "bikum"
    public static readonly string Fi = U(0x641, 0x64A);                                    // "fi"
    public static readonly string Minassat = U(0x645, 0x646, 0x635, 0x629);                // "minassat"
    public static readonly string AlTaqarir = U(0x627, 0x644, 0x62A, 0x642, 0x627, 0x631, 0x64A, 0x631); // "al-taqarir"
    public static readonly string Raqm = U(0x631, 0x642, 0x645);                           // "raqm"
    public static readonly string AlFatura = U(0x627, 0x644, 0x641, 0x627, 0x62A, 0x648, 0x631, 0x629);  // "al-fatura"
    public static readonly string AlAmeel = U(0x627, 0x644, 0x639, 0x645, 0x64A, 0x644);   // "al-ameel"
    public static readonly string Ahmad = U(0x623, 0x62D, 0x645, 0x62F);                   // "Ahmad"
    public static readonly string Muhammad = U(0x645, 0x62D, 0x645, 0x62F);                // "Muhammad", no marks: meem hah meem dal

    /// <summary>"Muhammad" fully vocalised: meem+damma, hah+fatha, meem+shadda+fatha, dal. 8 characters, 4 of them marks.</summary>
    public static readonly string MuhammadWithMarks = U(0x645, 0x64F, 0x62D, 0x64E, 0x645, 0x651, 0x64E, 0x62F);

    /// <summary>Ticket, case "Arabic joining": welcome to the reports platform. 26 characters.</summary>
    public static readonly string ArabicSentence = Marhaba + " " + Bikum + " " + Fi + " " + Minassat + " " + AlTaqarir;

    /// <summary>Ticket, case "RTL number context": "invoice number: INV-2026-00125".</summary>
    public static readonly string InvoiceNumberLine = Raqm + " " + AlFatura + ": INV-2026-00125";

    /// <summary>Ticket, integration case. 62 characters; the Arabic phrase is [25, 41).</summary>
    public static readonly string MixedInvoiceLine = "Invoice INV-2026-00125 - " + AlAmeel + " " + Ahmad + " " + Muhammad + " - Total 1,250.75 JOD";

    public const string LatinInvoice = "Invoice INV-2026-00125";

    // ---- supplementary plane (two UTF-16 code units each)
    public static readonly string ArabicMathAlef = U(0x1EE00); // ARABIC MATHEMATICAL ALEF: present in Amiri
    public static readonly string GrinningFace = U(0x1F600);   // not in Amiri -> glyph 0

    public static ShapingRequest Request(string text, RunDirection direction, string? script, string? language = null, double size = 12) =>
        new() { Text = text, Start = 0, Length = text.Length, Direction = direction, Font = Amiri, FontSize = size, Script = script, Language = language };

    public static ShapingRequest Rtl(string text, string? language = null) => Request(text, RunDirection.RightToLeft, "Arab", language);

    public static ShapingRequest Ltr(string text, string? language = null) => Request(text, RunDirection.LeftToRight, "Latn", language);

    public static int[] GlyphIds(ShapedRun run) => [.. run.Glyphs.ToArray().Select(g => g.GlyphId)];

    public static int[] Clusters(ShapedRun run) => [.. run.Glyphs.ToArray().Select(g => g.Cluster)];
}

public class TestDataTests
{
    [Fact]
    public void Numeric_test_strings_are_the_texts_from_the_ticket()
    {
        Assert.Equal("مرحبا بكم في منصة التقارير", TestData.ArabicSentence);
        Assert.Equal("رقم الفاتورة: INV-2026-00125", TestData.InvoiceNumberLine);
        Assert.Equal("Invoice INV-2026-00125 - العميل أحمد محمد - Total 1,250.75 JOD", TestData.MixedInvoiceLine);
    }

    [Fact]
    public void The_test_font_is_the_pinned_file()
    {
        Assert.Equal(TestData.AmiriId, TestData.Amiri.Id);
    }
}
