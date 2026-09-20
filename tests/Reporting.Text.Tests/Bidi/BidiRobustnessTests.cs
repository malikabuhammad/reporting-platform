using Reporting.Text.Bidi;

namespace Reporting.Text.Tests.Bidi;

/// <summary>
/// Report text is user data. Whatever it contains - unbalanced controls, lone surrogates, separators anywhere -
/// resolution must not throw and the structural guarantees of the API must hold. Deterministic (fixed seed).
/// </summary>
public class BidiRobustnessTests
{
    // A deliberately nasty alphabet. Numeric on purpose: no invisible characters in source.
    private static readonly int[] Alphabet =
    [
        0x0061, 0x0062,                         // Latin letters (L)
        0x0627, 0x0628,                         // Arabic letters (AL)
        0x05D0,                                 // Hebrew letter (R)
        0x0031, 0x0032, 0x0661,                 // European and Arabic-Indic digits (EN, AN)
        0x002B, 0x002C, 0x002E, 0x0023, 0x0025, // + , . # %  (ES, CS, CS, ET, ET)
        0x0020, 0x0009, 0x000A, 0x000D, 0x2029, // space, tab, LF, CR, PARAGRAPH SEPARATOR (WS, S, B, B, B)
        0x0028, 0x0029, 0x005B, 0x005D, 0x2329, 0x3009, // brackets, including a canonically equivalent pair
        0x0300, 0x064B,                         // combining marks (NSM)
        0x00AD, 0x200B,                         // SOFT HYPHEN, ZERO WIDTH SPACE (BN)
        0x202A, 0x202B, 0x202C, 0x202D, 0x202E, // LRE RLE PDF LRO RLO
        0x2066, 0x2067, 0x2068, 0x2069,         // LRI RLI FSI PDI
        0x200E, 0x200F, 0x061C,                 // LRM, RLM, ALM
        0x10900, 0x1D7D8, 0x1F600, 0xE0001,     // supplementary: R letter, EN digit, emoji (ON), tag (BN)
        0xD800, 0xDC00,                         // lone surrogates
    ];

    [Fact]
    public void Random_hostile_input_never_breaks_the_structural_guarantees()
    {
        var random = new Random(20260920);
        var directions = Enum.GetValues<ParagraphDirection>();

        for (var iteration = 0; iteration < 20_000; iteration++)
        {
            var length = random.Next(0, 40);
            var text = string.Concat(Enumerable.Range(0, length).Select(_ =>
            {
                var codePoint = Alphabet[random.Next(Alphabet.Length)];
                return codePoint is >= 0xD800 and <= 0xDFFF ? ((char)codePoint).ToString() : char.ConvertFromUtf32(codePoint);
            }));
            var direction = directions[random.Next(directions.Length)];

            var result = BidiResolver.Resolve(text, direction);

            Assert.Same(text, result.Text);
            Assert.Equal(text.Length, result.Levels.Length);

            // Paragraphs tile the text exactly.
            var position = 0;
            foreach (var paragraph in result.Paragraphs)
            {
                Assert.Equal(position, paragraph.Start);
                position = paragraph.End;
                if (direction != ParagraphDirection.Auto) Assert.Equal(direction == ParagraphDirection.RightToLeft ? 1 : 0, paragraph.Level);

                // The visual runs of a paragraph (taken as one line) cover it exactly once, and no run splits a surrogate pair.
                var runs = result.GetVisualRuns(paragraph.Start, paragraph.Length);
                Assert.Equal(
                    Enumerable.Range(paragraph.Start, paragraph.Length),
                    runs.SelectMany(r => Enumerable.Range(r.Start, r.Length)).Order());
                foreach (var run in runs)
                {
                    Assert.True(run.Length > 0);
                    Assert.False(run.Start > 0 && char.IsLowSurrogate(text[run.Start]) && char.IsHighSurrogate(text[run.Start - 1]), "a run starts inside a surrogate pair");
                }
            }

            Assert.Equal(text.Length, position);

            for (var i = 0; i < text.Length; i++)
            {
                Assert.InRange(result.Levels[i], 0, BidiResolver.MaxDepth + 1);
                if (i > 0 && char.IsLowSurrogate(text[i]) && char.IsHighSurrogate(text[i - 1])) Assert.Equal(result.Levels[i - 1], result.Levels[i]);
            }
        }
    }

    [Fact]
    public void Resolution_is_deterministic_and_results_are_independent()
    {
        var text = string.Concat(Alphabet.Where(c => c is < 0xD800 or > 0xDFFF).Select(char.ConvertFromUtf32));

        var first = BidiResolver.Resolve(text, ParagraphDirection.Auto);
        var second = BidiResolver.Resolve(text, ParagraphDirection.Auto);

        Assert.True(first.Levels.SequenceEqual(second.Levels));
        Assert.Equal(first.Paragraphs, second.Paragraphs);
    }

    [Fact]
    public void A_large_text_resolves_in_reasonable_time_and_memory()
    {
        // 1,000 invoice-like lines, about 60,000 characters, in ONE paragraph: guards against accidental quadratic behaviour.
        var line = "Invoice INV-2026-00125 - " + char.ConvertFromUtf32(0x0627) + char.ConvertFromUtf32(0x0644) + " (" + char.ConvertFromUtf32(0x0639) + ") - Total 1,250.75 JOD ";
        var text = string.Concat(Enumerable.Repeat(line, 1_000));

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var result = BidiResolver.Resolve(text, ParagraphDirection.RightToLeft);
        stopwatch.Stop();

        Assert.Equal(text.Length, result.Levels.Length);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(2), $"took {stopwatch.Elapsed}");
    }
}
