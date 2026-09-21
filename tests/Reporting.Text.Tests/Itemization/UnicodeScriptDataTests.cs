using System.Globalization;
using Reporting.Text.Bidi;
using Reporting.Text.Itemization;

namespace Reporting.Text.Tests.Itemization;

/// <summary>
/// Guards UnicodeScriptData.g.cs the same way UnicodeBidiDataTests guards the BiDi table: the Unicode files are
/// parsed again here, independently of the generator, and compared for EVERY code point.
/// </summary>
public class UnicodeScriptDataTests
{
    private static string[] ReadData(string name) =>
        File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "unicode", TextItemizer.UnicodeVersion, name));

    private static int Hex(string s) => int.Parse(s.Trim(), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);

    private static void Fill<T>(T[] target, string range, T value)
    {
        var bounds = range.Trim().Split("..");
        var first = Hex(bounds[0]);
        var last = bounds.Length == 2 ? Hex(bounds[1]) : first;
        Array.Fill(target, value, first, last - first + 1);
    }

    [Fact]
    public void Script_data_and_bidi_data_are_the_same_pinned_unicode_version()
    {
        Assert.Equal("18.0.0", TextItemizer.UnicodeVersion);
        Assert.Equal(BidiResolver.UnicodeVersion, TextItemizer.UnicodeVersion);
        foreach (var file in new[] { "Scripts", "PropertyValueAliases", "DerivedGeneralCategory" })
        {
            Assert.StartsWith($"# {file}-{TextItemizer.UnicodeVersion}.txt", ReadData(file + ".txt")[0]);
        }
    }

    [Fact]
    public void Script_of_every_code_point_matches_Scripts_txt()
    {
        // long name -> ISO 15924 code, from PropertyValueAliases.txt ("sc ; Arab ; Arabic")
        var isoCode = new Dictionary<string, string>();
        foreach (var line in ReadData("PropertyValueAliases.txt"))
        {
            var parts = line.Split('#')[0].Split(';').Select(p => p.Trim()).ToArray();
            if (parts.Length >= 3 && parts[0] == "sc") isoCode[parts[2]] = parts[1];
        }

        var expected = new string[0x110000];
        Array.Fill(expected, "Zzzz"); // @missing: Unknown
        foreach (var line in ReadData("Scripts.txt"))
        {
            var content = line.Split('#')[0];
            if (string.IsNullOrWhiteSpace(content)) continue;
            var parts = content.Split(';');
            Fill(expected, parts[0], isoCode[parts[1].Trim()]);
        }

        var mismatches = new List<string>();
        for (var cp = 0; cp < expected.Length; cp++)
        {
            var actual = UnicodeScriptData.GetCode(UnicodeScriptData.GetScript(cp));
            if (actual != expected[cp] && mismatches.Count < 10) mismatches.Add($"U+{cp:X4}: table {actual}, file {expected[cp]}");
        }

        Assert.Empty(mismatches);
    }

    [Fact]
    public void Itemisation_class_of_every_code_point_matches_DerivedGeneralCategory_txt()
    {
        var expected = new ItemizationClass[0x110000];
        foreach (var line in ReadData("DerivedGeneralCategory.txt"))
        {
            var content = line.Split('#')[0];
            if (string.IsNullOrWhiteSpace(content)) continue;
            var parts = content.Split(';');
            var cls = parts[1].Trim() switch
            {
                "Mn" or "Mc" or "Me" => ItemizationClass.Mark,
                "Cf" or "Cc" or "Zl" or "Zp" => ItemizationClass.Transparent,
                _ => ItemizationClass.Other,
            };
            Fill(expected, parts[0], cls);
        }

        var mismatches = new List<string>();
        for (var cp = 0; cp < expected.Length; cp++)
        {
            var actual = UnicodeScriptData.GetClass(cp);
            if (actual != expected[cp] && mismatches.Count < 10) mismatches.Add($"U+{cp:X4}: table {actual}, file {expected[cp]}");
        }

        Assert.Empty(mismatches);
    }

    [Theory]
    [InlineData(0x0041, "Latn", "Other")]        // LATIN CAPITAL LETTER A
    [InlineData(0x0627, "Arab", "Other")]        // ARABIC LETTER ALEF
    [InlineData(0x0020, "Zyyy", "Other")]        // SPACE: Common
    [InlineData(0x0031, "Zyyy", "Other")]        // DIGIT ONE: Common
    [InlineData(0x002D, "Zyyy", "Other")]        // HYPHEN-MINUS: Common
    [InlineData(0x0028, "Zyyy", "Other")]        // LEFT PARENTHESIS: Common
    [InlineData(0x0661, "Arab", "Other")]        // ARABIC-INDIC DIGIT ONE: Arabic, unlike European digits
    [InlineData(0x060C, "Zyyy", "Other")]        // ARABIC COMMA: Common (shared with other scripts)
    [InlineData(0x064B, "Zinh", "Mark")]         // ARABIC FATHATAN: Inherited
    [InlineData(0x0651, "Zinh", "Mark")]         // ARABIC SHADDA: Inherited
    [InlineData(0x0610, "Arab", "Mark")]         // ARABIC SIGN SALLALLAHOU...: a mark WITH a script of its own
    [InlineData(0x0301, "Zinh", "Mark")]         // COMBINING ACUTE ACCENT
    [InlineData(0x200D, "Zinh", "Transparent")]  // ZERO WIDTH JOINER
    [InlineData(0x200F, "Zyyy", "Transparent")]  // RIGHT-TO-LEFT MARK
    [InlineData(0x000A, "Zyyy", "Transparent")]  // LINE FEED
    [InlineData(0xFE0F, "Zinh", "Mark")]         // VARIATION SELECTOR-16
    [InlineData(0x0431, "Cyrl", "Other")]        // CYRILLIC SMALL LETTER BE
    [InlineData(0x1F600, "Zyyy", "Other")]       // GRINNING FACE: Common
    [InlineData(0x1EE00, "Arab", "Other")]       // ARABIC MATHEMATICAL ALEF (supplementary plane)
    [InlineData(0xE000, "Zzzz", "Other")]        // private use: Unknown
    public void Spot_checks_read_well(int codePoint, string script, string itemizationClass)
    {
        Assert.Equal(script, UnicodeScriptData.GetCode(UnicodeScriptData.GetScript(codePoint)));
        Assert.Equal(itemizationClass, UnicodeScriptData.GetClass(codePoint).ToString());
    }
}
