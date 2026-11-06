using System.Text;
using Reporting.Rendering;
using SkiaSharp;

namespace Reporting.Export.Pdf;

/// <summary>
/// <see cref="RenderedDocument"/> → PDF (PDF-1, ADR-010 §3, ADR-017). A PAINTER, not a typesetter: every glyph is
/// drawn with the font, at the size, colour and position layout gave it. Nothing is shaped, reordered, mirrored,
/// re-measured, re-spaced, re-broken or clipped here.
///
/// FONTS (ADR-017, the answer to ADR-011's open question): the document holds font IDENTITIES; the caller hands in
/// the font FILES next to it. Each of <see cref="RenderedDocument.FontResources"/> is resolved to the file whose
/// SHA-256 it names (<see cref="FontResourceId.Matches"/>), and its face is loaded from those bytes - never by family
/// name, never from the operating system. A missing font is an error, not a fallback. Unused files are ignored.
///
/// TEXT LAYER: each glyph run is drawn with its original logical characters and its cluster map, so PDF readers can
/// recover the characters behind contextual Arabic forms and ligatures (Skia writes ToUnicode / ActualText from it).
///
/// Stateless and thread-safe: one document may be exported from several threads at once.
/// </summary>
public static class PdfExporter
{
    /// <summary>Writes the PDF and returns its bytes.</summary>
    public static byte[] Export(RenderedDocument document, IEnumerable<ReadOnlyMemory<byte>> fontFiles, PdfExportOptions? options = null)
    {
        using var output = new MemoryStream();
        Export(document, fontFiles, output, options);
        return output.ToArray();
    }

    /// <summary>Writes the PDF to <paramref name="output"/> (left open). Everything is validated before the first byte is written.</summary>
    public static void Export(RenderedDocument document, IEnumerable<ReadOnlyMemory<byte>> fontFiles, Stream output, PdfExportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(fontFiles);
        ArgumentNullException.ThrowIfNull(output);
        options ??= PdfExportOptions.Default;

        if (document.Pages.IsEmpty)
        {
            throw new PdfExportException("The document has no pages, and a PDF must have at least one. What to do with an empty report is the caller's decision.");
        }

        RejectUnsupportedCommands(document);

        var typefaces = ResolveTypefaces(document, [.. fontFiles]);
        byte[] pdf;
        try
        {
            CheckGlyphIds(document, typefaces);
            using var buffer = new MemoryStream();
            Write(document, typefaces, buffer, options);
            pdf = buffer.ToArray();
        }
        finally
        {
            foreach (var typeface in typefaces.Values) typeface.Dispose();
        }

        if (options.Created is { } created) PdfDates.WriteAsUtc(pdf, "/CreationDate", created);
        if (options.Modified is { } modified) PdfDates.WriteAsUtc(pdf, "/ModDate", modified);
        output.Write(pdf);
    }

    // ------------------------------------------------------------------ validation

    /// <summary>PDF-1 exports text. Lines and rectangles exist in the model but are out of scope ("vector shapes"): refused, never silently skipped.</summary>
    private static void RejectUnsupportedCommands(RenderedDocument document)
    {
        for (var p = 0; p < document.Pages.Length; p++)
        {
            foreach (var command in document.Pages[p].Commands)
            {
                if (command is not DrawGlyphRun)
                {
                    throw new PdfExportException($"Page {p + 1} contains a {command.GetType().Name}. This exporter draws glyph runs only (PDF-1); lines and rectangles are not supported yet.");
                }
            }
        }
    }

    private static Dictionary<FontResourceId, SKTypeface> ResolveTypefaces(RenderedDocument document, ReadOnlyMemory<byte>[] fontFiles)
    {
        var typefaces = new Dictionary<FontResourceId, SKTypeface>();
        try
        {
            foreach (var id in document.FontResources)
            {
                var file = Array.FindIndex(fontFiles, f => id.Matches(f.Span));
                if (file < 0)
                {
                    throw new PdfExportException($"No font file was supplied for {id}. The document's glyph ids belong to exactly that font file (by SHA-256); supply it - no other font can be substituted.");
                }

                using var data = SKData.CreateCopy(fontFiles[file].Span);
                var typeface = SKTypeface.FromData(data, id.FaceIndex)
                    ?? throw new PdfExportException($"The font file for {id} could not be loaded, or has no face {id.FaceIndex}.");
                typefaces.Add(id, typeface);
            }

            return typefaces;
        }
        catch
        {
            foreach (var typeface in typefaces.Values) typeface.Dispose();
            throw;
        }
    }

    /// <summary>Skia would draw an out-of-range glyph id as nothing, silently. A glyph id outside the font means the run was shaped with another font: an error.</summary>
    private static void CheckGlyphIds(RenderedDocument document, Dictionary<FontResourceId, SKTypeface> typefaces)
    {
        for (var p = 0; p < document.Pages.Length; p++)
        {
            foreach (var run in document.Pages[p].Commands.OfType<DrawGlyphRun>())
            {
                var glyphCount = typefaces[run.Font].GlyphCount;
                foreach (var glyph in run.Glyphs)
                {
                    if (glyph.GlyphId >= glyphCount)
                    {
                        throw new PdfExportException($"Page {p + 1}: glyph {glyph.GlyphId} does not exist in {run.Font}, which has {glyphCount} glyphs.");
                    }
                }
            }
        }
    }

    // ------------------------------------------------------------------ writing

    private static void Write(RenderedDocument document, Dictionary<FontResourceId, SKTypeface> typefaces, Stream output, PdfExportOptions options)
    {
        var metadata = new SKDocumentPdfMetadata
        {
            Title = options.Title ?? "",
            Creation = PdfDates.ForSkia(options.Created),
            Modified = PdfDates.ForSkia(options.Modified),
        };

        var fonts = new Dictionary<(FontResourceId, double), SKFont>();
        try
        {
            using var stream = new SKManagedWStream(output, disposeManagedStream: false);
            using var pdf = SKDocument.CreatePdf(stream, metadata)
                ?? throw new PdfExportException("Skia could not create a PDF document.");
            using var paint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill };

            foreach (var page in document.Pages)
            {
                // Skia's canvas has the RenderedDocument's coordinate system - points, origin top-left, Y down - and
                // its PDF backend flips to PDF user space itself. No transformation is applied here.
                var canvas = pdf.BeginPage((float)page.Width, (float)page.Height);
                foreach (var run in page.Commands.Cast<DrawGlyphRun>())
                {
                    var key = (run.Font, run.FontSize);
                    if (!fonts.TryGetValue(key, out var font))
                    {
                        font = NewFont(typefaces[run.Font], run.FontSize);
                        fonts.Add(key, font);
                    }

                    paint.Color = new SKColor(run.Color.R, run.Color.G, run.Color.B, run.Color.A);
                    using var blob = BuildBlob(run, font);
                    canvas.DrawText(blob, (float)run.OriginX, (float)run.OriginY, paint);
                }

                pdf.EndPage();
            }

            pdf.Close();
        }
        finally
        {
            foreach (var font in fonts.Values) font.Dispose();
        }
    }

    /// <summary>
    /// The glyph painter's font: no hinting, linear metrics, subpixel positioning - glyphs go exactly where layout put
    /// them, and Skia must not snap or adjust them.
    /// </summary>
    private static SKFont NewFont(SKTypeface typeface, double size) => new(typeface, (float)size)
    {
        Subpixel = true,
        LinearMetrics = true,
        Hinting = SKFontHinting.None,
        Edging = SKFontEdging.Antialias,
    };

    /// <summary>
    /// One positioned text run: glyph ids, positions relative to the run's origin (final, from layout), the run's
    /// characters as UTF-8 and, per glyph, the UTF-8 byte offset of its cluster in those characters.
    /// </summary>
    private static SKTextBlob BuildBlob(DrawGlyphRun run, SKFont font)
    {
        var text = run.GetSourceString();
        var utf8 = Encoding.UTF8.GetBytes(text);
        var byteOffsets = Utf8Offsets(text);

        var glyphs = run.Glyphs;
        using var builder = new SKTextBlobBuilder();
        var buffer = builder.AllocatePositionedTextRun(font, glyphs.Length, utf8.Length);
        var ids = buffer.Glyphs;
        var positions = buffer.Positions;
        var clusters = buffer.Clusters;
        for (var i = 0; i < glyphs.Length; i++)
        {
            ids[i] = (ushort)glyphs[i].GlyphId;
            positions[i] = new SKPoint((float)glyphs[i].X, (float)glyphs[i].Y);
            clusters[i] = (uint)byteOffsets[glyphs[i].Cluster - run.SourceStart];
        }

        utf8.CopyTo(buffer.Text);
        return builder.Build()
            ?? throw new PdfExportException("Skia could not build a text blob for a glyph run.");
    }

    /// <summary>
    /// The UTF-8 byte offset of every UTF-16 index of <paramref name="text"/> (and of its end). A surrogate pair is one
    /// code point of 4 bytes; an unpaired surrogate is encoded as U+FFFD (3 bytes), exactly as Encoding.UTF8.GetBytes
    /// does, so offsets and bytes agree. Clusters never point at the low half of a pair (DrawGlyphRun guarantees it).
    /// </summary>
    internal static int[] Utf8Offsets(string text)
    {
        var offsets = new int[text.Length + 1];
        var i = 0;
        while (i < text.Length)
        {
            var units = char.IsSurrogatePair(text, i) ? 2 : 1;
            var next = offsets[i] + Encoding.UTF8.GetByteCount(text.AsSpan(i, units));
            if (units == 2) offsets[i + 1] = next;
            offsets[i + units] = next;
            i += units;
        }

        return offsets;
    }
}
