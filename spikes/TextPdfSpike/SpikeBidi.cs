using System.Globalization;

namespace TextPdfSpike;

/// <summary>
/// SPIKE-GRADE implementation of the Unicode Bidirectional Algorithm (UAX #9).
///
/// Implemented: W1-W7 (weak types), N1-N2 (neutrals), I1-I2 (implicit levels), L1 (trailing
/// whitespace), L2 (reordering). This is the real algorithm for text WITHOUT explicit directional
/// controls: it resolves levels from character classes; it never reverses a string.
///
/// NOT implemented (production must): X1-X10 explicit embeddings/overrides/isolates, N0 paired
/// brackets, P2-P3 auto paragraph direction, and the real Bidi_Class table from the Unicode
/// Character Database (the table below is hand-written for the scripts in the test strings).
/// A production implementation must pass BidiTest.txt and BidiCharacterTest.txt.
/// </summary>
public static class SpikeBidi
{
    private enum C { L, R, AL, EN, ES, ET, AN, CS, NSM, BN, B, S, WS, ON }

    /// <summary>Resolved embedding level per UTF-16 code unit.</summary>
    public static int[] ResolveLevels(string text, bool rtlParagraph)
    {
        var n = text.Length;
        var baseLevel = rtlParagraph ? 1 : 0;
        var types = new C[n];
        for (var i = 0; i < n; i++)
        {
            types[i] = Classify(text, i);
        }

        var sos = rtlParagraph ? C.R : C.L; // no explicit levels => one run; sos = eos = paragraph direction

        // W1: NSM takes the type of the previous character.
        for (var i = 0; i < n; i++)
        {
            if (types[i] == C.NSM) types[i] = i == 0 ? sos : types[i - 1];
        }

        // W2: EN after an AL strong becomes AN.
        var lastStrong = sos;
        for (var i = 0; i < n; i++)
        {
            if (types[i] is C.L or C.R or C.AL) lastStrong = types[i];
            else if (types[i] == C.EN && lastStrong == C.AL) types[i] = C.AN;
        }

        // W3: AL -> R.
        for (var i = 0; i < n; i++)
        {
            if (types[i] == C.AL) types[i] = C.R;
        }

        // W4: a single separator between two numbers of the same type joins them.
        for (var i = 1; i < n - 1; i++)
        {
            if (types[i] == C.ES && types[i - 1] == C.EN && types[i + 1] == C.EN) types[i] = C.EN;
            else if (types[i] == C.CS && types[i - 1] == types[i + 1] && (types[i - 1] is C.EN or C.AN)) types[i] = types[i - 1];
        }

        // W5: terminators adjacent to EN become EN.
        for (var i = 0; i < n; i++)
        {
            if (types[i] != C.ET) continue;
            var end = i;
            while (end < n && types[end] == C.ET) end++;
            var touchesEn = (i > 0 && types[i - 1] == C.EN) || (end < n && types[end] == C.EN);
            if (touchesEn) for (var k = i; k < end; k++) types[k] = C.EN;
            i = end - 1;
        }

        // W6: leftover separators/terminators become neutral.
        for (var i = 0; i < n; i++)
        {
            if (types[i] is C.ES or C.ET or C.CS) types[i] = C.ON;
        }

        // W7: EN after an L strong becomes L.
        lastStrong = sos;
        for (var i = 0; i < n; i++)
        {
            if (types[i] is C.L or C.R) lastStrong = types[i];
            else if (types[i] == C.EN && lastStrong == C.L) types[i] = C.L;
        }

        // N1/N2: neutrals take the surrounding direction if both sides agree (numbers count as R), else the embedding direction.
        var embedding = rtlParagraph ? C.R : C.L;
        for (var i = 0; i < n; i++)
        {
            if (!IsNeutral(types[i])) continue;
            var end = i;
            while (end < n && IsNeutral(types[end])) end++;
            var before = i == 0 ? sos : StrongOf(types[i - 1]);
            var after = end == n ? sos : StrongOf(types[end]);
            var resolved = before == after ? before : embedding;
            for (var k = i; k < end; k++) types[k] = resolved;
            i = end - 1;
        }

        // I1/I2: implicit levels.
        var levels = new int[n];
        for (var i = 0; i < n; i++)
        {
            levels[i] = baseLevel % 2 == 0
                ? types[i] switch { C.R => baseLevel + 1, C.AN or C.EN => baseLevel + 2, _ => baseLevel }
                : types[i] switch { C.L or C.EN or C.AN => baseLevel + 1, _ => baseLevel };
        }

        return levels;

        static bool IsNeutral(C c) => c is C.B or C.S or C.WS or C.ON or C.BN;
        static C StrongOf(C c) => c is C.EN or C.AN ? C.R : c;
    }

    /// <summary>
    /// Splits one line into level runs and returns them in VISUAL order (rule L2).
    /// Rule L1 (trailing whitespace takes the paragraph level) is applied first.
    /// </summary>
    public static List<(int Start, int Length, int Level)> VisualRuns(string text, int[] paragraphLevels, int lineStart, int lineLength, bool rtlParagraph)
    {
        var levels = paragraphLevels.AsSpan(lineStart, lineLength).ToArray();
        for (var i = lineLength - 1; i >= 0 && char.IsWhiteSpace(text[lineStart + i]); i--)
        {
            levels[i] = rtlParagraph ? 1 : 0; // L1
        }

        var runs = new List<(int Start, int Length, int Level)>();
        for (var i = 0; i < lineLength;)
        {
            var end = i;
            while (end < lineLength && levels[end] == levels[i]) end++;
            runs.Add((lineStart + i, end - i, levels[i]));
            i = end;
        }

        if (runs.Count == 0) return runs;

        // L2: from the highest level down to the lowest odd level, reverse every contiguous sequence of runs at that level or higher.
        var max = runs.Max(r => r.Level);
        var lowestOdd = runs.Where(r => r.Level % 2 == 1).Select(r => r.Level).DefaultIfEmpty(max + 1).Min();
        for (var level = max; level >= lowestOdd; level--)
        {
            for (var i = 0; i < runs.Count;)
            {
                if (runs[i].Level < level) { i++; continue; }
                var end = i;
                while (end < runs.Count && runs[end].Level >= level) end++;
                runs.Reverse(i, end - i);
                i = end;
            }
        }

        return runs;
    }

    // Code points are written as numbers on purpose (no invisible or look-alike characters in source).
    private static C Classify(string s, int i)
    {
        int ch = s[i];
        if (ch >= 0x30 && ch <= 0x39) return C.EN;                                   // 0-9
        if (ch == 0x2B || ch == 0x2D) return C.ES;                                   // + -
        if (ch == 0x23 || ch == 0x24 || ch == 0x25 || ch == 0xB0 || ch == 0x20AC || ch == 0xA3) return C.ET; // # $ % degree euro pound
        if (ch == 0x2C || ch == 0x2E || ch == 0x3A || ch == 0x2F || ch == 0xA0 || ch == 0x060C) return C.CS; // , . : / nbsp arabic-comma
        if (ch == 0x0A || ch == 0x0D || ch == 0x2029) return C.B;
        if (ch == 0x09) return C.S;
        if (ch == 0x20) return C.WS;
        if ((ch >= 0x0660 && ch <= 0x0669) || ch == 0x066B || ch == 0x066C || (ch >= 0x0600 && ch <= 0x0605)) return C.AN; // Arabic-Indic digits
        if (ch >= 0x06F0 && ch <= 0x06F9) return C.EN;                               // Extended Arabic-Indic digits

        var category = CharUnicodeInfo.GetUnicodeCategory((char)ch);
        if (category is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark) return C.NSM;
        if (category == UnicodeCategory.Format) return C.BN;

        var isLetter = char.IsLetter((char)ch);
        var arabic = (ch >= 0x0600 && ch <= 0x07BF) || (ch >= 0x08A0 && ch <= 0x08FF) || (ch >= 0xFB50 && ch <= 0xFDFF) || (ch >= 0xFE70 && ch <= 0xFEFF);
        if (arabic) return isLetter ? C.AL : C.ON;
        if (ch >= 0x0590 && ch <= 0x05FF) return isLetter ? C.R : C.ON;              // Hebrew

        return isLetter ? C.L : C.ON;
    }
}
