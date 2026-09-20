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

    internal BidiResult(string text, byte[] levels, byte[] classes, BidiParagraph[] paragraphs)
    {
        Text = text;
        _levels = levels;
        _classes = classes;
        _paragraphs = paragraphs;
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
        for (var i = lineLength - 1; i >= 0 && IsResetByL1((BidiClass)_classes[lineStart + i]); i--)
        {
            destination[i] = paragraph.Level;
        }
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
