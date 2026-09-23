using System.Buffers;

namespace Reporting.Text.Bidi;

/// <summary>
/// The outcome of paragraph-level BiDi resolution: one embedding level per position of the (unchanged,
/// logical-order) text. All positions are UTF-16 indices into <see cref="Text"/>; both halves of a surrogate
/// pair always carry the same level.
///
/// The text is NOT reordered here. Visual order only exists per line, and lines only exist after line
/// breaking: call <see cref="GetVisualRuns"/> with each line's logical range. Instances are immutable and
/// safe to share between threads.
/// </summary>
public sealed class BidiResult
{
    private readonly byte[] _levels;
    private readonly byte[] _classes; // original Bidi_Class per position: rule L1 is defined on original types
    private readonly BidiParagraph[] _paragraphs;
    private readonly int[] _levelRunStarts; // every index where a level run begins, in order, then Text.Length

    internal BidiResult(string text, byte[] levels, byte[] classes, BidiParagraph[] paragraphs)
    {
        Text = text;
        _levels = levels;
        _classes = classes;
        _paragraphs = paragraphs;

        // Level runs (UAX #9 BD7) never cross a paragraph boundary; both halves of a surrogate pair share a level, so
        // no run boundary falls inside one.
        var starts = new List<int>();
        var paragraph = 0;
        for (var i = 0; i < levels.Length; i++)
        {
            while (paragraph + 1 < paragraphs.Length && paragraphs[paragraph + 1].Start <= i) paragraph++;
            if (i == 0 || i == paragraphs[paragraph].Start || levels[i] != levels[i - 1]) starts.Add(i);
        }

        starts.Add(text.Length);
        _levelRunStarts = [.. starts];
    }

    /// <summary>The text that was resolved, in logical order, exactly as it was passed in.</summary>
    public string Text { get; }

    /// <summary>
    /// Resolved embedding level per UTF-16 position, after rules P1-I2 and the line-independent part of L1.
    /// Even = left-to-right, odd = right-to-left. Characters that UAX #9 "removes" (rule X9: embedding and
    /// override controls, PDF, BN) keep a position and carry the level of the character before them.
    /// A line's final levels can differ at its end (trailing whitespace): see <see cref="GetLineLevels"/>.
    /// </summary>
    public ReadOnlySpan<byte> Levels => _levels;

    /// <summary>The paragraphs of the text, in order. Never empty: an empty text is one empty paragraph.</summary>
    public IReadOnlyList<BidiParagraph> Paragraphs => _paragraphs;

    /// <summary>The paragraph containing <paramref name="index"/> (the end of the text belongs to the last paragraph).</summary>
    public BidiParagraph GetParagraphAt(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(index, Text.Length);

        int low = 0, high = _paragraphs.Length - 1;
        while (low < high)
        {
            var middle = (low + high + 1) >>> 1;
            if (_paragraphs[middle].Start <= index) low = middle;
            else high = middle - 1;
        }

        return _paragraphs[low];
    }

    /// <summary>
    /// The final levels of one line (UAX #9 rule L1 completed): as <see cref="Levels"/>, except that whitespace
    /// and isolate formatting characters at the END OF THE LINE return to the paragraph level, so that trailing
    /// spaces sit at the line's end instead of in the middle of it.
    /// </summary>
    /// <param name="lineStart">Logical start of the line (UTF-16 index).</param>
    /// <param name="lineLength">Length of the line. The line must not extend beyond the paragraph it starts in.</param>
    /// <param name="destination">Receives <paramref name="lineLength"/> levels.</param>
    public void GetLineLevels(int lineStart, int lineLength, Span<byte> destination)
    {
        var paragraph = ValidateLine(lineStart, lineLength);
        if (destination.Length < lineLength) throw new ArgumentException("The destination is shorter than the line.", nameof(destination));

        _levels.AsSpan(lineStart, lineLength).CopyTo(destination);
        var trailing = GetTrailingWhitespaceStart(lineStart, lineLength);
        destination[(trailing - lineStart)..lineLength].Fill(paragraph.Level);
    }

    /// <summary>
    /// Where the line's TRAILING WHITESPACE starts, in the sense of UAX #9 rule L1: the absolute index of the first of
    /// the whitespace, isolate formatting and X9-removed characters (and separators) at the end of the line, which
    /// return to the paragraph level and therefore sit together at the paragraph's end edge of the line. The line's end
    /// (<paramref name="lineStart"/> + <paramref name="lineLength"/>) when there is none; the line's start when the
    /// whole line is such characters. The rule is the one <see cref="GetLineLevels"/> applies - one definition.
    /// </summary>
    public int GetTrailingWhitespaceStart(int lineStart, int lineLength)
    {
        ValidateLine(lineStart, lineLength);
        var i = lineStart + lineLength;
        while (i > lineStart && IsResetByL1((BidiClass)_classes[i - 1])) i--;
        return i;
    }

    /// <summary>
    /// The LEVEL RUN (UAX #9 BD7) containing <paramref name="index"/>: the contiguous LOGICAL source range, within its
    /// paragraph, whose characters have the same resolved embedding level in <see cref="Levels"/> - the paragraph's
    /// levels, before any line exists. This is the unit UAX #9 section 3.5 limits shaping to ("shaping … is limited to
    /// characters within the same level run"), which is why layout bounds a shaper's context by it.
    ///
    /// NOT a visual run. The result is a <see cref="BidiRun"/> value because that type is exactly "a logical range with
    /// one level", but it is not one of <see cref="GetVisualRuns"/>'s runs: those belong to a LINE (cut at its edges,
    /// with rule L1's line levels for trailing whitespace) and come in VISUAL order; a level run belongs to the
    /// paragraph and ignores lines. Absolute UTF-16 indices; boundaries are computed once, a lookup is O(log n).
    /// </summary>
    public BidiRun GetLevelRun(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Text.Length);

        int low = 0, high = _levelRunStarts.Length - 2; // the last entry is the end of the text
        while (low < high)
        {
            var middle = (low + high + 1) >>> 1;
            if (_levelRunStarts[middle] <= index) low = middle;
            else high = middle - 1;
        }

        var start = _levelRunStarts[low];
        return new BidiRun(start, _levelRunStarts[low + 1] - start, _levels[start]);
    }

    /// <summary>
    /// The directional runs of one line in VISUAL order, left to right (UAX #9 rules L1 and L2).
    /// Each run is a logical range of <see cref="Text"/> with a single level; the characters inside a run are
    /// not reordered. Shape each run on its own, in the direction given by <see cref="BidiRun.IsRightToLeft"/>,
    /// and place the shaped runs from left to right in the order returned.
    /// </summary>
    /// <param name="lineStart">Logical start of the line (UTF-16 index).</param>
    /// <param name="lineLength">Length of the line. The line must not extend beyond the paragraph it starts in.</param>
    public IReadOnlyList<BidiRun> GetVisualRuns(int lineStart, int lineLength)
    {
        ValidateLine(lineStart, lineLength);
        if (lineLength == 0) return [];

        byte[]? rented = null;
        Span<byte> levels = lineLength <= 512 ? stackalloc byte[lineLength] : (rented = ArrayPool<byte>.Shared.Rent(lineLength)).AsSpan(0, lineLength);
        try
        {
            GetLineLevels(lineStart, lineLength, levels);

            var runs = new List<BidiRun>();
            byte highest = 0;
            byte lowestOdd = byte.MaxValue;
            for (var i = 0; i < lineLength;)
            {
                var level = levels[i];
                var end = i + 1;
                while (end < lineLength && levels[end] == level) end++;
                runs.Add(new BidiRun(lineStart + i, end - i, level));
                if (level > highest) highest = level;
                if ((level & 1) != 0 && level < lowestOdd) lowestOdd = level;
                i = end;
            }

            // L2: from the highest level down to the lowest odd level, reverse every contiguous sequence of runs
            // at that level or higher. Runs are reversed as units; the text inside a run is never touched.
            for (int level = highest; level >= lowestOdd; level--)
            {
                for (var i = 0; i < runs.Count;)
                {
                    if (runs[i].Level < level) { i++; continue; }
                    var end = i + 1;
                    while (end < runs.Count && runs[end].Level >= level) end++;
                    runs.Reverse(i, end - i);
                    i = end;
                }
            }

            return runs;
        }
        finally
        {
            if (rented is not null) ArrayPool<byte>.Shared.Return(rented);
        }
    }

    /// <summary>
    /// L1: the characters that fall back to the paragraph level at the end of a line or before a separator.
    /// Characters removed by X9 are treated like whitespace here (UAX #9 section 5.2).
    /// </summary>
    internal static bool IsResetByL1(BidiClass c) => c is
        BidiClass.WS or BidiClass.S or BidiClass.B
        or BidiClass.FSI or BidiClass.LRI or BidiClass.RLI or BidiClass.PDI
        or BidiClass.LRE or BidiClass.RLE or BidiClass.LRO or BidiClass.RLO or BidiClass.PDF or BidiClass.BN;

    /// <summary>Test support: was the character at this position removed by rule X9 (shown as 'x' in the conformance files)?</summary>
    internal bool IsRemovedByX9(int index) => (BidiClass)_classes[index] is
        BidiClass.LRE or BidiClass.RLE or BidiClass.LRO or BidiClass.RLO or BidiClass.PDF or BidiClass.BN;

    private BidiParagraph ValidateLine(int lineStart, int lineLength)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(lineStart);
        ArgumentOutOfRangeException.ThrowIfNegative(lineLength);
        if (lineLength > Text.Length - lineStart) throw new ArgumentOutOfRangeException(nameof(lineLength), "The line extends beyond the text.");

        var paragraph = GetParagraphAt(lineStart);
        if (lineStart + lineLength > paragraph.End)
        {
            throw new ArgumentException(
                $"The line [{lineStart}, {lineStart + lineLength}) crosses the end of its paragraph at {paragraph.End}. A line never spans paragraphs.",
                nameof(lineLength));
        }

        return paragraph;
    }
}
