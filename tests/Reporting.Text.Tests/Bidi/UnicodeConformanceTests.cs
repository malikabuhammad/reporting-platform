using System.Globalization;
using System.Text;
using Reporting.Text.Bidi;
using Xunit.Abstractions;

namespace Reporting.Text.Tests.Bidi;

/// <summary>
/// Runs EVERY case of the two official Unicode conformance files through the public API.
/// Nothing is sampled and nothing is skipped silently: each test prints how many cases ran, failed and
/// were skipped (with the reason), and fails if the file did not yield the expected order of magnitude
/// of cases - so a parser that quietly reads nothing cannot pass.
/// </summary>
public class UnicodeConformanceTests(ITestOutputHelper output)
{
    private static string DataFile(string name) =>
        Path.Combine(AppContext.BaseDirectory, "unicode", BidiResolver.UnicodeVersion, name);

    // ------------------------------------------------------------------------------------------ BidiTest.txt

    /// <summary>
    /// BidiTest.txt is written in terms of Bidi_Class values, not characters. Each class is represented by a
    /// real character of that class so that the test goes through the public, string-based API (and thereby
    /// also through the generated property table). The file guarantees that no paired brackets are involved,
    /// so ON is represented by a character that is not a bracket.
    /// </summary>
    private static readonly Dictionary<string, int> Representative = new()
    {
        ["L"] = 0x0061,   // LATIN SMALL LETTER A
        ["R"] = 0x05D0,   // HEBREW LETTER ALEF
        ["AL"] = 0x0627,  // ARABIC LETTER ALEF
        ["EN"] = 0x0030,  // DIGIT ZERO
        ["ES"] = 0x002B,  // PLUS SIGN
        ["ET"] = 0x0023,  // NUMBER SIGN
        ["AN"] = 0x0660,  // ARABIC-INDIC DIGIT ZERO
        ["CS"] = 0x002C,  // COMMA
        ["NSM"] = 0x0300, // COMBINING GRAVE ACCENT
        ["BN"] = 0x00AD,  // SOFT HYPHEN
        ["B"] = 0x2029,   // PARAGRAPH SEPARATOR
        ["S"] = 0x0009,   // CHARACTER TABULATION
        ["WS"] = 0x0020,  // SPACE
        ["ON"] = 0x0021,  // EXCLAMATION MARK
        ["LRE"] = 0x202A, ["RLE"] = 0x202B, ["PDF"] = 0x202C, ["LRO"] = 0x202D, ["RLO"] = 0x202E,
        ["LRI"] = 0x2066, ["RLI"] = 0x2067, ["FSI"] = 0x2068, ["PDI"] = 0x2069,
    };

    [Fact]
    public void Representative_characters_really_have_the_class_they_stand_for()
    {
        foreach (var (name, codePoint) in Representative)
        {
            Assert.Equal(name, UnicodeBidiData.GetBidiClass(codePoint).ToString());
        }

        Assert.Equal(Enum.GetNames<BidiClass>().Order(), Representative.Keys.Order());
    }

    [Fact]
    public void BidiTest_txt_all_cases_pass()
    {
        var tally = new Tally("BidiTest.txt");
        string[] expectedLevels = [];
        int[] expectedOrder = [];
        var lineNumber = 0;

        foreach (var rawLine in File.ReadLines(DataFile("BidiTest.txt")))
        {
            lineNumber++;
            var line = rawLine.Split('#')[0].Trim();
            if (line.Length == 0) continue;

            if (line.StartsWith("@Levels:", StringComparison.Ordinal))
            {
                expectedLevels = Tokens(line["@Levels:".Length..]);
                continue;
            }

            if (line.StartsWith("@Reorder:", StringComparison.Ordinal))
            {
                expectedOrder = [.. Tokens(line["@Reorder:".Length..]).Select(int.Parse)];
                continue;
            }

            if (line[0] == '@')
            {
                tally.Skip($"unknown directive '{line.Split(':')[0]}'");
                continue;
            }

            var fields = line.Split(';');
            var text = string.Concat(Tokens(fields[0]).Select(c => char.ConvertFromUtf32(Representative[c])));
            var bitset = int.Parse(fields[1].Trim(), CultureInfo.InvariantCulture);

            // Bit 1 = auto (P2/P3), bit 2 = LTR, bit 4 = RTL.
            foreach (var (bit, direction) in new[] { (1, ParagraphDirection.Auto), (2, ParagraphDirection.LeftToRight), (4, ParagraphDirection.RightToLeft) })
            {
                if ((bitset & bit) == 0) continue;
                Check(tally, $"line {lineNumber} [{fields[0].Trim()}] {direction}", text, direction, expectedParagraphLevel: null, expectedLevels, expectedOrder);
            }
        }

        tally.Report(output);
        Assert.True(tally.Executed > 700_000, $"Only {tally.Executed} cases were executed; the file should contain far more. Is the parser broken?");
        Assert.True(tally.Failed == 0, tally.FailureSummary());
        Assert.True(tally.Skipped == 0, tally.SkipSummary());
    }

    // ------------------------------------------------------------------------------------------ BidiCharacterTest.txt

    [Fact]
    public void BidiCharacterTest_txt_all_cases_pass()
    {
        var tally = new Tally("BidiCharacterTest.txt");
        var lineNumber = 0;

        foreach (var rawLine in File.ReadLines(DataFile("BidiCharacterTest.txt")))
        {
            lineNumber++;
            var line = rawLine.Split('#')[0].Trim();
            if (line.Length == 0) continue;

            var fields = line.Split(';');
            if (fields.Length != 5)
            {
                tally.Skip($"expected 5 fields, found {fields.Length}");
                continue;
            }

            var text = string.Concat(Tokens(fields[0]).Select(hex => char.ConvertFromUtf32(int.Parse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture))));
            var direction = fields[1].Trim() switch
            {
                "0" => ParagraphDirection.LeftToRight,
                "1" => ParagraphDirection.RightToLeft,
                "2" => ParagraphDirection.Auto,
                var other => throw new InvalidDataException($"line {lineNumber}: unknown paragraph direction '{other}'"),
            };

            Check(tally, $"line {lineNumber} [{fields[0].Trim()}] {direction}", text, direction,
                expectedParagraphLevel: int.Parse(fields[2].Trim(), CultureInfo.InvariantCulture),
                Tokens(fields[3]),
                [.. Tokens(fields[4]).Select(int.Parse)]);
        }

        tally.Report(output);
        Assert.True(tally.Executed > 90_000, $"Only {tally.Executed} cases were executed; the file should contain far more. Is the parser broken?");
        Assert.True(tally.Failed == 0, tally.FailureSummary());
        Assert.True(tally.Skipped == 0, tally.SkipSummary());
    }

    // ------------------------------------------------------------------------------------------ shared

    /// <summary>Expected values are indexed by CODE POINT; the API is indexed by UTF-16 position.</summary>
    private static void Check(Tally tally, string name, string text, ParagraphDirection direction, int? expectedParagraphLevel, string[] expectedLevels, int[] expectedOrder)
    {
        tally.Executed++;

        var result = BidiResolver.Resolve(text, direction);

        // Both files treat the whole input as one paragraph on one line.
        if (result.Paragraphs.Count != 1)
        {
            tally.Fail($"{name}: expected one paragraph, got {result.Paragraphs.Count}");
            return;
        }

        if (expectedParagraphLevel is { } paragraphLevel && result.Paragraphs[0].Level != paragraphLevel)
        {
            tally.Fail($"{name}: paragraph level {result.Paragraphs[0].Level}, expected {paragraphLevel}");
            return;
        }

        var utf16Index = new List<int>(); // code point index -> UTF-16 index
        for (var i = 0; i < text.Length; i += char.IsSurrogatePair(text, i) ? 2 : 1) utf16Index.Add(i);
        var codePointIndex = new int[text.Length];
        for (var k = 0; k < utf16Index.Count; k++) codePointIndex[utf16Index[k]] = k;

        var levels = new byte[text.Length];
        result.GetLineLevels(0, text.Length, levels);

        if (expectedLevels.Length != utf16Index.Count)
        {
            tally.Fail($"{name}: {expectedLevels.Length} expected levels for {utf16Index.Count} code points");
            return;
        }

        for (var k = 0; k < expectedLevels.Length; k++)
        {
            var removed = result.IsRemovedByX9(utf16Index[k]);
            if (expectedLevels[k] == "x")
            {
                if (!removed)
                {
                    tally.Fail($"{name}: code point {k} should be removed by X9 but is not");
                    return;
                }

                continue;
            }

            if (removed || levels[utf16Index[k]] != int.Parse(expectedLevels[k], CultureInfo.InvariantCulture))
            {
                tally.Fail($"{name}: levels [{Describe(levels, utf16Index, result)}], expected [{string.Join(' ', expectedLevels)}]");
                return;
            }
        }

        // Visual order: expand the visual runs into code point indices. Inside a right-to-left run the characters
        // appear in descending logical order - the test derives that; the production code never reorders characters.
        var order = new List<int>();
        foreach (var run in result.GetVisualRuns(0, text.Length))
        {
            var indices = Enumerable.Range(run.Start, run.Length)
                .Where(i => !char.IsLowSurrogate(text[i]) || i == 0 || !char.IsHighSurrogate(text[i - 1]))
                .Where(i => !result.IsRemovedByX9(i))
                .Select(i => codePointIndex[i]);
            order.AddRange(run.IsRightToLeft ? indices.Reverse() : indices);
        }

        if (!order.SequenceEqual(expectedOrder))
        {
            tally.Fail($"{name}: visual order [{string.Join(' ', order)}], expected [{string.Join(' ', expectedOrder)}]");
        }
    }

    private static string Describe(byte[] levels, List<int> utf16Index, BidiResult result) =>
        string.Join(' ', utf16Index.Select(i => result.IsRemovedByX9(i) ? "x" : levels[i].ToString(CultureInfo.InvariantCulture)));

    private static string[] Tokens(string s) => s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    private sealed class Tally(string file)
    {
        private readonly List<string> _failures = [];
        private readonly Dictionary<string, int> _skips = [];

        public int Executed { get; set; }

        public int Failed { get; private set; }

        public int Skipped => _skips.Values.Sum();

        public void Fail(string message)
        {
            Failed++;
            if (_failures.Count < 25) _failures.Add(message);
        }

        public void Skip(string reason) => _skips[reason] = _skips.GetValueOrDefault(reason) + 1;

        public void Report(ITestOutputHelper output) =>
            output.WriteLine($"{file} (Unicode {BidiResolver.UnicodeVersion}): executed {Executed}, passed {Executed - Failed}, failed {Failed}, skipped {Skipped}{SkipDetails()}");

        public string FailureSummary() =>
            new StringBuilder().AppendLine($"{file}: {Failed} of {Executed} cases failed. First {_failures.Count}:").AppendJoin(Environment.NewLine, _failures).ToString();

        public string SkipSummary() => $"{file}: {Skipped} cases were skipped{SkipDetails()}";

        private string SkipDetails() => _skips.Count == 0 ? "" : " (" + string.Join("; ", _skips.Select(s => $"{s.Value} x {s.Key}")) + ")";
    }
}
