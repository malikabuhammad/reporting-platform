using System.Globalization;
using Reporting.Text.Bidi;
using Reporting.Text.LineBreaking;

namespace Reporting.Text.Tests.LineBreaking;

/// <summary>
/// Guards the generated table (UnicodeLineBreakData.g.cs) against being stale, hand-edited or generated with a class
/// numbering that disagrees with the LineBreakClass enum. The Unicode files are parsed here independently of the
/// generator and compared for every one of the 1,114,112 code points: the Line_Break class by NAME, and each flag
/// against its own source file.
/// </summary>
public class UnicodeLineBreakDataTests
{
    private const int CodePointCount = 0x110000;

    private static string[] ReadData(string name) =>
        File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "unicode", LineBreakResolver.UnicodeVersion, name));

    /// <summary>Long name -> short name for one property ("lb", "ea"), from PropertyValueAliases.txt.</summary>
    private static Dictionary<string, string> ShortNames(string property)
    {
        var map = new Dictionary<string, string>();
        foreach (var line in ReadData("PropertyValueAliases.txt"))
        {
            var parts = line.Split('#')[0].Split(';').Select(p => p.Trim()).ToArray();
            if (parts.Length >= 3 && parts[0] == property)
            {
                foreach (var alias in parts.Skip(1)) map[alias] = parts[1];
            }
        }

        return map;
    }

    [Fact]
    public void Data_files_are_the_pinned_unicode_version_shared_with_bidi_and_itemisation()
    {
        Assert.Equal("18.0.0", LineBreakResolver.UnicodeVersion);
        Assert.Equal(BidiResolver.UnicodeVersion, LineBreakResolver.UnicodeVersion);
        foreach (var file in new[] { "DerivedLineBreak", "DerivedEastAsianWidth", "LineBreakTest" })
        {
            Assert.StartsWith($"# {file}-{LineBreakResolver.UnicodeVersion}.txt", ReadData(file + ".txt")[0]);
        }

        Assert.Contains(ReadData("emoji-data.txt"), l => l.StartsWith($"# Version: {LineBreakResolver.UnicodeVersion}", StringComparison.Ordinal));
    }

    [Fact]
    public void The_enum_and_the_data_file_know_exactly_the_same_classes()
    {
        var inFile = ShortNames("lb").Values.Distinct().Order(StringComparer.Ordinal);

        Assert.Equal(inFile, Enum.GetNames<LineBreakClass>().Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Line_break_class_of_every_code_point_matches_DerivedLineBreak_txt()
    {
        var shortNames = ShortNames("lb");
        var expected = new string[CodePointCount];
        var lines = ReadData("DerivedLineBreak.txt");

        foreach (var line in lines.Where(l => l.StartsWith("# @missing:", StringComparison.Ordinal)))
        {
            var parts = line["# @missing:".Length..].Split(';');
            Fill(expected, parts[0], shortNames[parts[1].Trim()]);
        }

        foreach (var line in lines)
        {
            var content = line.Split('#')[0];
            if (string.IsNullOrWhiteSpace(content)) continue;
            var parts = content.Split(';');
            Fill(expected, parts[0], parts[1].Trim());
        }

        var mismatches = new List<string>();
        for (var codePoint = 0; codePoint < CodePointCount; codePoint++)
        {
            var actual = UnicodeLineBreakData.GetClass(codePoint).ToString();
            if (actual != expected[codePoint] && mismatches.Count < 10) mismatches.Add($"U+{codePoint:X4}: table {actual}, file {expected[codePoint]}");
        }

        Assert.Empty(mismatches);
    }

    [Fact]
    public void East_asian_flag_of_every_code_point_matches_DerivedEastAsianWidth_txt()
    {
        var shortNames = ShortNames("ea");
        var expected = new string[CodePointCount];
        var lines = ReadData("DerivedEastAsianWidth.txt");

        foreach (var line in lines.Where(l => l.StartsWith("# @missing:", StringComparison.Ordinal)))
        {
            var parts = line["# @missing:".Length..].Split(';');
            Fill(expected, parts[0], shortNames[parts[1].Trim()]);
        }

        foreach (var line in lines)
        {
            var content = line.Split('#')[0];
            if (string.IsNullOrWhiteSpace(content)) continue;
            var parts = content.Split(';');
            Fill(expected, parts[0], parts[1].Trim());
        }

        AssertFlag(UnicodeLineBreakData.EastAsian, cp => expected[cp] is "F" or "W" or "H");
    }

    [Fact]
    public void Extended_pictographic_flag_of_every_code_point_matches_emoji_data_txt()
    {
        var expected = new bool[CodePointCount];
        foreach (var line in ReadData("emoji-data.txt"))
        {
            var content = line.Split('#')[0];
            if (string.IsNullOrWhiteSpace(content)) continue;
            var parts = content.Split(';');
            if (parts[1].Trim() != "Extended_Pictographic") continue;
            var (first, last) = Bounds(parts[0]);
            for (var cp = first; cp <= last; cp++) expected[cp] = true;
        }

        Assert.True(expected.Count(x => x) > 2500, "emoji-data.txt should list thousands of Extended_Pictographic code points (2,830 in Unicode 18)");
        AssertFlag(UnicodeLineBreakData.ExtendedPictographic, cp => expected[cp]);
    }

    [Fact]
    public void General_category_flags_of_every_code_point_match_DerivedGeneralCategory_txt()
    {
        var category = new string[CodePointCount];
        foreach (var line in ReadData("DerivedGeneralCategory.txt"))
        {
            var content = line.Split('#')[0];
            if (string.IsNullOrWhiteSpace(content)) continue;
            var parts = content.Split(';');
            Fill(category, parts[0], parts[1].Trim());
        }

        Assert.All(category, c => Assert.NotNull(c)); // the derived file covers the whole code space
        AssertFlag(UnicodeLineBreakData.Unassigned, cp => category[cp] == "Cn");
        AssertFlag(UnicodeLineBreakData.Mark, cp => category[cp] is "Mn" or "Mc");
        AssertFlag(UnicodeLineBreakData.InitialPunctuation, cp => category[cp] == "Pi");
        AssertFlag(UnicodeLineBreakData.FinalPunctuation, cp => category[cp] == "Pf");
    }

    [Theory]
    [InlineData(0x000A, "LF")]
    [InlineData(0x000D, "CR")]
    [InlineData(0x000B, "BK")]   // LINE TABULATION: a mandatory break to UAX #14
    [InlineData(0x000C, "BK")]   // FORM FEED
    [InlineData(0x0085, "NL")]   // NEXT LINE
    [InlineData(0x2028, "BK")]   // LINE SEPARATOR
    [InlineData(0x2029, "BK")]   // PARAGRAPH SEPARATOR
    [InlineData(0x001C, "CM")]   // INFORMATION SEPARATOR FOUR: a paragraph separator to BiDi, but no break class here
    [InlineData(0x0009, "BA")]   // TAB
    [InlineData(0x0020, "SP")]
    [InlineData(0x00A0, "GL")]   // NO-BREAK SPACE
    [InlineData(0x200B, "ZW")]
    [InlineData(0x200D, "ZWJ")]
    [InlineData(0x2060, "WJ")]
    [InlineData(0x002D, "HY")]   // HYPHEN-MINUS
    [InlineData(0x00AD, "HH")]   // SOFT HYPHEN: BA -> HH in Unicode 18
    [InlineData(0x2010, "HH")]   // HYPHEN
    [InlineData(0x2012, "BA")]   // FIGURE DASH: HH -> BA in Unicode 18
    [InlineData(0x2013, "BA")]   // EN DASH: HH -> BA in Unicode 18
    [InlineData(0x2014, "B2")]   // EM DASH
    [InlineData(0x0041, "AL")]
    [InlineData(0x0627, "AL")]   // ARABIC LETTER ALEF
    [InlineData(0x064E, "CM")]   // ARABIC FATHA
    [InlineData(0x0301, "CM")]   // COMBINING ACUTE ACCENT
    [InlineData(0x05D0, "HL")]   // HEBREW LETTER ALEF
    [InlineData(0x0E01, "SA")]   // THAI CHARACTER KO KAI
    [InlineData(0x0E31, "SA")]   // THAI CHARACTER MAI HAN-AKAT (Mn)
    [InlineData(0x3041, "CJ")]   // HIRAGANA LETTER SMALL A
    [InlineData(0x4E00, "ID")]
    [InlineData(0x3400, "ID")]   // by the @missing default for the block
    [InlineData(0x1F600, "ID")]  // GRINNING FACE
    [InlineData(0x1F3FB, "EM")]  // EMOJI MODIFIER FITZPATRICK TYPE-1-2
    [InlineData(0x261D, "EB")]   // WHITE UP POINTING INDEX
    [InlineData(0x1F1E6, "RI")]  // REGIONAL INDICATOR SYMBOL LETTER A
    [InlineData(0x25CC, "AL")]   // DOTTED CIRCLE: the [◌] of LB28a, class AL
    [InlineData(0xD800, "SG")]   // a lone surrogate still has a class
    [InlineData(0xFFFC, "CB")]   // OBJECT REPLACEMENT CHARACTER
    [InlineData(0x20A0, "PR")]   // by the @missing default for the currency block
    [InlineData(0x10FFFF, "XX")] // noncharacter
    public void Spot_checks_read_well(int codePoint, string expected)
    {
        Assert.Equal(expected, UnicodeLineBreakData.GetClass(codePoint).ToString());
    }

    [Fact]
    public void Flag_spot_checks_read_well()
    {
        Assert.Equal(UnicodeLineBreakData.EastAsian, UnicodeLineBreakData.GetFlags(0x4E00) & UnicodeLineBreakData.EastAsian);        // Wide
        Assert.Equal(UnicodeLineBreakData.EastAsian, UnicodeLineBreakData.GetFlags(0xFF08) & UnicodeLineBreakData.EastAsian);        // FULLWIDTH LEFT PARENTHESIS
        Assert.Equal(0, UnicodeLineBreakData.GetFlags(0x0028) & UnicodeLineBreakData.EastAsian);                                     // LEFT PARENTHESIS: Narrow
        Assert.Equal(UnicodeLineBreakData.ExtendedPictographic, UnicodeLineBreakData.GetFlags(0x1F600) & UnicodeLineBreakData.ExtendedPictographic);
        Assert.Equal(UnicodeLineBreakData.InitialPunctuation, UnicodeLineBreakData.GetFlags(0x201C) & UnicodeLineBreakData.InitialPunctuation); // LEFT DOUBLE QUOTATION MARK
        Assert.Equal(UnicodeLineBreakData.FinalPunctuation, UnicodeLineBreakData.GetFlags(0x201D) & UnicodeLineBreakData.FinalPunctuation);     // RIGHT DOUBLE QUOTATION MARK
        Assert.Equal(0, UnicodeLineBreakData.GetFlags(0x0022) & (UnicodeLineBreakData.InitialPunctuation | UnicodeLineBreakData.FinalPunctuation)); // QUOTATION MARK: Po
        Assert.Equal(UnicodeLineBreakData.Mark, UnicodeLineBreakData.GetFlags(0x0E31) & UnicodeLineBreakData.Mark);
        Assert.Equal(0, UnicodeLineBreakData.GetFlags(0x0E01) & UnicodeLineBreakData.Mark);
        Assert.Equal(UnicodeLineBreakData.Unassigned, UnicodeLineBreakData.GetFlags(0x0378) & UnicodeLineBreakData.Unassigned);     // unassigned in the Greek block
    }

    private static void AssertFlag(byte flag, Func<int, bool> expected)
    {
        var mismatches = new List<string>();
        var set = 0;
        for (var codePoint = 0; codePoint < CodePointCount; codePoint++)
        {
            var actual = (UnicodeLineBreakData.GetFlags(codePoint) & flag) != 0;
            var wanted = expected(codePoint);
            if (wanted) set++;
            if (actual != wanted && mismatches.Count < 10) mismatches.Add($"U+{codePoint:X4}: table {actual}, file {wanted}");
        }

        Assert.Empty(mismatches);
        Assert.True(set > 0, $"flag {flag} is set for no code point at all");
    }

    private static void Fill(string[] target, string range, string value)
    {
        var (first, last) = Bounds(range);
        for (var cp = first; cp <= last; cp++) target[cp] = value;
    }

    private static (int First, int Last) Bounds(string range)
    {
        var bounds = range.Trim().Split("..");
        var first = Hex(bounds[0]);
        return (first, bounds.Length == 2 ? Hex(bounds[1]) : first);
    }

    private static int Hex(string s) => int.Parse(s.Trim(), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
}
