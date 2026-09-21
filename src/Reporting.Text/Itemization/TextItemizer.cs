using Reporting.Text.Bidi;
using Reporting.Text.Shaping;

namespace Reporting.Text.Itemization;

/// <summary>
/// What itemisation needs to know besides the text: which fonts may be used, in which order, and the language.
/// </summary>
public sealed class ItemizationContext
{
    /// <param name="fonts">
    /// The ONLY fonts that may be used, in order of preference: the primary font first, then explicit fallbacks.
    /// There is no other source of fonts - no operating-system lookup, no "similar font", no hidden last resort.
    /// A character that none of them covers stays with the primary font and will shape to glyph 0.
    /// </param>
    /// <param name="language">
    /// BCP 47 tag of the text (from the report / text style). Null means "und". It is passed through to every item
    /// unchanged: itemisation never detects language from the text and never reads the process or OS culture.
    /// </param>
    public ItemizationContext(IEnumerable<FontFace> fonts, string? language = null)
    {
        ArgumentNullException.ThrowIfNull(fonts);
        Fonts = [.. fonts];
        if (Fonts.Count == 0) throw new ArgumentException("At least one font (the primary font) is required.", nameof(fonts));
        if (Fonts.Count > TextItemizer.MaxFonts) throw new ArgumentException($"At most {TextItemizer.MaxFonts} fonts are supported in one fallback list.", nameof(fonts));
        if (Fonts.Contains(null!)) throw new ArgumentException("The font list contains null.", nameof(fonts));

        if (language is not null && (language.Length == 0 || !language.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')))
        {
            throw new ArgumentException($"'{language}' is not a BCP 47 language tag (e.g. \"ar\", \"en-GB\").", nameof(language));
        }

        Language = language ?? "und";
    }

    /// <summary>Primary font first, then fallbacks, in the caller's order.</summary>
    public IReadOnlyList<FontFace> Fonts { get; }

    public string Language { get; }
}

/// <summary>
/// Itemisation: turns a directional <see cref="BidiRun"/> into the homogeneous <see cref="ShapingItem"/>s that the
/// shaper needs - one direction, one script, one language, one font each. It shapes nothing, measures nothing,
/// breaks no lines, and never copies or reorders text.
///
/// The analysis (script and font of every position) is done ONCE for the whole text, because both depend on context
/// outside any single run: a number's script comes from the text before it, even when BiDi has put the number into a
/// run of its own. <see cref="Itemize(BidiRun)"/> then only cuts that analysis along a run. Create one itemizer per
/// text (paragraph or text box), call Itemize for every BidiRun of every line. Instances are immutable and
/// thread-safe.
///
/// SCRIPT (Unicode Script property, from the pinned Unicode data; see UAX #24 section 5):
///   - a character with a real script has that script;
///   - Common, Inherited and Unknown characters - spaces, digits, punctuation, symbols - take the script of the
///     text BEFORE them; at the start of a paragraph, where there is nothing before them, the script of the first
///     real script AFTER them; if a paragraph has no real script at all, they stay Common ("Zyyy");
///   - a closing bracket takes the script of its opening bracket, and the text after it continues from there, so
///     that "abc (...) def" is not split unevenly around the brackets (Bidi_Paired_Bracket data, canonical pairs);
///   - a combining mark ALWAYS takes the script of the character it follows, whatever its own Script value;
///   - context does not cross a paragraph separator;
///   - INSIDE ONE BIDI RUN, neutral characters at the very START of the run attach FORWARD, to the item that follows
///     them: what precedes them belongs to a different directional run, so it is the weaker context. Without this,
///     "abc ARABIC def" would give the space before "def" an item of its own.
///   Script_Extensions is not used (see docs/text-layout.md for why and what that would change).
///
/// FONT (character coverage from each font's own 'cmap'; see <see cref="FontFace.Supports"/>):
///   - the unit of font choice is a base character with everything attached to it (combining marks, joiners,
///     variation selectors): one font for the whole unit, so a mark is never shaped apart from its base;
///   - fonts are chosen per WORD - a stretch of consecutive units of one real script - not per character: the word
///     gets the FIRST font in the caller's list that covers ALL of it. A word is never split between two fonts when
///     one font can draw it, because a font boundary inside a word stops Arabic letters from joining across it;
///   - only if no single font covers the word is it split: each unit then gets the first font that covers all of
///     its characters; failing that, the first that covers its base; failing that, the primary font;
///   - characters that need no glyph (format and control characters, separators) never cause a font change;
///   - a neutral unit (space, digit, punctuation: Script = Common/Inherited/Unknown) stays with the font of the unit
///     before it when that font covers it, so a fallback phrase is not chopped into "word, space, word" items.
/// </summary>
public sealed class TextItemizer
{
    /// <summary>Fonts are recorded as one byte per position.</summary>
    public const int MaxFonts = 255;

    private const byte Pending = 0xFF; // "script not known yet": only before the first real script of a paragraph
    private const int MaxBracketDepth = 32;

    private readonly ItemizationContext _context;
    private readonly byte[] _scripts; // script id per UTF-16 position (both halves of a surrogate pair carry the same value)
    private readonly byte[] _fonts;   // index into _context.Fonts per UTF-16 position
    private readonly byte[] _flags;   // ItemizationClass per UTF-16 position, plus NeutralFlag

    private const byte ClassMask = 0x03;
    private const byte NeutralFlag = 0x80; // the character's own Script is Common, Inherited or Unknown

    public TextItemizer(string text, ItemizationContext context)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(context);
        if (UnicodeScriptData.ScriptCount >= Pending) throw new InvalidOperationException("Too many scripts for the one-byte script table.");

        Text = text;
        _context = context;
        _scripts = new byte[text.Length];
        _fonts = new byte[text.Length];

        _flags = new byte[text.Length];
        ResolveScripts(_flags);
        ResolveFonts(_flags);
    }

    /// <summary>The original logical text. Items refer to it; it is never modified.</summary>
    public string Text { get; }

    /// <summary>The Unicode version of the script data.</summary>
    public static string UnicodeVersion => UnicodeScriptData.UnicodeVersion;

    /// <summary>
    /// The shaping items of one BidiRun, in LOGICAL order. They tile the run exactly - no gaps, no overlaps, no empty
    /// items, no split surrogate pairs - and all inherit the run's direction. (Visual order is the order of the
    /// BidiRuns; inside a right-to-left run, the items are placed from right to left by whoever positions them.)
    /// </summary>
    public IReadOnlyList<ShapingItem> Itemize(BidiRun run) =>
        Itemize(run.Start, run.Length, run.IsRightToLeft ? RunDirection.RightToLeft : RunDirection.LeftToRight);

    /// <summary>As <see cref="Itemize(BidiRun)"/>, for a caller that already knows the direction of a logical range.</summary>
    public IReadOnlyList<ShapingItem> Itemize(int start, int length, RunDirection direction)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        if (length > Text.Length - start) throw new ArgumentOutOfRangeException(nameof(length), "The run extends beyond the text.");
        if (SplitsSurrogatePair(start) || SplitsSurrogatePair(start + length))
        {
            throw new ArgumentException("The run starts or ends in the middle of a surrogate pair.", nameof(start));
        }

        var items = new List<ShapingItem>();
        var end = start + length;
        for (var i = start; i < end;)
        {
            var next = i + 1;
            while (next < end && _scripts[next] == _scripts[i] && _fonts[next] == _fonts[i]) next++;

            items.Add(NewItem(i, next - i, direction, _scripts[i], _fonts[i]));
            i = next;
        }

        AttachLeadingNeutralsForward(items, direction);
        return items;
    }

    private ShapingItem NewItem(int start, int length, RunDirection direction, byte script, byte font) =>
        new(Text, start, length, direction, UnicodeScriptData.GetCode(script), _context.Language, _context.Fonts[font]);

    /// <summary>
    /// If the run BEGINS with an item made only of neutral characters (and whatever is attached to them) and another
    /// item follows, the first one joins the second - provided the second item's font can draw it. See the class remarks.
    /// </summary>
    private void AttachLeadingNeutralsForward(List<ShapingItem> items, RunDirection direction)
    {
        if (items.Count < 2) return;

        var first = items[0];
        var second = items[1];
        for (var k = first.Start; k < first.End; k++)
        {
            var isAttached = (ItemizationClass)(_flags[k] & ClassMask) != ItemizationClass.Other;
            if ((_flags[k] & NeutralFlag) == 0 && !isAttached) return; // a character with a real script: leave it alone
        }

        if (!CoversAll(second.Font, first.Start, first.End, _flags)) return;

        items[0] = NewItem(first.Start, first.Length + second.Length, direction, _scripts[second.Start], _fonts[second.Start]);
        items.RemoveAt(1);
    }

    // ---------------------------------------------------------------------------------------------- scripts

    private void ResolveScripts(byte[] classes)
    {
        var text = Text;
        var paragraphStart = 0;
        var last = Pending; // the script that Common characters currently continue
        Span<int> bracketExpects = stackalloc int[MaxBracketDepth];
        Span<byte> bracketScript = stackalloc byte[MaxBracketDepth];
        Span<int> bracketPosition = stackalloc int[MaxBracketDepth];
        var depth = 0;

        for (var i = 0; i < text.Length;)
        {
            var codePoint = CodePointAt(i, out var units);
            var cls = UnicodeScriptData.GetClass(codePoint);
            var raw = UnicodeScriptData.GetScript(codePoint);
            byte resolved;

            if (cls != ItemizationClass.Other && i > paragraphStart)
            {
                resolved = _scripts[i - 1]; // a mark or a glyphless character belongs to what precedes it
            }
            else if (raw is UnicodeScriptData.Common or UnicodeScriptData.Inherited or UnicodeScriptData.Unknown)
            {
                resolved = last;

                if (UnicodeBidiData.TryGetPairedBracket(codePoint, out var paired, out var isOpening))
                {
                    if (isOpening)
                    {
                        if (depth < MaxBracketDepth)
                        {
                            bracketExpects[depth] = UnicodeBidiData.CanonicalBracket(paired);
                            bracketPosition[depth] = i;
                            bracketScript[depth] = resolved;
                            depth++;
                        }
                    }
                    else
                    {
                        var closing = UnicodeBidiData.CanonicalBracket(codePoint);
                        for (var d = depth - 1; d >= 0; d--)
                        {
                            if (bracketExpects[d] != closing) continue;

                            // An opener that was still pending has been resolved in the meantime: read its position.
                            resolved = bracketScript[d] == Pending ? _scripts[bracketPosition[d]] : bracketScript[d];
                            if (resolved != Pending) last = resolved; // the text after ")" continues as before "("
                            depth = d;
                            break;
                        }
                    }
                }
            }
            else
            {
                resolved = raw;
                if (last == Pending) FillPending(paragraphStart, i, raw); // leading Common characters look FORWARD
                last = raw;
            }

            var isNeutral = raw is UnicodeScriptData.Common or UnicodeScriptData.Inherited or UnicodeScriptData.Unknown;
            for (var k = 0; k < units; k++)
            {
                _scripts[i + k] = resolved;
                classes[i + k] = (byte)((byte)cls | (isNeutral ? NeutralFlag : 0));
            }

            i += units;

            if (UnicodeBidiData.GetBidiClass(codePoint) == BidiClass.B)
            {
                // CR LF is one separator: LF stays in the paragraph it ends.
                if (codePoint == 0x0D && i < text.Length && text[i] == 0x0A)
                {
                    _scripts[i] = resolved;
                    classes[i] = (byte)ItemizationClass.Transparent | NeutralFlag;
                    i++;
                }

                FillPending(paragraphStart, i, UnicodeScriptData.Common);
                paragraphStart = i;
                last = Pending;
                depth = 0;
            }
        }

        FillPending(paragraphStart, text.Length, UnicodeScriptData.Common); // a paragraph without any real script
    }

    private void FillPending(int from, int to, byte script)
    {
        for (var k = from; k < to; k++)
        {
            if (_scripts[k] == Pending) _scripts[k] = script;
        }
    }

    // ---------------------------------------------------------------------------------------------- fonts

    private void ResolveFonts(byte[] flags)
    {
        var fonts = _context.Fonts;
        var previous = -1;     // font of the unit before this one in the same paragraph
        var splitUntil = 0;    // end of a word that no single font covers: its units are chosen one by one

        for (var i = 0; i < Text.Length;)
        {
            var unitEnd = UnitEnd(i, flags, out var endsParagraph);
            int chosen;

            if (IsWordUnit(i, flags) && i >= splitUntil)
            {
                // A word: consecutive units of one real script. One font for all of it, if any font can.
                var wordEnd = unitEnd;
                while (!endsParagraph && wordEnd < Text.Length && IsWordUnit(wordEnd, flags) && _scripts[wordEnd] == _scripts[i])
                {
                    wordEnd = UnitEnd(wordEnd, flags, out endsParagraph);
                }

                chosen = FirstFontCovering(i, wordEnd, flags, fonts);
                if (chosen >= 0)
                {
                    unitEnd = wordEnd;
                }
                else
                {
                    // Remember the extent, so that a long uncoverable word is examined once, not once per unit.
                    splitUntil = wordEnd;
                    unitEnd = UnitEnd(i, flags, out endsParagraph);
                    chosen = ChooseFontForUnit(i, unitEnd, flags, fonts, previous: -1);
                }
            }
            else
            {
                chosen = ChooseFontForUnit(i, unitEnd, flags, fonts, IsWordUnit(i, flags) ? -1 : previous);
            }

            for (var k = i; k < unitEnd; k++) _fonts[k] = (byte)chosen;
            previous = endsParagraph ? -1 : chosen;
            i = unitEnd;
        }
    }

    /// <summary>A unit starts a word if it is an ordinary character with a script of its own.</summary>
    private static bool IsWordUnit(int index, byte[] flags) =>
        (ItemizationClass)(flags[index] & ClassMask) == ItemizationClass.Other && (flags[index] & NeutralFlag) == 0;

    /// <summary>A unit: one character plus everything attached to it (marks, joiners, variation selectors, controls).</summary>
    private int UnitEnd(int start, byte[] flags, out bool endsParagraph)
    {
        var codePoint = CodePointAt(start, out var units);
        var end = start + units;
        endsParagraph = UnicodeBidiData.GetBidiClass(codePoint) == BidiClass.B;
        while (!endsParagraph && end < Text.Length && (ItemizationClass)(flags[end] & ClassMask) != ItemizationClass.Other)
        {
            var attached = CodePointAt(end, out var attachedUnits);
            end += attachedUnits;
            endsParagraph = UnicodeBidiData.GetBidiClass(attached) == BidiClass.B;
        }

        return end;
    }

    private int FirstFontCovering(int start, int end, byte[] flags, IReadOnlyList<FontFace> fonts)
    {
        for (var f = 0; f < fonts.Count; f++)
        {
            if (CoversAll(fonts[f], start, end, flags)) return f;
        }

        return -1;
    }

    private int ChooseFontForUnit(int start, int end, byte[] flags, IReadOnlyList<FontFace> fonts, int previous)
    {
        if (!NeedsGlyph(start, end, flags)) return Math.Max(previous, 0); // nothing to draw: never a reason to change font

        // Spaces, digits and punctuation stay with the font of the text they follow, if that font has them.
        if ((flags[start] & NeutralFlag) != 0 && previous >= 0 && CoversAll(fonts[previous], start, end, flags)) return previous;

        var covering = FirstFontCovering(start, end, flags, fonts);
        if (covering >= 0) return covering;

        // No font has the whole unit (say, the base but not its mark, or an emoji but not its variation selector).
        // Keep the unit together anyway, in the first font that at least has the base: a missing mark is a smaller
        // defect than a mark shaped away from its base.
        if ((ItemizationClass)(flags[start] & ClassMask) != ItemizationClass.Transparent)
        {
            var baseCodePoint = CodePointAt(start, out _);
            for (var f = 0; f < fonts.Count; f++)
            {
                if (fonts[f].Supports(baseCodePoint)) return f;
            }
        }

        return 0; // nobody covers it: the primary font, which will produce glyph 0 - visibly and deterministically
    }

    private static bool NeedsGlyph(int start, int end, byte[] flags)
    {
        for (var k = start; k < end; k++)
        {
            if ((ItemizationClass)(flags[k] & ClassMask) != ItemizationClass.Transparent) return true;
        }

        return false;
    }

    private bool CoversAll(FontFace font, int start, int end, byte[] flags)
    {
        for (var k = start; k < end;)
        {
            var codePoint = CodePointAt(k, out var units);
            if ((ItemizationClass)(flags[k] & ClassMask) != ItemizationClass.Transparent && !font.Supports(codePoint)) return false;
            k += units;
        }

        return true;
    }

    // ---------------------------------------------------------------------------------------------- text access

    /// <summary>The code point at a UTF-16 index, without allocating. A lone surrogate is returned as itself.</summary>
    private int CodePointAt(int index, out int units)
    {
        var c = Text[index];
        if (char.IsHighSurrogate(c) && index + 1 < Text.Length && char.IsLowSurrogate(Text[index + 1]))
        {
            units = 2;
            return char.ConvertToUtf32(c, Text[index + 1]);
        }

        units = 1;
        return c;
    }

    private bool SplitsSurrogatePair(int index) =>
        index > 0 && index < Text.Length && char.IsLowSurrogate(Text[index]) && char.IsHighSurrogate(Text[index - 1]);
}
