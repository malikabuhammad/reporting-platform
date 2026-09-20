using System.Diagnostics;
using Reporting.Text.Shaping;
using static Reporting.Text.HarfBuzz.Tests.TestData;

namespace Reporting.Text.HarfBuzz.Tests;

/// <summary>
/// Native resources have explicit owners (see HarfBuzzTextShaper). These tests pin the consequences: results
/// outlive the shaper, disposal is clean, the GC cannot pull memory from under HarfBuzz, and one shaper can be
/// shared by many threads. They are sanity checks, not benchmarks.
/// </summary>
public class ResourceOwnershipTests
{
    [Fact]
    public void Results_hold_nothing_native_and_outlive_the_shaper()
    {
        ShapedRun run;
        using (var shaper = new HarfBuzzTextShaper())
        {
            run = shaper.Shape(Rtl(ArabicSentence));
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();

        Assert.Equal(26, run.GlyphCount);
        Assert.Equal(8645, run.AdvanceX);
        Assert.Equal((0, 1), run.GetClusterRange(25));
    }

    [Fact]
    public void A_disposed_shaper_refuses_work_and_can_be_disposed_again()
    {
        var shaper = new HarfBuzzTextShaper();
        shaper.Shape(Ltr("abc"));

        shaper.Dispose();
        shaper.Dispose();

        Assert.Throws<ObjectDisposedException>(() => shaper.Shape(Ltr("abc")));
        Assert.Throws<ObjectDisposedException>(() => shaper.GetFontMetrics(Amiri));
        Assert.Throws<ObjectDisposedException>(() => shaper.TryGetGlyphBounds(Amiri, 1, out _));
    }

    [Fact]
    public void Garbage_collection_between_calls_cannot_invalidate_the_font()
    {
        // Regression guard for the TXT-1 access violation: font memory owned by the GC-managed binding was
        // collected while HarfBuzz still read from it. Here the shaper owns an unmanaged copy.
        using var shaper = new HarfBuzzTextShaper();
        var font = new FontFace(Amiri.Data.Span); // a font object nobody else references
        var expected = GlyphIds(shaper.Shape(Rtl(ArabicSentence) with { Font = font }));
        font = null;

        for (var i = 0; i < 50; i++)
        {
            _ = new byte[1_000_000]; // pressure
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();

            // Same content => same FontFace.Id => the already loaded native font is reused.
            Assert.Equal(expected, GlyphIds(shaper.Shape(Rtl(ArabicSentence) with { Font = new FontFace(Amiri.Data.Span) })));
        }
    }

    [Fact]
    public void One_shaper_is_safe_to_share_between_threads()
    {
        using var shaper = new HarfBuzzTextShaper();
        var requests = new[] { Rtl(ArabicSentence, "ar"), Ltr(LatinInvoice, "en"), Rtl(MuhammadWithMarks), Ltr("office") };

        // First use of the font happens concurrently too: loading is part of what must be thread-safe.
        var results = new ShapedGlyph[16][][];
        Parallel.For(0, 16, thread =>
        {
            results[thread] = new ShapedGlyph[requests.Length][];
            for (var iteration = 0; iteration < 500; iteration++)
            {
                for (var r = 0; r < requests.Length; r++)
                {
                    var glyphs = shaper.Shape(requests[r]).Glyphs.ToArray();
                    results[thread][r] ??= glyphs;
                    Assert.Equal(results[thread][r], glyphs);
                }
            }
        });

        using var reference = new HarfBuzzTextShaper();
        for (var r = 0; r < requests.Length; r++)
        {
            var expected = reference.Shape(requests[r]).Glyphs.ToArray();
            Assert.All(results, perThread => Assert.Equal(expected, perThread[r]));
        }
    }

    [Fact]
    public void Shapers_are_independent_of_each_other()
    {
        var first = new HarfBuzzTextShaper();
        using var second = new HarfBuzzTextShaper();
        var expected = GlyphIds(first.Shape(Rtl(ArabicSentence)));

        first.Dispose();

        Assert.Equal(expected, GlyphIds(second.Shape(Rtl(ArabicSentence)))); // same FontFace, second shaper has its own native copy
    }

    [Fact]
    public void Repeated_shaping_is_fast_enough_and_does_not_leak()
    {
        using var shaper = new HarfBuzzTextShaper();
        var request = Rtl(ArabicSentence, "ar");
        for (var i = 0; i < 2_000; i++) shaper.Shape(request); // warm up: JIT, font load, allocator

        using var process = Process.GetCurrentProcess();
        GC.Collect();
        process.Refresh();
        var before = process.PrivateMemorySize64;
        var stopwatch = Stopwatch.StartNew();

        const int Count = 100_000;
        for (var i = 0; i < Count; i++) shaper.Shape(request);

        stopwatch.Stop();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        process.Refresh();
        var grownMegabytes = (process.PrivateMemorySize64 - before) / (1024.0 * 1024.0);

        // One leaked native buffer per call would be well over 1 KB x 100,000 = 100+ MB.
        Assert.True(grownMegabytes < 40, $"private memory grew by {grownMegabytes:F1} MB over {Count} shaping calls");

        // A 26-character line took single-digit microseconds in the TXT-2 investigation. Anything near a
        // millisecond per call means something expensive (font load, native object per glyph) moved into the loop.
        var microsecondsPerCall = stopwatch.Elapsed.TotalMicroseconds / Count;
        Assert.True(microsecondsPerCall < 500, $"{microsecondsPerCall:F1} microseconds per shaping call");
    }
}
