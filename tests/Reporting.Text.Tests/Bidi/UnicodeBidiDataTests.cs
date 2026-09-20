using System.Globalization;
using System.Text;
using Reporting.Text.Bidi;

namespace Reporting.Text.Tests.Bidi;

/// <summary>
/// Guards the generated table (UnicodeBidiData.g.cs) against being stale, hand-edited or generated with a
/// class numbering that disagrees with the BidiClass enum. The Unicode files are parsed here independently
/// of the generator and compared by class NAME for every one of the 1,114,112 code points.
/// </summary>
public class UnicodeBidiDataTests
{
    private static readonly Dictionary<string, string> ShortNameOf = new()
    {
        ["Left_To_Right"] = "L", ["Right_To_Left"] = "R", ["Arabic_Letter"] = "AL", ["European_Number"] = "EN",
        ["European_Separator"] = "ES", ["European_Terminator"] = "ET", ["Arabic_Number"] = "AN", ["Common_Separator"] = "CS",
        ["Nonspacing_Mark"] = "NSM", ["Boundary_Neutral"] = "BN", ["Paragraph_Separator"] = "B", ["Segment_Separator"] = "S",
        ["White_Space"] = "WS", ["Other_Neutral"] = "ON", ["Left_To_Right_Embedding"] = "LRE", ["Left_To_Right_Override"] = "LRO",
        ["Right_To_Left_Embedding"] = "RLE", ["Right_To_Left_Override"] = "RLO", ["Pop_Directional_Format"] = "PDF",
        ["Left_To_Right_Isolate"] = "LRI", ["Right_To_Left_Isolate"] = "RLI", ["First_Strong_Isolate"] = "FSI", ["Pop_Directional_Isolate"] = "PDI",
    };

    private static string[] ReadData(string name) =>
        File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "unicode", BidiResolver.UnicodeVersion, name));

    [Fact]
    public void Data_files_are_the_pinned_unicode_version()
    {
        Assert.Equal("18.0.0", BidiResolver.UnicodeVersion);
        foreach (var file in new[] { "DerivedBidiClass", "BidiBrackets", "BidiTest", "BidiCharacterTest" })
        {
            Assert.StartsWith($"# {file}-{BidiResolver.UnicodeVersion}.txt", ReadData(file + ".txt")[0]);
        }
    }

    [Fact]
    public void Bidi_class_of_every_code_point_matches_DerivedBidiClass_txt()
    {
        var expected = new string[0x110000];
        var lines = ReadData("DerivedBidiClass.txt");

        foreach (var line in lines.Where(l => l.StartsWith("# @missing:", StringComparison.Ordinal)))
        {
            var parts = line["# @missing:".Length..].Split(';');
            Fill(parts[0], ShortNameOf[parts[1].Trim()]);
        }

        foreach (var line in lines)
        {
            var content = line.Split('#')[0];
            if (string.IsNullOrWhiteSpace(content)) continue;
            var parts = content.Split(';');
            Fill(parts[0], parts[1].Trim());
        }

        var mismatches = new List<string>();
        for (var codePoint = 0; codePoint < expected.Length; codePoint++)
        {
            var actual = UnicodeBidiData.GetBidiClass(codePoint).ToString();
            if (actual != expected[codePoint] && mismatches.Count < 10) mismatches.Add($"U+{codePoint:X4}: table {actual}, file {expected[codePoint]}");
        }

        Assert.Empty(mismatches);

        void Fill(string range, string value)
        {
            var bounds = range.Trim().Split("..");
            var first = Hex(bounds[0]);
            var last = bounds.Length == 2 ? Hex(bounds[1]) : first;
            for (var cp = first; cp <= last; cp++) expected[cp] = value;
        }
    }

    [Fact]
    public void Paired_brackets_match_BidiBrackets_txt()
    {
        var expected = new Dictionary<int, (int Pair, bool Opening)>();
        foreach (var line in ReadData("BidiBrackets.txt"))
        {
            var content = line.Split('#')[0];
            if (string.IsNullOrWhiteSpace(content)) continue;
            var parts = content.Split(';');
            expected[Hex(parts[0])] = (Hex(parts[1]), parts[2].Trim() == "o");
        }

        Assert.NotEmpty(expected);
        Assert.Equal(expected.Count, UnicodeBidiData.BracketCount);

        // Every code point: brackets are found with the right pair, everything else is not a bracket.
        for (var codePoint = 0; codePoint < 0x110000; codePoint++)
        {
            var found = UnicodeBidiData.TryGetPairedBracket(codePoint, out var pair, out var opening);
            Assert.Equal(expected.ContainsKey(codePoint), found);
            if (found) Assert.Equal(expected[codePoint], (pair, opening));
        }
    }

    /// <summary>
    /// BD16 matches brackets by canonical equivalence. The implementation hard-codes the two brackets that have a
    /// canonical decomposition instead of calling a normaliser. This test asks the runtime's normaliser (allowed in
    /// tests, not in the product) whether that list is still complete - it will fail after a Unicode update that
    /// adds another such bracket.
    /// </summary>
    [Fact]
    public void Hard_coded_canonical_bracket_mapping_is_complete()
    {
        for (var i = 0; i < UnicodeBidiData.BracketCount; i++)
        {
            var codePoint = UnicodeBidiData.BracketCodePointAt(i);
            var decomposed = char.ConvertFromUtf32(codePoint).Normalize(NormalizationForm.FormD);
            var canonical = char.ConvertToUtf32(decomposed, 0);
            Assert.Equal(canonical, UnicodeBidiData.CanonicalBracket(codePoint));
        }

        Assert.Equal(0x3008, UnicodeBidiData.CanonicalBracket(0x2329));
        Assert.Equal(0x3009, UnicodeBidiData.CanonicalBracket(0x232A));
    }

    [Theory]
    [InlineData(0x0041, "L")]    // LATIN CAPITAL LETTER A
    [InlineData(0x0627, "AL")]   // ARABIC LETTER ALEF
    [InlineData(0x05D0, "R")]    // HEBREW LETTER ALEF
    [InlineData(0x0031, "EN")]   // DIGIT ONE
    [InlineData(0x0661, "AN")]   // ARABIC-INDIC DIGIT ONE
    [InlineData(0x06F1, "EN")]   // EXTENDED ARABIC-INDIC DIGIT ONE (Persian): European number, by design of Unicode
    [InlineData(0x060C, "CS")]   // ARABIC COMMA
    [InlineData(0x064B, "NSM")]  // ARABIC FATHATAN
    [InlineData(0x2066, "LRI")]  // LEFT-TO-RIGHT ISOLATE
    [InlineData(0x10FFFF, "BN")] // noncharacter
    [InlineData(0x0870, "AL")]   // Arabic Extended-B
    [InlineData(0x08FF, "NSM")]
    [InlineData(0x07FB, "R")]    // unassigned, but inside a right-to-left block: R by the @missing defaults
    [InlineData(0xD800, "L")]    // a lone surrogate still has a class
    [InlineData(0x1F600, "ON")]  // GRINNING FACE
    [InlineData(0x1E900, "R")]   // ADLAM CAPITAL LETTER ALIF (supplementary plane, right-to-left)
    public void Spot_checks_read_well(int codePoint, string expected)
    {
        Assert.Equal(expected, UnicodeBidiData.GetBidiClass(codePoint).ToString());
    }

    private static int Hex(string s) => int.Parse(s.Trim(), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
}
