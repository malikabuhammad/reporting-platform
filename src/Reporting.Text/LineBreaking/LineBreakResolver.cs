using System.Collections.Immutable;
using static Reporting.Text.LineBreaking.LineBreakClass;

namespace Reporting.Text.LineBreaking;

/// <summary>
/// The Unicode Line Breaking Algorithm (UAX #14, Unicode 18.0.0): where a line MAY end and where it MUST end. It answers
/// that one question, for logical text, from pinned Unicode data. It knows nothing about fonts, widths, points or
/// pages: which of the allowed breaks a line actually uses is the layout engine's decision (Reporting.Layout).
///
/// The text is never reordered, reversed, trimmed or copied; the result addresses it with absolute UTF-16 indices,
/// and no boundary ever falls inside a surrogate pair (the algorithm works on code points). BiDi is not involved:
/// line breaking happens in logical order; BiDi resolves each chosen line afterwards.
///
/// The rules are implemented one by one, in the order and with the numbering of the specification, so that the code
/// can be read next to it (<see cref="Analysis.Decide"/>). They are the DEFAULT rules: no tailoring, no locale, no
/// dictionary segmentation (South East Asian scripts break as the default classes say: not inside a word), no
/// hyphenation, no emergency breaking. The official LineBreakTest.txt is the acceptance authority. A break after a
/// SOFT HYPHEN is reported as <see cref="LineBreakKind.ConditionalHyphen"/>: legal like any allowed break, but its
/// presentation, if it is taken, is not this algorithm's to decide.
///
/// Static and stateless: safe to call from any thread.
/// </summary>
public static class LineBreakResolver
{
    /// <summary>The version of the Unicode Character Database the compiled-in property tables come from.</summary>
    public static string UnicodeVersion => UnicodeLineBreakData.UnicodeVersion;

    /// <summary>Resolves the whole string: its start is sot and its end is eot.</summary>
    public static LineBreakResult Resolve(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Resolve(text, 0, text.Length);
    }

    /// <summary>
    /// Resolves the range [<paramref name="start"/>, <paramref name="start"/> + <paramref name="length"/>) as if it were the
    /// whole text: its start is sot (never a break, LB2) and its end is eot (always a break, LB3). Characters outside the
    /// range are not looked at. Indices in the result are absolute, into <paramref name="text"/>.
    /// </summary>
    public static LineBreakResult Resolve(string text, int start, int length)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        if (length > text.Length - start) throw new ArgumentOutOfRangeException(nameof(length), "The range extends beyond the text.");
        if (SplitsSurrogatePair(text, start) || SplitsSurrogatePair(text, start + length))
        {
            throw new ArgumentException("The range starts or ends in the middle of a surrogate pair.", nameof(start));
        }

        return new Analysis(text, start, length).Run();
    }

    private static bool SplitsSurrogatePair(string text, int index) =>
        index > 0 && index < text.Length && char.IsLowSurrogate(text[index]) && char.IsHighSurrogate(text[index - 1]);

    private enum Decision : byte
    {
        Prohibited, // ×
        Allowed,    // ÷
        Mandatory,  // !
    }

    // =============================================================================================
    // One resolution. The working arrays are indexed by CODE POINT (a supplementary-plane character is one
    // character to the algorithm), and the result is expressed in UTF-16 indices at the end.
    //
    // Rules LB9 and LB10 are applied first, structurally: the code points are grouped into ELEMENTS - a base
    // character with the combining marks and joiners that attach to it (LB9) - and an unattached mark becomes an
    // AL element with the properties of U+0041 (LB10). Every later rule then looks at elements, exactly as the
    // specification says ("in subsequent rules, any CM or ZWJ characters affected by this rule are ignored").
    // Rules LB4-LB8a, which come before LB9, look at the code points themselves.
    // =============================================================================================
    private sealed class Analysis
    {
        private const int DottedCircle = 0x25CC; // the [◌] of rule LB28a

        // Not a rule: the legality of a break after SHY is decided by the rules like any other (it is HH). The result
        // only REPORTS that such a break is conditional (LineBreakKind.ConditionalHyphen), because taking it may need a
        // visible presentation that is outside this algorithm (UAX #14 section 5.4). The end of the text (LB3) is
        // mandatory, not conditional: nothing was broken there.
        private const int SoftHyphen = 0x00AD;

        private readonly string _text;
        private readonly int _start;
        private readonly int _end;

        // per code point of the range
        private int[] _offsets = [];  // UTF-16 index of each code point; one more entry: the end
        private byte[] _raw = [];     // Line_Break after LB1 (AI, SG, XX -> AL; SA -> CM or AL; CJ -> NS; CB unchanged)
        private byte[] _flags = [];
        private int _codePoints;

        // per element (LB9 / LB10)
        private int[] _base = [];       // code point index of the element's base character
        private byte[] _cls = [];       // its class
        private byte[] _eflags = [];    // its flags (0 for an LB10 orphan: U+0041 is not East Asian, not pictographic, not Pi/Pf)
        private byte[] _lastRaw = [];   // Line_Break of the LAST code point of the element (LB8a looks at it)
        private bool[] _dotted = [];    // the base is U+25CC DOTTED CIRCLE
        private int _count;

        // precomputed context, so that no rule walks the text again
        private bool[] _numberChain = []; // the element ends a "NU (SY | IS)*" sequence               (LB25)
        private int[] _regionalRun = [];  // number of consecutive RI elements ending here, 0 if not RI (LB30a)
        private int[] _beforeSpaces = []; // for an SP element: the element before its run of spaces, -1 for sot (LB8, LB14-LB17)

        public Analysis(string text, int start, int length)
        {
            _text = text;
            _start = start;
            _end = start + length;
        }

        public LineBreakResult Run()
        {
            CollectCodePoints();
            BuildElements();
            Precompute();

            var kinds = new byte[_end - _start + 1];
            var opportunities = ImmutableArray.CreateBuilder<LineBreakOpportunity>();
            for (var e = 1; e < _count; e++)
            {
                var decision = Decide(e);
                if (decision == Decision.Prohibited) continue;

                var index = _offsets[_base[e]];
                var kind = decision == Decision.Mandatory ? LineBreakKind.Mandatory
                    : CodePointAt(_base[e - 1]) == SoftHyphen ? LineBreakKind.ConditionalHyphen
                    : LineBreakKind.Allowed;
                kinds[index - _start] = (byte)(kind == LineBreakKind.Mandatory ? 2 : 1);
                opportunities.Add(new LineBreakOpportunity(index, kind, kind == LineBreakKind.Mandatory ? HardBreakLengthBefore(_base[e]) : 0));
            }

            // LB3: always break at the end of text.
            kinds[_end - _start] = 2;
            opportunities.Add(new LineBreakOpportunity(_end, LineBreakKind.Mandatory, HardBreakLengthBefore(_codePoints)));

            return new LineBreakResult(_text, _start, _end - _start, kinds, opportunities.DrainToImmutable());
        }

        // ------------------------------------------------------------------------------------------ LB1
        // LB1 names AI, CB, CJ, SA, SG and XX as classes to resolve "depending on criteria outside the scope of this
        // algorithm". There are no such criteria here (no locale, no dictionary, no object queries), so the default
        // resolution table of the standard applies, and only it:
        //     AI, SG, XX (any General_Category) -> AL
        //     SA with General_Category Mn or Mc -> CM          (Thai, Lao, Khmer, Myanmar... marks stay with their base)
        //     SA, any other General_Category    -> AL          (so a word in those scripts has no break inside: no dictionary)
        //     CJ (any General_Category)         -> NS          (not ID: no Japanese "loose" tailoring)
        // CB has no row in that table: it stays CB, and rule LB20 breaks before and after it.
        private void CollectCodePoints()
        {
            var count = 0;
            for (var i = _start; i < _end; i += IsPairAt(i) ? 2 : 1) count++;

            _codePoints = count;
            _offsets = new int[count + 1];
            _raw = new byte[count];
            _flags = new byte[count];

            for (int i = _start, k = 0; k < count; k++)
            {
                _offsets[k] = i;
                int codePoint;
                if (IsPairAt(i)) { codePoint = char.ConvertToUtf32(_text[i], _text[i + 1]); i += 2; }
                else codePoint = _text[i++]; // a lone surrogate is classified as the code point it is (SG -> AL)

                var flags = UnicodeLineBreakData.GetFlags(codePoint);
                var cls = UnicodeLineBreakData.GetClass(codePoint);
                _raw[k] = (byte)(cls switch
                {
                    AI or SG or XX => AL,
                    SA => (flags & UnicodeLineBreakData.Mark) != 0 ? CM : AL,
                    CJ => NS,
                    _ => cls,
                });
                _flags[k] = flags;
            }

            _offsets[count] = _end;
        }

        private bool IsPairAt(int i) => char.IsHighSurrogate(_text[i]) && i + 1 < _end && char.IsLowSurrogate(_text[i + 1]);

        // ------------------------------------------------------------------------------------------ LB9, LB10
        private void BuildElements()
        {
            _base = new int[_codePoints];
            _cls = new byte[_codePoints];
            _eflags = new byte[_codePoints];
            _lastRaw = new byte[_codePoints];
            _dotted = new bool[_codePoints];
            _count = 0;

            for (var k = 0; k < _codePoints; k++)
            {
                var raw = (LineBreakClass)_raw[k];
                if (raw is CM or ZWJ)
                {
                    // LB9: X (CM | ZWJ)* is treated as X, unless X is BK, CR, LF, NL, SP or ZW (or there is no X).
                    if (_count > 0 && (LineBreakClass)_cls[_count - 1] is not (BK or CR or LF or NL or SP or ZW))
                    {
                        _lastRaw[_count - 1] = (byte)raw;
                        continue;
                    }

                    // LB10: a remaining CM or ZWJ is AL with the properties of U+0041.
                    _base[_count] = k;
                    _cls[_count] = (byte)AL;
                    _eflags[_count] = 0;
                    _lastRaw[_count] = (byte)raw;
                    _dotted[_count] = false;
                    _count++;
                    continue;
                }

                _base[_count] = k;
                _cls[_count] = (byte)raw;
                _eflags[_count] = _flags[k];
                _lastRaw[_count] = (byte)raw;
                _dotted[_count] = CodePointAt(k) == DottedCircle;
                _count++;
            }
        }

        private int CodePointAt(int k)
        {
            var i = _offsets[k];
            return IsPairAt(i) ? char.ConvertToUtf32(_text[i], _text[i + 1]) : _text[i];
        }

        private void Precompute()
        {
            _numberChain = new bool[_count];
            _regionalRun = new int[_count];
            _beforeSpaces = new int[_count];
            for (var e = 0; e < _count; e++)
            {
                var c = (LineBreakClass)_cls[e];
                _numberChain[e] = c == NU || (c is SY or IS && e > 0 && _numberChain[e - 1]);
                _regionalRun[e] = c == RI ? (e > 0 ? _regionalRun[e - 1] : 0) + 1 : 0;
                _beforeSpaces[e] = c == SP ? (e > 0 && (LineBreakClass)_cls[e - 1] == SP ? _beforeSpaces[e - 1] : e - 1) : e;
            }
        }

        /// <summary>The element before the spaces that end at <paramref name="e"/> (itself when it is not a space); -1 for sot.</summary>
        private int BeforeSpaces(int e) => _beforeSpaces[e];

        private LineBreakClass ClassBeforeSpaces(int e)
        {
            var q = _beforeSpaces[e];
            return q < 0 ? SP : (LineBreakClass)_cls[q]; // sot: nothing matches, SP is as good as any class that no rule asks for here
        }

        private bool EastAsian(int e) => (_eflags[e] & UnicodeLineBreakData.EastAsian) != 0;

        private bool InitialPunctuation(int e) => (_eflags[e] & UnicodeLineBreakData.InitialPunctuation) != 0;

        private bool FinalPunctuation(int e) => (_eflags[e] & UnicodeLineBreakData.FinalPunctuation) != 0;

        private bool PictographicUnassigned(int e) =>
            (_eflags[e] & (UnicodeLineBreakData.ExtendedPictographic | UnicodeLineBreakData.Unassigned)) == (UnicodeLineBreakData.ExtendedPictographic | UnicodeLineBreakData.Unassigned);

        /// <summary>Length in UTF-16 code units of the hard break (BK, CR, LF, NL, or CR LF) ending before code point <paramref name="k"/>; 0 if none.</summary>
        private int HardBreakLengthBefore(int k)
        {
            if (k == 0) return 0;
            var last = (LineBreakClass)_raw[k - 1];
            if (last == LF) return k >= 2 && (LineBreakClass)_raw[k - 2] == CR ? 2 : 1;
            return last is BK or CR or NL ? 1 : 0;
        }

        // ------------------------------------------------------------------------------------------ LB2 .. LB31
        /// <summary>
        /// The break decision for the boundary BEFORE element <paramref name="e"/> (1 &lt;= e &lt; count): the rules in
        /// order; the first rule whose left-hand side matches decides. LB2 (sot) and LB3 (eot) are handled by the caller.
        /// </summary>
        public Decision Decide(int e)
        {
            var p = e - 1;
            var lastRaw = (LineBreakClass)_lastRaw[p];      // the code point just before the boundary
            var nextRaw = (LineBreakClass)_raw[_base[e]];   // the code point just after it (an element base)

            // LB4  Always break after hard line breaks.
            if (lastRaw == BK) return Decision.Mandatory;

            // LB5  Treat CR followed by LF, as well as CR, LF, and NL as hard line breaks.
            if (lastRaw == CR && nextRaw == LF) return Decision.Prohibited;
            if (lastRaw is CR or LF or NL) return Decision.Mandatory;

            // LB6  Do not break before hard line breaks.
            if (nextRaw is BK or CR or LF or NL) return Decision.Prohibited;

            // LB7  Do not break before spaces or zero width space.
            if (nextRaw is SP or ZW) return Decision.Prohibited;

            // LB8  Break before any character following a zero-width space, even if one or more spaces intervene.
            if (ClassBeforeSpaces(p) == ZW) return Decision.Allowed;

            // LB8a Do not break after a zero width joiner.
            if (lastRaw == ZWJ) return Decision.Prohibited;

            // LB9, LB10: already applied - P and N are elements.
            var P = (LineBreakClass)_cls[p];
            var N = (LineBreakClass)_cls[e];
            var beforeP = p - 1;   // -1 = sot
            var afterN = e + 1;    // == _count: eot

            // LB11 Do not break before or after Word joiner and related characters.
            if (N == WJ || P == WJ) return Decision.Prohibited;

            // LB12 Do not break after NBSP and related characters.
            if (P == GL) return Decision.Prohibited;

            // LB12a Do not break before NBSP and related characters, except after spaces and hyphens.
            if (N == GL && P is not (SP or HY or HH)) return Decision.Prohibited;

            // LB13 Do not break before ‘]’ or ‘!’ or ‘/’, even after spaces.
            if (N is CL or CP or EX or SY) return Decision.Prohibited;

            // LB14 Do not break after ‘[’, even after spaces.
            if (ClassBeforeSpaces(p) == OP) return Decision.Prohibited;

            // LB15a Do not break after an unresolved initial punctuation that lies at the start of the line, after a
            //       space, after opening punctuation, or after an unresolved quotation mark, even after spaces.
            {
                var q = BeforeSpaces(p);
                if (q >= 0 && (LineBreakClass)_cls[q] == QU && InitialPunctuation(q))
                {
                    var r = q - 1;
                    if (r < 0 || (LineBreakClass)_cls[r] is BK or CR or LF or NL or OP or QU or GL or SP or ZW) return Decision.Prohibited;
                }
            }

            // LB15b Do not break before an unresolved final punctuation that lies at the end of the line, before a space,
            //       before a prohibited break, or before an unresolved quotation mark, even after spaces.
            if (N == QU && FinalPunctuation(e)
                && (afterN >= _count || (LineBreakClass)_cls[afterN] is SP or GL or WJ or CL or QU or CP or EX or IS or SY or BK or CR or LF or NL or ZW))
            {
                return Decision.Prohibited;
            }

            // LB15c Break before a decimal mark that follows a space, for instance, in ‘subtract .5’.
            if (P == SP && N == IS && afterN < _count && (LineBreakClass)_cls[afterN] == NU) return Decision.Allowed;

            // LB15d Otherwise, do not break before ‘;’, ‘,’, or ‘.’, even after spaces.
            if (N == IS) return Decision.Prohibited;

            // LB16 Do not break between closing punctuation and a nonstarter, even with intervening spaces.
            if (N == NS && ClassBeforeSpaces(p) is CL or CP) return Decision.Prohibited;

            // LB17 Do not break within ‘——’, even with intervening spaces.
            if (N == B2 && ClassBeforeSpaces(p) == B2) return Decision.Prohibited;

            // LB18 Break after spaces.
            if (P == SP) return Decision.Allowed;

            // LB19 Do not break before non-initial unresolved quotation marks, nor after non-final ones.
            if (N == QU && !InitialPunctuation(e)) return Decision.Prohibited;
            if (P == QU && !FinalPunctuation(p)) return Decision.Prohibited;

            // LB19a Unless surrounded by East Asian characters, do not break either side of any unresolved quotation marks.
            if (N == QU && !EastAsian(p)) return Decision.Prohibited;
            if (N == QU && (afterN >= _count || !EastAsian(afterN))) return Decision.Prohibited;
            if (P == QU && !EastAsian(e)) return Decision.Prohibited;
            if (P == QU && (beforeP < 0 || !EastAsian(beforeP))) return Decision.Prohibited;

            // LB20 Break before and after unresolved CB.
            if (N == CB || P == CB) return Decision.Allowed;

            // LB20a Do not break after a word-initial hyphen.
            if (P is HY or HH && N is AL or HL
                && (beforeP < 0 || (LineBreakClass)_cls[beforeP] is BK or CR or LF or NL or SP or ZW or CB or GL))
            {
                return Decision.Prohibited;
            }

            // LB21 Do not break before hyphen-minus, other hyphens, fixed-width spaces, small kana, and other
            //      non-starters, or after acute accents.
            if (N is BA or HH or HY or NS) return Decision.Prohibited;
            if (P == BB) return Decision.Prohibited;

            // LB21a Do not break after the hyphen in Hebrew + Hyphen + non-Hebrew.
            if (P is HY or HH && beforeP >= 0 && (LineBreakClass)_cls[beforeP] == HL && N != HL) return Decision.Prohibited;

            // LB21b Do not break between Solidus and Hebrew letters.
            if (P == SY && N == HL) return Decision.Prohibited;

            // LB22 Do not break before ellipses.
            if (N == IN) return Decision.Prohibited;

            // LB23 Do not break between digits and letters.
            if (P is AL or HL && N == NU) return Decision.Prohibited;
            if (P == NU && N is AL or HL) return Decision.Prohibited;

            // LB23a Do not break between numeric prefixes and ideographs, or between ideographs and numeric postfixes.
            if (P == PR && N is ID or EB or EM) return Decision.Prohibited;
            if (P is ID or EB or EM && N == PO) return Decision.Prohibited;

            // LB24 Do not break between numeric prefix/postfix and letters, or between letters and prefix/postfix.
            if (P is PR or PO && N is AL or HL) return Decision.Prohibited;
            if (P is AL or HL && N is PR or PO) return Decision.Prohibited;

            // LB25 Do not break numbers.
            if (N is PO or PR)
            {
                if (P is CL or CP && beforeP >= 0 && _numberChain[beforeP]) return Decision.Prohibited; // NU (SY | IS)* (CL | CP) × (PO | PR)
                if (_numberChain[p]) return Decision.Prohibited;                                        // NU (SY | IS)* × (PO | PR)
            }

            if (P is PO or PR)
            {
                if (N == OP && afterN < _count && (LineBreakClass)_cls[afterN] == NU) return Decision.Prohibited;                                    // (PO | PR) × OP NU
                if (N == OP && afterN + 1 < _count && (LineBreakClass)_cls[afterN] == IS && (LineBreakClass)_cls[afterN + 1] == NU) return Decision.Prohibited; // (PO | PR) × OP IS NU
                if (N == NU) return Decision.Prohibited;                                                                                             // (PO | PR) × NU
            }

            if (P is HY or IS && N == NU) return Decision.Prohibited; // HY × NU, IS × NU
            if (N == NU && _numberChain[p]) return Decision.Prohibited; // NU (SY | IS)* × NU

            // LB26 Do not break a Korean syllable.
            if (P == JL && N is JL or JV or H2 or H3) return Decision.Prohibited;
            if (P is JV or H2 && N is JV or JT) return Decision.Prohibited;
            if (P is JT or H3 && N == JT) return Decision.Prohibited;

            // LB27 Treat a Korean Syllable Block the same as ID.
            if (P is JL or JV or JT or H2 or H3 && N == PO) return Decision.Prohibited;
            if (P == PR && N is JL or JV or JT or H2 or H3) return Decision.Prohibited;

            // LB28 Do not break between alphabetics (“at”).
            if (P is AL or HL && N is AL or HL) return Decision.Prohibited;

            // LB28a Do not break inside the orthographic syllables of Brahmic scripts.
            var pIsAksara = P is AK or AS || _dotted[p];
            var nIsAksara = N is AK or AS || _dotted[e];
            if (P == AP && nIsAksara) return Decision.Prohibited;                                                                            // AP × (AK | ◌ | AS)
            if (pIsAksara && N is VF or VI) return Decision.Prohibited;                                                                       // (AK | ◌ | AS) × (VF | VI)
            if (P == VI && beforeP >= 0 && ((LineBreakClass)_cls[beforeP] is AK or AS || _dotted[beforeP]) && (N == AK || _dotted[e])) return Decision.Prohibited; // (AK | ◌ | AS) VI × (AK | ◌)
            if (pIsAksara && nIsAksara && afterN < _count && (LineBreakClass)_cls[afterN] == VF) return Decision.Prohibited;                 // (AK | ◌ | AS) × (AK | ◌ | AS) VF

            // LB29 Do not break between numeric punctuation and alphabetics (“e.g.”).
            if (P == IS && N is AL or HL) return Decision.Prohibited;

            // LB30 Do not break between letters, numbers, or ordinary symbols and opening or closing parentheses.
            if (P is AL or HL or NU && N == OP && !EastAsian(e)) return Decision.Prohibited;
            if (P == CP && !EastAsian(p) && N is AL or HL or NU) return Decision.Prohibited;

            // LB30a Break between two regional indicator symbols if and only if there are an even number of regional
            //       indicators preceding the position of the break.
            if (P == RI && N == RI && _regionalRun[p] % 2 == 1) return Decision.Prohibited;

            // LB30b Do not break between an emoji base (or potential emoji) and an emoji modifier.
            if (P == EB && N == EM) return Decision.Prohibited;
            if (PictographicUnassigned(p) && N == EM) return Decision.Prohibited;

            // LB31 Break everywhere else.
            return Decision.Allowed;
        }
    }
}
