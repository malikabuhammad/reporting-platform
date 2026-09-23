using System.Globalization;
using System.Text;
using Reporting.Text.LineBreaking;
using Xunit.Abstractions;

namespace Reporting.Text.Tests.LineBreaking;

/// <summary>
/// Runs EVERY case of the official LineBreakTest.txt through the public API. Nothing is sampled and nothing is skipped
/// silently: the test prints how many cases ran, failed and were skipped (with the reason), and fails if the file did
/// not yield the expected order of magnitude of cases - so a parser that quietly reads nothing cannot pass.
///
/// The file describes the DEFAULT rules (its header: "Default Line_Break Test"), which is exactly what the resolver
/// implements; it marks every boundary with ÷ (a break opportunity, allowed or mandatory) or × (no break).
/// </summary>
public class LineBreakConformanceTests(ITestOutputHelper output)
{
    private static string DataFile(string name) =>
        Path.Combine(AppContext.BaseDirectory, "unicode", LineBreakResolver.UnicodeVersion, name);

    [Fact]
    public void LineBreakTest_txt_all_cases_pass()
    {
        var executed = 0;
        var failed = 0;
        var kindFailures = 0;
        var conditionalChecked = 0;
        var failures = new List<string>();
        var skips = new Dictionary<string, int>();
        var lineNumber = 0;

        foreach (var rawLine in File.ReadLines(DataFile("LineBreakTest.txt")))
        {
            lineNumber++;
            var line = rawLine.Split('#')[0].Trim();
            if (line.Length == 0) continue;

            var tokens = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length % 2 == 0 || tokens[0] != "×" || tokens[^1] != "÷" || tokens.Where((_, i) => i % 2 == 1).Any(t => !IsHex(t)))
            {
                skips["malformed line"] = skips.GetValueOrDefault("malformed line") + 1;
                continue;
            }

            executed++;

            // × cp × cp ÷ ...: token 0 is sot (always ×), token 2j + 2 is the boundary after code point j.
            var codePoints = tokens.Where((_, i) => i % 2 == 1).Select(t => int.Parse(t, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture)).ToArray();
            var expected = tokens.Where((_, i) => i % 2 == 0).Skip(1).Select(t => t == "÷").ToArray();

            var builder = new StringBuilder();
            var boundaryAfter = new int[codePoints.Length];
            for (var j = 0; j < codePoints.Length; j++)
            {
                builder.Append(char.ConvertFromUtf32(codePoints[j]));
                boundaryAfter[j] = builder.Length;
            }

            var text = builder.ToString();
            var result = LineBreakResolver.Resolve(text);

            var actual = boundaryAfter.Select(result.IsBreakOpportunity).ToArray();
            if (!actual.SequenceEqual(expected))
            {
                failed++;
                if (failures.Count < 25) failures.Add($"line {lineNumber}: {rawLine.Split('#')[0].Trim()}  got  {Describe(codePoints, actual)}");
            }

            // The kind of each opportunity, checked independently of the resolver: an opportunity inside the text is
            // ConditionalHyphen exactly when the element before it is a SOFT HYPHEN (walking back over the marks and
            // joiners that LB9 attaches), and the end of the text is always Mandatory.
            foreach (var opportunity in result.Opportunities)
            {
                var j = Array.IndexOf(boundaryAfter, opportunity.Index);
                var afterSoftHyphen = opportunity.Index < text.Length && ElementBase(codePoints, j) == 0x00AD;
                if (afterSoftHyphen) conditionalChecked++;
                if ((opportunity.Kind == LineBreakKind.ConditionalHyphen) != afterSoftHyphen)
                {
                    kindFailures++;
                    if (failures.Count < 25) failures.Add($"line {lineNumber}: {rawLine.Split('#')[0].Trim()}  kind {opportunity.Kind} at {opportunity.Index}");
                }
            }
        }

        output.WriteLine($"LineBreakTest.txt (Unicode {LineBreakResolver.UnicodeVersion}): executed {executed}, passed {executed - failed}, failed {failed}, skipped {skips.Values.Sum()}"
            + (skips.Count == 0 ? "" : " (" + string.Join("; ", skips.Select(s => $"{s.Value} x {s.Key}")) + ")")
            + $"; {conditionalChecked} breaks after a soft hyphen checked as ConditionalHyphen, {kindFailures} kind failures");

        Assert.True(executed > 19_000, $"Only {executed} cases were executed; the file should contain far more. Is the parser broken?");
        Assert.True(conditionalChecked > 50, $"Only {conditionalChecked} breaks after a soft hyphen were checked; the Unicode 18 file has 65.");
        Assert.True(failed == 0 && kindFailures == 0, $"LineBreakTest.txt: {failed} of {executed} cases failed, {kindFailures} kinds were wrong. First {failures.Count}:{Environment.NewLine}{string.Join(Environment.NewLine, failures)}");
        Assert.True(skips.Count == 0, $"{skips.Values.Sum()} lines were skipped: {string.Join("; ", skips.Select(s => $"{s.Value} x {s.Key}"))}");
    }

    /// <summary>
    /// The base of the element that ends with code point <paramref name="j"/>: walk back over code points that LB1 makes
    /// CM (CM, and SA with General_Category Mn/Mc) or that are ZWJ. When the walk lands on BK, CR, LF, NL, SP or ZW the
    /// marks did not attach (LB10), but then the base is not a soft hyphen either, which is all this check needs.
    /// </summary>
    private static int ElementBase(int[] codePoints, int j)
    {
        while (j > 0 && AttachesToPrevious(codePoints[j])) j--;
        return codePoints[j];

        static bool AttachesToPrevious(int codePoint) => UnicodeLineBreakData.GetClass(codePoint) switch
        {
            LineBreakClass.CM or LineBreakClass.ZWJ => true,
            LineBreakClass.SA => (UnicodeLineBreakData.GetFlags(codePoint) & UnicodeLineBreakData.Mark) != 0,
            _ => false,
        };
    }

    private static bool IsHex(string token) => token.Length is >= 4 and <= 6 && token.All(char.IsAsciiHexDigit);

    private static string Describe(int[] codePoints, bool[] breaks)
    {
        var sb = new StringBuilder("×");
        for (var j = 0; j < codePoints.Length; j++)
        {
            sb.Append(' ').Append(codePoints[j].ToString("X4", CultureInfo.InvariantCulture)).Append(' ').Append(breaks[j] ? '÷' : '×');
        }

        return sb.ToString();
    }
}
