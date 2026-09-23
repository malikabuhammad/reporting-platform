namespace Reporting.Text.Bidi;

/// <summary>
/// The Unicode Bidirectional Algorithm (UAX #9), paragraph part: rules P1-P3, X1-X10, W1-W7, N0-N2, I1-I2
/// and the line-independent half of L1. It answers one question: which embedding LEVEL does every character
/// have? It never reorders, reverses or otherwise changes the text.
///
/// BiDi does not shape text, and a shaper (HarfBuzz) does not perform paragraph BiDi resolution.
/// The per-line rules (rest of L1, and L2) are in <see cref="BidiResult.GetVisualRuns"/>, because lines only
/// exist after line breaking. See docs/text-layout.md.
/// </summary>
public static class BidiResolver
{
    /// <summary>UAX #9 BD2: max_depth.</summary>
    public const int MaxDepth = 125;

    /// <summary>The version of the Unicode Character Database the compiled-in property tables come from.</summary>
    public static string UnicodeVersion => UnicodeBidiData.UnicodeVersion;

    /// <summary>
    /// Resolves embedding levels for <paramref name="text"/>. The text may contain several paragraphs;
    /// each is resolved on its own and, with <see cref="ParagraphDirection.Auto"/>, gets its own base direction.
    /// </summary>
    public static BidiResult Resolve(string text, ParagraphDirection direction)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!Enum.IsDefined(direction)) throw new ArgumentOutOfRangeException(nameof(direction));

        return new ParagraphSetResolver(text).Run(direction);
    }

    // =============================================================================================
    // All working arrays are indexed by CODE POINT, not by UTF-16 code unit: a supplementary-plane
    // character is one character to the algorithm. The result is expanded to UTF-16 indices at the end
    // because that is how the rest of the engine (and HarfBuzz clusters) addresses text.
    // =============================================================================================
    private sealed class ParagraphSetResolver
    {
        private const byte L = (byte)BidiClass.L, R = (byte)BidiClass.R, AL = (byte)BidiClass.AL, EN = (byte)BidiClass.EN,
            ES = (byte)BidiClass.ES, ET = (byte)BidiClass.ET, AN = (byte)BidiClass.AN, CS = (byte)BidiClass.CS,
            NSM = (byte)BidiClass.NSM, BN = (byte)BidiClass.BN, B = (byte)BidiClass.B, S = (byte)BidiClass.S,
            WS = (byte)BidiClass.WS, ON = (byte)BidiClass.ON, LRE = (byte)BidiClass.LRE, LRO = (byte)BidiClass.LRO,
            RLE = (byte)BidiClass.RLE, RLO = (byte)BidiClass.RLO, PDF = (byte)BidiClass.PDF, LRI = (byte)BidiClass.LRI,
            RLI = (byte)BidiClass.RLI, FSI = (byte)BidiClass.FSI, PDI = (byte)BidiClass.PDI;

        private const byte NoOverride = 0xFF;
        private const int MaxBracketStack = 63; // BD16
        private const int None = -1;

        private readonly string _text;
        private readonly int _count;          // number of code points
        private readonly int[]? _utf16Offsets; // code point index -> UTF-16 index; null when the text is BMP-only (identity)
        private readonly byte[] _original;    // Bidi_Class per code point, never modified (needed by N0 and L1)
        private readonly byte[] _classes;     // working classes, rewritten by the X, W and N rules
        private readonly byte[] _levels;

        // BD9 matching, allocated only for text that contains isolates.
        private int[]? _matchingPdi;
        private int[]? _matchingInitiator;

        // Scratch, reused across paragraphs and sequences.
        private int[] _retained = [];       // indices of the characters NOT removed by X9, for the current paragraph
        private int[] _sequence = [];       // the current isolating run sequence, as indices into the working arrays
        private readonly List<(int Start, int End)> _levelRuns = []; // [Start, End) positions within _retained
        private readonly List<(int Open, int Close)> _bracketPairs = [];

        public ParagraphSetResolver(string text)
        {
            _text = text;

            var count = 0;
            var supplementary = false;
            for (var i = 0; i < text.Length; count++)
            {
                if (IsSurrogatePairAt(text, i)) { i += 2; supplementary = true; }
                else i++;
            }

            _count = count;
            _original = new byte[count];
            _levels = new byte[count];
            if (supplementary) _utf16Offsets = new int[count + 1];

            for (int i = 0, k = 0; k < count; k++)
            {
                if (_utf16Offsets is not null) _utf16Offsets[k] = i;
                int codePoint;
                if (IsSurrogatePairAt(text, i)) { codePoint = char.ConvertToUtf32(text[i], text[i + 1]); i += 2; }
                else codePoint = text[i++]; // a lone surrogate is classified as the code point it is

                _original[k] = (byte)UnicodeBidiData.GetBidiClass(codePoint);
            }

            if (_utf16Offsets is not null) _utf16Offsets[count] = text.Length;
            _classes = (byte[])_original.Clone();
        }

        public BidiResult Run(ParagraphDirection direction)
        {
            var paragraphs = new List<BidiParagraph>();

            // P1: split into paragraphs. The separator stays with the paragraph it ends; CR LF is one separator.
            var start = 0;
            for (var k = 0; k < _count; k++)
            {
                if (_original[k] != B) continue;
                var end = k + 1;
                if (end < _count && CodePointAt(k) == 0x0D && CodePointAt(end) == 0x0A) end++;
                paragraphs.Add(ResolveParagraph(start, end, direction) with { SeparatorLength = Utf16Index(end) - Utf16Index(k) });
                start = end;
                k = end - 1;
            }

            if (start < _count || paragraphs.Count == 0)
            {
                paragraphs.Add(ResolveParagraph(start, _count, direction));
            }

            return new BidiResult(_text, ToUtf16(_levels), ToUtf16(_original), [.. paragraphs]);
        }

        // -----------------------------------------------------------------------------------------
        private BidiParagraph ResolveParagraph(int start, int end, ParagraphDirection direction)
        {
            var hasIsolates = false;
            var needsFullAlgorithm = false;
            for (var i = start; i < end; i++)
            {
                var c = _original[i];
                if (c is LRI or RLI or FSI or PDI) hasIsolates = true;
                if (c is not (L or EN or ES or ET or CS or NSM or B or S or WS or ON)) needsFullAlgorithm = true;
            }

            if (hasIsolates) MatchIsolates(start, end);

            // P2, P3 (or HL1: the caller overrides the paragraph level).
            var paragraphLevel = direction switch
            {
                ParagraphDirection.LeftToRight => (byte)0,
                ParagraphDirection.RightToLeft => (byte)1,
                _ => (byte)Math.Max(0, FirstStrongLevel(start, end)),
            };

            if (paragraphLevel == 0 && !needsFullAlgorithm)
            {
                // Only L, European numbers, separators and neutrals in an LTR paragraph: every rule leaves
                // everything at level 0 (W7 turns EN into L, N1/N2 resolve neutrals to L). _levels is already 0.
                return ToParagraph(start, end, paragraphLevel);
            }

            ResolveExplicitLevels(start, end, paragraphLevel);      // X1-X8
            CollectRetainedCharacters(start, end);                  // X9
            var retainedCount = _retainedCount;
            if (retainedCount > 0)
            {
                ResolveIsolatingRunSequences(start, end, paragraphLevel); // X10, W1-W7, N0-N2
                ResolveImplicitLevels(retainedCount);                     // I1, I2
            }

            AssignLevelsToRemovedCharacters(start, end, paragraphLevel);
            ResetSeparatorsAndPrecedingWhitespace(start, end, paragraphLevel); // L1, items 1-3

            return ToParagraph(start, end, paragraphLevel);
        }

        // -----------------------------------------------------------------------------------------
        // BD9: match isolate initiators with PDIs. Purely textual; independent of levels and overflow.
        private void MatchIsolates(int start, int end)
        {
            if (_matchingPdi is null)
            {
                _matchingPdi = new int[_count];
                _matchingInitiator = new int[_count];
                Array.Fill(_matchingPdi, None);
                Array.Fill(_matchingInitiator!, None);
            }

            var open = new Stack<int>();
            for (var i = start; i < end; i++)
            {
                var c = _original[i];
                if (c is LRI or RLI or FSI) open.Push(i);
                else if (c == PDI && open.Count > 0)
                {
                    var initiator = open.Pop();
                    _matchingPdi[initiator] = i;
                    _matchingInitiator![i] = initiator;
                }
            }
        }

        /// <summary>P2: the level implied by the first strong character, skipping isolates. -1 if there is none.</summary>
        private int FirstStrongLevel(int start, int end)
        {
            for (var i = start; i < end; i++)
            {
                var c = _original[i];
                if (c == L) return 0;
                if (c is R or AL) return 1;
                if (c is LRI or RLI or FSI)
                {
                    var pdi = _matchingPdi![i];
                    if (pdi == None) return -1; // unmatched: skip to the end of the paragraph
                    i = pdi;
                }
            }

            return -1;
        }

        // -----------------------------------------------------------------------------------------
        // X1-X8. Writes the explicit embedding level of every character and applies directional overrides.
        private void ResolveExplicitLevels(int start, int end, byte paragraphLevel)
        {
            // X1: the directional status stack. At most max_depth + 2 entries.
            Span<byte> stackLevel = stackalloc byte[MaxDepth + 2];
            Span<byte> stackOverride = stackalloc byte[MaxDepth + 2];
            Span<bool> stackIsolate = stackalloc bool[MaxDepth + 2];
            var top = 0;
            stackLevel[0] = paragraphLevel;
            stackOverride[0] = NoOverride;
            stackIsolate[0] = false;
            int overflowIsolates = 0, overflowEmbeddings = 0, validIsolates = 0;

            for (var i = start; i < end; i++)
            {
                var c = _original[i];
                switch (c)
                {
                    case RLE or LRE or RLO or LRO: // X2-X5
                    {
                        _levels[i] = stackLevel[top]; // removed by X9; its final level is assigned later
                        var newLevel = c is RLE or RLO ? NextOddLevel(stackLevel[top]) : NextEvenLevel(stackLevel[top]);
                        if (newLevel <= MaxDepth && overflowIsolates == 0 && overflowEmbeddings == 0)
                        {
                            top++;
                            stackLevel[top] = (byte)newLevel;
                            stackOverride[top] = c == RLO ? R : c == LRO ? L : NoOverride;
                            stackIsolate[top] = false;
                        }
                        else if (overflowIsolates == 0)
                        {
                            overflowEmbeddings++;
                        }

                        break;
                    }

                    case RLI or LRI or FSI: // X5a-X5c
                    {
                        var rtl = c == RLI;
                        if (c == FSI)
                        {
                            var pdi = _matchingPdi![i];
                            rtl = FirstStrongLevel(i + 1, pdi == None ? end : pdi) == 1;
                        }

                        _levels[i] = stackLevel[top];
                        if (stackOverride[top] != NoOverride) _classes[i] = stackOverride[top];

                        var newLevel = rtl ? NextOddLevel(stackLevel[top]) : NextEvenLevel(stackLevel[top]);
                        if (newLevel <= MaxDepth && overflowIsolates == 0 && overflowEmbeddings == 0)
                        {
                            validIsolates++;
                            top++;
                            stackLevel[top] = (byte)newLevel;
                            stackOverride[top] = NoOverride;
                            stackIsolate[top] = true;
                        }
                        else
                        {
                            overflowIsolates++;
                        }

                        break;
                    }

                    case PDI: // X6a
                    {
                        if (overflowIsolates > 0)
                        {
                            overflowIsolates--;
                        }
                        else if (validIsolates > 0)
                        {
                            overflowEmbeddings = 0;
                            while (!stackIsolate[top]) top--;
                            top--;
                            validIsolates--;
                        }

                        _levels[i] = stackLevel[top];
                        if (stackOverride[top] != NoOverride) _classes[i] = stackOverride[top];
                        break;
                    }

                    case PDF: // X7
                    {
                        _levels[i] = stackLevel[top];
                        if (overflowIsolates > 0)
                        {
                            // inside an overflowed isolate: nothing to pop
                        }
                        else if (overflowEmbeddings > 0)
                        {
                            overflowEmbeddings--;
                        }
                        else if (!stackIsolate[top] && top >= 1)
                        {
                            top--;
                        }

                        break;
                    }

                    case B: // X8
                        _levels[i] = paragraphLevel;
                        break;

                    case BN:
                        _levels[i] = stackLevel[top];
                        break;

                    default: // X6
                        _levels[i] = stackLevel[top];
                        if (stackOverride[top] != NoOverride) _classes[i] = stackOverride[top];
                        break;
                }
            }
        }

        private static int NextOddLevel(int level) => (level + 1) | 1;

        private static int NextEvenLevel(int level) => (level + 2) & ~1;

        // -----------------------------------------------------------------------------------------
        // X9. Characters are not physically removed (every position must keep a level, UAX #9 section 5.2);
        // instead the following rules only ever see the retained ones.
        private int _retainedCount;

        private static bool IsRemovedByX9(byte original) => original is RLE or LRE or RLO or LRO or PDF or BN;

        private void CollectRetainedCharacters(int start, int end)
        {
            if (_retained.Length < end - start) _retained = new int[end - start];
            var n = 0;
            for (var i = start; i < end; i++)
            {
                if (!IsRemovedByX9(_original[i])) _retained[n++] = i;
            }

            _retainedCount = n;
        }

        // -----------------------------------------------------------------------------------------
        // X10: level runs (BD7) -> isolating run sequences (BD13) -> W, N rules on each sequence.
        private void ResolveIsolatingRunSequences(int paragraphStart, int paragraphEnd, byte paragraphLevel)
        {
            var count = _retainedCount;
            _levelRuns.Clear();
            for (var k = 0; k < count;)
            {
                var runEnd = k + 1;
                while (runEnd < count && _levels[_retained[runEnd]] == _levels[_retained[k]]) runEnd++;
                _levelRuns.Add((k, runEnd));
                k = runEnd;
            }

            if (_sequence.Length < count) _sequence = new int[count];

            for (var r = 0; r < _levelRuns.Count; r++)
            {
                // A run that starts with a PDI matching an isolate initiator continues an earlier sequence.
                var first = _retained[_levelRuns[r].Start];
                if (_original[first] == PDI && _matchingInitiator![first] != None) continue;

                var length = 0;
                var run = r;
                while (true)
                {
                    var (runStart, runEnd) = _levelRuns[run];
                    for (var k = runStart; k < runEnd; k++) _sequence[length++] = _retained[k];

                    var last = _retained[runEnd - 1];
                    if (_original[last] is not (LRI or RLI or FSI) || _matchingPdi![last] == None) break;

                    // Continue with the level run that contains the matching PDI.
                    var position = Array.BinarySearch(_retained, 0, count, _matchingPdi[last]);
                    run = FindLevelRun(position);
                }

                ResolveSequence(length, paragraphStart, paragraphEnd, paragraphLevel);
            }
        }

        private int FindLevelRun(int retainedPosition)
        {
            int low = 0, high = _levelRuns.Count - 1;
            while (low < high)
            {
                var middle = (low + high + 1) >>> 1;
                if (_levelRuns[middle].Start <= retainedPosition) low = middle;
                else high = middle - 1;
            }

            return low;
        }

        private void ResolveSequence(int length, int paragraphStart, int paragraphEnd, byte paragraphLevel)
        {
            var sequence = _sequence.AsSpan(0, length);
            var level = _levels[sequence[0]];

            // X10: sos and eos come from the higher of the two levels on each side of the boundary.
            var before = paragraphLevel;
            for (var i = sequence[0] - 1; i >= paragraphStart; i--)
            {
                if (!IsRemovedByX9(_original[i])) { before = _levels[i]; break; }
            }

            var after = paragraphLevel;
            var last = sequence[length - 1];
            if (_original[last] is not (LRI or RLI or FSI)) // an isolate initiator here has no matching PDI: compare with the paragraph level
            {
                for (var i = last + 1; i < paragraphEnd; i++)
                {
                    if (!IsRemovedByX9(_original[i])) { after = _levels[i]; break; }
                }
            }

            var sos = DirectionOf(Math.Max(level, before));
            var eos = DirectionOf(Math.Max(level, after));

            ResolveWeakTypes(sequence, sos);
            ResolvePairedBrackets(sequence, sos, DirectionOf(level));
            ResolveNeutrals(sequence, sos, eos, DirectionOf(level));
        }

        private static byte DirectionOf(int level) => (level & 1) == 0 ? L : R;

        // -----------------------------------------------------------------------------------------
        // W1-W7. Each rule is applied to the whole sequence before the next one starts.
        private void ResolveWeakTypes(ReadOnlySpan<int> sequence, byte sos)
        {
            var classes = _classes;

            // W1: NSM takes the type of the previous character; after an isolate initiator or PDI it becomes ON.
            var previous = sos;
            foreach (var i in sequence)
            {
                if (classes[i] == NSM) classes[i] = previous is LRI or RLI or FSI or PDI ? ON : previous;
                previous = classes[i];
            }

            // W2: EN becomes AN when the last strong type was AL.
            var lastStrong = sos;
            foreach (var i in sequence)
            {
                var c = classes[i];
                if (c is L or R or AL) lastStrong = c;
                else if (c == EN && lastStrong == AL) classes[i] = AN;
            }

            // W3: AL becomes R.
            foreach (var i in sequence)
            {
                if (classes[i] == AL) classes[i] = R;
            }

            // W4: one ES between two EN becomes EN; one CS between two numbers of the same type becomes that type.
            for (var p = 1; p < sequence.Length - 1; p++)
            {
                var c = classes[sequence[p]];
                if (c is not (ES or CS)) continue;
                var left = classes[sequence[p - 1]];
                var right = classes[sequence[p + 1]];
                if (left != right) continue;
                if (left == EN || (left == AN && c == CS)) classes[sequence[p]] = left;
            }

            // W5: a sequence of ET next to EN becomes EN.
            for (var p = 0; p < sequence.Length;)
            {
                if (classes[sequence[p]] != ET) { p++; continue; }
                var runEnd = p;
                while (runEnd < sequence.Length && classes[sequence[runEnd]] == ET) runEnd++;
                var touchesEn = (p > 0 && classes[sequence[p - 1]] == EN) || (runEnd < sequence.Length && classes[sequence[runEnd]] == EN);
                if (touchesEn)
                {
                    for (var k = p; k < runEnd; k++) classes[sequence[k]] = EN;
                }

                p = runEnd;
            }

            // W6: remaining separators and terminators become ON.
            foreach (var i in sequence)
            {
                if (classes[i] is ES or ET or CS) classes[i] = ON;
            }

            // W7: EN becomes L when the last strong type was L.
            lastStrong = sos;
            foreach (var i in sequence)
            {
                var c = classes[i];
                if (c is L or R) lastStrong = c;
                else if (c == EN && lastStrong == L) classes[i] = L;
            }
        }

        // -----------------------------------------------------------------------------------------
        // N0 with BD14-BD16: paired brackets.
        private void ResolvePairedBrackets(ReadOnlySpan<int> sequence, byte sos, byte embedding)
        {
            var classes = _classes;
            _bracketPairs.Clear();

            // BD16. Only characters whose CURRENT type is ON count: a bracket turned into L or R by an override is not a bracket.
            Span<int> openPosition = stackalloc int[MaxBracketStack];
            Span<int> openExpects = stackalloc int[MaxBracketStack];
            var depth = 0;
            for (var p = 0; p < sequence.Length; p++)
            {
                if (classes[sequence[p]] != ON) continue;
                if (!UnicodeBidiData.TryGetPairedBracket(CodePointAt(sequence[p]), out var paired, out var isOpening)) continue;

                if (isOpening)
                {
                    if (depth == MaxBracketStack) break; // BD16: no room -> stop processing the rest of the sequence
                    openPosition[depth] = p;
                    openExpects[depth] = UnicodeBidiData.CanonicalBracket(paired);
                    depth++;
                }
                else
                {
                    var closing = UnicodeBidiData.CanonicalBracket(CodePointAt(sequence[p]));
                    for (var d = depth - 1; d >= 0; d--)
                    {
                        if (openExpects[d] != closing) continue;
                        _bracketPairs.Add((openPosition[d], p));
                        depth = d; // pop this opener and everything above it
                        break;
                    }
                }
            }

            if (_bracketPairs.Count == 0) return;
            _bracketPairs.Sort(static (a, b) => a.Open.CompareTo(b.Open));

            var opposite = embedding == L ? R : L;
            foreach (var (open, close) in _bracketPairs)
            {
                // N0 b/c: look for strong types inside the pair (EN and AN count as R).
                var foundEmbedding = false;
                var foundOpposite = false;
                for (var p = open + 1; p < close; p++)
                {
                    var strong = StrongTypeForNeutrals(classes[sequence[p]]);
                    if (strong == embedding) { foundEmbedding = true; break; }
                    if (strong == opposite) foundOpposite = true;
                }

                byte resolved;
                if (foundEmbedding)
                {
                    resolved = embedding; // N0 b
                }
                else if (foundOpposite)
                {
                    // N0 c: the context before the opening bracket decides.
                    var context = sos;
                    for (var p = open - 1; p >= 0; p--)
                    {
                        var strong = StrongTypeForNeutrals(classes[sequence[p]]);
                        if (strong != NoOverride) { context = strong; break; }
                    }

                    resolved = context == opposite ? opposite : embedding;
                }
                else
                {
                    continue; // N0 d: no strong type inside; leave the pair to N1/N2
                }

                classes[sequence[open]] = resolved;
                classes[sequence[close]] = resolved;

                // Characters that were NSM before W1 and follow a bracket that changed take the bracket's type.
                SetFollowingNonspacingMarks(sequence, open, resolved);
                SetFollowingNonspacingMarks(sequence, close, resolved);
            }
        }

        private void SetFollowingNonspacingMarks(ReadOnlySpan<int> sequence, int position, byte resolved)
        {
            for (var p = position + 1; p < sequence.Length && _original[sequence[p]] == NSM; p++)
            {
                _classes[sequence[p]] = resolved;
            }
        }

        /// <summary>L and R as themselves, EN and AN as R, everything else as "not strong".</summary>
        private static byte StrongTypeForNeutrals(byte c) => c switch
        {
            L => L,
            R or EN or AN => R,
            _ => NoOverride,
        };

        // -----------------------------------------------------------------------------------------
        // N1, N2. NI = B, S, WS, ON and the isolate formatting characters.
        private void ResolveNeutrals(ReadOnlySpan<int> sequence, byte sos, byte eos, byte embedding)
        {
            var classes = _classes;
            for (var p = 0; p < sequence.Length;)
            {
                if (!IsNeutralOrIsolate(classes[sequence[p]])) { p++; continue; }

                var runEnd = p;
                while (runEnd < sequence.Length && IsNeutralOrIsolate(classes[sequence[runEnd]])) runEnd++;

                var before = p == 0 ? sos : StrongTypeForNeutrals(classes[sequence[p - 1]]);
                var after = runEnd == sequence.Length ? eos : StrongTypeForNeutrals(classes[sequence[runEnd]]);
                var resolved = before == after && before != NoOverride ? before : embedding; // N1 : N2
                for (var k = p; k < runEnd; k++) classes[sequence[k]] = resolved;

                p = runEnd;
            }
        }

        private static bool IsNeutralOrIsolate(byte c) => c is B or S or WS or ON or LRI or RLI or FSI or PDI;

        // -----------------------------------------------------------------------------------------
        // I1, I2. Done after ALL sequences, because sos/eos of later sequences need the explicit levels.
        private void ResolveImplicitLevels(int retainedCount)
        {
            for (var k = 0; k < retainedCount; k++)
            {
                var i = _retained[k];
                var c = _classes[i];
                var level = _levels[i];
                if ((level & 1) == 0)
                {
                    if (c == R) level += 1;
                    else if (c is AN or EN) level += 2;
                }
                else if (c is L or EN or AN)
                {
                    level += 1;
                }

                _levels[i] = level;
            }
        }

        // -----------------------------------------------------------------------------------------
        // UAX #9 section 5.2: characters removed by X9 stay in the text, so they need a level. They take the level
        // of the preceding character so that they never split a run.
        private void AssignLevelsToRemovedCharacters(int start, int end, byte paragraphLevel)
        {
            for (var i = start; i < end; i++)
            {
                if (IsRemovedByX9(_original[i])) _levels[i] = i == start ? paragraphLevel : _levels[i - 1];
            }
        }

        // L1 items 1-3 do not depend on where lines break: separators, and whitespace / isolate formatting
        // characters before them, go back to the paragraph level. Item 4 (end of LINE) is BidiResult's job.
        private void ResetSeparatorsAndPrecedingWhitespace(int start, int end, byte paragraphLevel)
        {
            for (var i = start; i < end; i++)
            {
                if (_original[i] is not (S or B)) continue;
                _levels[i] = paragraphLevel;
                for (var k = i - 1; k >= start && BidiResult.IsResetByL1((BidiClass)_original[k]); k--)
                {
                    _levels[k] = paragraphLevel;
                }
            }
        }

        // -----------------------------------------------------------------------------------------
        private int CodePointAt(int index)
        {
            var i = _utf16Offsets is null ? index : _utf16Offsets[index];
            return IsSurrogatePairAt(_text, i) ? char.ConvertToUtf32(_text[i], _text[i + 1]) : _text[i];
        }

        private static bool IsSurrogatePairAt(string text, int i) =>
            char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]);

        private BidiParagraph ToParagraph(int start, int end, byte level)
        {
            var from = Utf16Index(start);
            return new BidiParagraph(from, Utf16Index(end) - from, level);
        }

        private int Utf16Index(int codePointIndex) => _utf16Offsets is null ? codePointIndex : _utf16Offsets[codePointIndex];

        /// <summary>Both code units of a surrogate pair get the value of their code point.</summary>
        private byte[] ToUtf16(byte[] perCodePoint)
        {
            if (_utf16Offsets is null) return perCodePoint;

            var result = new byte[_text.Length];
            for (var k = 0; k < _count; k++)
            {
                for (var i = _utf16Offsets[k]; i < _utf16Offsets[k + 1]; i++) result[i] = perCodePoint[k];
            }

            return result;
        }
    }
}
