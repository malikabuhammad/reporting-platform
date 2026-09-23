using System.Runtime.InteropServices;
using HarfBuzzSharp;
using Reporting.Text.Shaping;
using Buffer = HarfBuzzSharp.Buffer;

namespace Reporting.Text.HarfBuzz;

/// <summary>
/// <see cref="ITextShaper"/> implemented with HarfBuzz. HarfBuzz does shaping and nothing else here: it does
/// not resolve BiDi, does not pick fonts and does not break lines.
///
/// OWNERSHIP. This object owns every native resource it creates, and nothing native ever leaves it.
///
///   font bytes / blob   reusable IMMUTABLE data. An unmanaged COPY of <see cref="FontFace.Data"/>, allocated here and
///        |              freed in Dispose: HarfBuzz reads the font lazily for as long as the face lives, so the memory
///        |              must not move or be collected. (Letting the binding manage it via Blob.FromStream crashed
///        v              with an access violation in the TXT-1 spike once the GC had run.) The blob is made immutable.
///   face                reusable after creation; made immutable.
///        |
///        v
///   font                IMMUTABLE AFTER CONFIGURATION, and that is enforced natively (hb_font_make_immutable).
///        |              Everything that affects shaping is configured exactly once, before the font is shared:
///        |              OpenType functions and scale = units per em. Nothing about a request is ever written
///        |              to a shared font. In particular the font carries NO size: results are in design units and
///        |              size is applied afterwards as a number (ShapedRun.Scale), so one font serves every size.
///        v              The cache key is therefore FontFace.Id alone - see "IF FONT STATE EVER GROWS" below.
///   buffer              ALWAYS per shaping operation: created, filled, shaped, read and destroyed inside one Shape
///                       call, on one thread. A buffer is mutable and is never shared, pooled or reused.
///
/// Create one shaper for the lifetime of the application (or of a rendering session) and dispose it at the end.
///
/// IF FONT STATE EVER GROWS (variable-font axes, a point size for optical sizing/tracking, synthetic styles): such
/// state must become part of the key of the immutable font - conceptually (FontFace.Id, FontSize, VariationAxes) -
/// or a font must be created per configuration. A shared font is never mutated between requests. The public API
/// already allows this: the request carries the font and the size, the shaper decides how to map them to native
/// objects, and no caller can observe or depend on sharing.
///
/// THREADING - what is guaranteed, and on what grounds. Shape, GetFontMetrics and TryGetGlyphBounds of ONE shaper
/// may be called concurrently. This is a statement about this class, not a blanket claim that HarfBuzz objects may
/// be shared freely. It rests on the model above: (1) blob, face and font are immutable before any second thread
/// can see them, which is the condition under which HarfBuzz documents them as safe for concurrent use;
/// (2) buffers, the only mutable objects, are confined to one call; (3) the table of loaded fonts is guarded by a
/// lock; (4) Dispose takes a write lock and so waits for calls in flight, and calls after Dispose throw
/// <see cref="ObjectDisposedException"/>. The multi-threaded stress test is supporting evidence for this reasoning,
/// not the reason.
///
/// WHAT IS SET EXPLICITLY FOR EVERY CALL, and what HarfBuzz may infer:
///   direction      explicit, from the request. Never guessed.
///   language       explicit: the request's, or "und". Never HarfBuzz's default, which comes from the process locale.
///   cluster level  explicit: MonotoneGraphemes (a mark never leaves its base; values are monotonic).
///   text flags     explicit: beginning/end of text are set when the run touches the ends of the string.
///   script         explicit if the request has one. Otherwise - and only then - HarfBuzz infers it from the first
///                  character of the run with a specific script, using ITS OWN Unicode data.
///   font scale     explicit: units per em, so that results are in font design units. No ppem/ptem: no hinting,
///                  no device tables, no pixel grid, no DPI.
/// </summary>
public sealed class HarfBuzzTextShaper : ITextShaper, IDisposable
{
    /// <summary>
    /// The native HarfBuzz version this build was developed and golden-tested against. A test compares it with
    /// <see cref="NativeVersion"/>; a mismatch means the package changed without the review an upgrade requires.
    /// </summary>
    public const string ExpectedNativeVersion = "14.2.1";

    /// <summary>
    /// The version of the managed BINDING (the HarfBuzzSharp NuGet package) this build was developed against.
    /// Deliberately separate from <see cref="ExpectedNativeVersion"/>: the package version is not the engine version.
    /// A package revision can ship a different native HarfBuzz, and an application can deploy a different native
    /// library than the one the package brought. Both are recorded, and checked, independently.
    /// </summary>
    public const string ExpectedBindingVersion = "14.2.1.201";

    private const string UndeterminedLanguage = "und";

    private readonly Dictionary<string, LoadedFont> _fonts = [];
    private readonly ReaderWriterLockSlim _lifetime = new();
    private bool _disposed;

    /// <summary>The version reported by the native HarfBuzz library that is actually loaded (hb_version_string).</summary>
    public static string NativeVersion => Marshal.PtrToStringAnsi(NativeMethods.hb_version_string()) ?? "";

    /// <summary>The version of the managed HarfBuzzSharp assembly that is actually loaded (its informational version, without build metadata).</summary>
    public static string BindingVersion
    {
        get
        {
            var attribute = (System.Reflection.AssemblyInformationalVersionAttribute?)Attribute.GetCustomAttribute(
                typeof(Buffer).Assembly, typeof(System.Reflection.AssemblyInformationalVersionAttribute));
            return (attribute?.InformationalVersion ?? "").Split('+')[0];
        }
    }

    public ShapedRun Shape(in ShapingRequest request)
    {
        request.Validate();

        _lifetime.EnterReadLock();
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var font = GetOrLoad(request.Font);
            var language = request.Language ?? UndeterminedLanguage;

            if (request.Length == 0)
            {
                return new ShapedRun(request, request.Script ?? "Zyyy", language, font.UnitsPerEm, []);
            }

            using var buffer = new Buffer();

            // The CONTEXT span of the original string is passed with the item's range inside it: HarfBuzz shapes only
            // the item but sees its neighbours up to the context bounds (joining across run and line boundaries). A
            // span, not a copy; by default the context is the whole string.
            var contextStart = request.ContextStart ?? 0;
            var contextEnd = request.ContextEnd ?? request.Text.Length;
            buffer.AddUtf16(request.Text.AsSpan(contextStart, contextEnd - contextStart), request.Start - contextStart, request.Length);

            // CLUSTER ORIGIN. Our contract is: absolute UTF-16 index into request.Text. With the call above, this
            // HarfBuzz version numbers clusters from the beginning of the span it was given, so the origin to add is
            // where that span starts. It is a named value on purpose: this is the one place to translate, and
            // ShapedRun's constructor rejects anything that is not an in-range absolute UTF-16 index - so a change in
            // the binding's behaviour cannot leak into the engine unnoticed.
            var clusterOrigin = contextStart;

            buffer.Direction = request.Direction == RunDirection.RightToLeft ? Direction.RightToLeft : Direction.LeftToRight;
            buffer.Language = new Language(language);
            buffer.ClusterLevel = ClusterLevel.MonotoneGraphemes;

            var flags = BufferFlags.Default;
            if (request.Start == 0) flags |= BufferFlags.BeginningOfText;
            if (request.Start + request.Length == request.Text.Length) flags |= BufferFlags.EndOfText;
            buffer.Flags = flags;

            if (request.Script is not null)
            {
                buffer.Script = Script.Parse(request.Script);
            }
            else
            {
                // Direction and language are already set, so this fills in the script and nothing else.
                buffer.GuessSegmentProperties();
            }

            var script = buffer.Script.ToString();

            font.Font.Shape(buffer);

            var infos = buffer.GetGlyphInfoSpan();
            var positions = buffer.GetGlyphPositionSpan();
            var glyphs = new ShapedGlyph[infos.Length];
            for (var i = 0; i < glyphs.Length; i++)
            {
                glyphs[i] = new ShapedGlyph(
                    checked((int)infos[i].Codepoint), // after shaping, "Codepoint" holds the glyph id
                    checked(clusterOrigin + (int)infos[i].Cluster),
                    positions[i].XAdvance,
                    positions[i].YAdvance,
                    positions[i].XOffset,
                    positions[i].YOffset,
                    (infos[i].GlyphFlags & GlyphFlags.UnsafeToBreak) != 0);
            }

            return new ShapedRun(request, script, language, font.UnitsPerEm, glyphs);
        }
        finally
        {
            _lifetime.ExitReadLock();
        }
    }

    public FontMetrics GetFontMetrics(FontFace font)
    {
        ArgumentNullException.ThrowIfNull(font);

        _lifetime.EnterReadLock();
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return GetOrLoad(font).Metrics;
        }
        finally
        {
            _lifetime.ExitReadLock();
        }
    }

    public bool TryGetGlyphBounds(FontFace font, int glyphId, out GlyphBounds bounds)
    {
        ArgumentNullException.ThrowIfNull(font);

        _lifetime.EnterReadLock();
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var loaded = GetOrLoad(font);
            if (glyphId < 0 || glyphId >= loaded.GlyphCount || !loaded.Font.TryGetGlyphExtents((uint)glyphId, out var extents))
            {
                bounds = default;
                return false;
            }

            // HarfBuzz: bearing = top-left corner of the ink box, Y up; height is negative (it extends downwards).
            bounds = new GlyphBounds(
                XMin: extents.XBearing,
                YMin: extents.YBearing + extents.Height,
                XMax: extents.XBearing + extents.Width,
                YMax: extents.YBearing);
            return true;
        }
        finally
        {
            _lifetime.ExitReadLock();
        }
    }

    public void Dispose()
    {
        _lifetime.EnterWriteLock(); // waits for shaping calls in flight
        try
        {
            if (_disposed) return;
            _disposed = true;
            lock (_fonts)
            {
                foreach (var font in _fonts.Values) font.Dispose();
                _fonts.Clear();
            }
        }
        finally
        {
            _lifetime.ExitWriteLock();
        }
    }

    private LoadedFont GetOrLoad(FontFace face)
    {
        lock (_fonts)
        {
            if (!_fonts.TryGetValue(face.Id, out var loaded))
            {
                loaded = LoadedFont.Load(face);
                _fonts.Add(face.Id, loaded);
            }

            return loaded;
        }
    }

    /// <summary>The native objects for one font face. Immutable after <see cref="Load"/>, hence shareable between threads.</summary>
    private sealed class LoadedFont : IDisposable
    {
        private readonly IntPtr _memory;
        private readonly Blob _blob;
        private readonly Face _face;

        private LoadedFont(IntPtr memory, Blob blob, Face face, Font font, FontMetrics metrics)
        {
            _memory = memory;
            _blob = blob;
            _face = face;
            Font = font;
            Metrics = metrics;
            UnitsPerEm = metrics.UnitsPerEm;
            GlyphCount = face.GlyphCount;
        }

        public Font Font { get; }

        public FontMetrics Metrics { get; }

        public int UnitsPerEm { get; }

        public int GlyphCount { get; }

        public static LoadedFont Load(FontFace source)
        {
            // FontFace always wraps its own array, so this never copies; the single copy is the one into native memory.
            if (!MemoryMarshal.TryGetArray(source.Data, out var data) || data.Array is null)
            {
                data = new ArraySegment<byte>(source.Data.ToArray());
            }

            var memory = Marshal.AllocHGlobal(data.Count);
            Blob? blob = null;
            Face? face = null;
            Font? font = null;
            try
            {
                Marshal.Copy(data.Array!, data.Offset, memory, data.Count);

                blob = new Blob(memory, data.Count, MemoryMode.ReadOnly);
                blob.MakeImmutable();
                face = new Face(blob, source.FaceIndex);
                if (face.GlyphCount <= 0 || face.UnitsPerEm <= 0)
                {
                    throw new ArgumentException($"The data of font {source.Id} is not a usable TrueType/OpenType face.", nameof(source));
                }

                face.MakeImmutable();
                font = new Font(face);
                font.SetFunctionsOpenType();                   // glyph lookup, advances and extents from the font's own tables
                font.SetScale(face.UnitsPerEm, face.UnitsPerEm); // => every result is in font design units

                // Configuration is complete. From here on the font is shared between threads, so it must never change
                // again; HarfBuzz enforces that once told. (The binding has no wrapper for this call.)
                NativeMethods.hb_font_make_immutable(font.Handle);
                if (NativeMethods.hb_font_is_immutable(font.Handle) == 0)
                {
                    throw new InvalidOperationException("HarfBuzz did not make the font immutable; it must not be shared.");
                }

                font.TryGetHorizontalFontExtents(out var extents);
                var metrics = new FontMetrics(face.UnitsPerEm, extents.Ascender, -extents.Descender, extents.LineGap);

                return new LoadedFont(memory, blob, face, font, metrics);
            }
            catch
            {
                font?.Dispose();
                face?.Dispose();
                blob?.Dispose();
                Marshal.FreeHGlobal(memory);
                throw;
            }
        }

        public void Dispose()
        {
            // Native objects first, in reverse order of creation; the memory they read from last.
            Font.Dispose();
            _face.Dispose();
            _blob.Dispose();
            Marshal.FreeHGlobal(_memory);
        }
    }

    private static class NativeMethods
    {
        // The binding does not expose the native version; the symbol is exported by the same native library.
        [DllImport("libHarfBuzzSharp", CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr hb_version_string();

        [DllImport("libHarfBuzzSharp", CallingConvention = CallingConvention.Cdecl)]
        internal static extern void hb_font_make_immutable(IntPtr font);

        [DllImport("libHarfBuzzSharp", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int hb_font_is_immutable(IntPtr font);
    }
}
