using System.Globalization;
using System.Text;

namespace Reporting.Export.Pdf;

/// <summary>
/// Dates in the PDF information dictionary, independent of the machine's time zone (ADR-017 §4).
///
/// THE PROBLEM (observed with SkiaSharp 4.152.1): Skia writes a date's digits as given but appends the offset of the
/// MACHINE's local time zone. Given 03:04:05 UTC on a machine at UTC+3 it writes "D:20260102030405+03'00'" - a
/// different instant, and different bytes on a machine in another zone, so the "same input, same bytes" rule would
/// depend on where the export runs.
///
/// THE FIX, EXPLICIT AND CHECKED: Skia is given the UTC digits; afterwards the 7-byte offset that follows exactly those
/// digits under the given key is overwritten with "+00'00'" - the same length, so no byte offset in the file (the
/// cross-reference table) moves. If Skia's output does not have exactly that shape, the export fails instead of
/// writing a date that might be wrong. A Skia upgrade that fixes or changes this is caught by the tests.
/// </summary>
internal static class PdfDates
{
    private const string Utc = "+00'00'";

    /// <summary>The value handed to Skia: the instant's UTC wall-clock digits.</summary>
    public static DateTime? ForSkia(DateTimeOffset? date) => date?.UtcDateTime;

    public static void WriteAsUtc(byte[] pdf, string key, DateTimeOffset date)
    {
        var digits = date.UtcDateTime.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        var prefix = Encoding.ASCII.GetBytes($"{key} (D:{digits}");

        var at = pdf.AsSpan().IndexOf(prefix);
        if (at < 0 || pdf.AsSpan(at + prefix.Length).IndexOf(prefix) >= 0)
        {
            throw new PdfExportException($"The PDF backend did not write {key} as expected (once, with the UTC digits {digits}); the date was not written.");
        }

        var offset = pdf.AsSpan(at + prefix.Length, Math.Min(Utc.Length, pdf.Length - at - prefix.Length));
        if (!IsOffset(offset))
        {
            throw new PdfExportException($"The PDF backend wrote {key} with an unexpected time-zone format; the date was not written.");
        }

        Encoding.ASCII.GetBytes(Utc).CopyTo(offset);
    }

    /// <summary>[+-]HH'mm' - the form Skia writes.</summary>
    private static bool IsOffset(ReadOnlySpan<byte> s) =>
        s.Length == 7 && (s[0] == '+' || s[0] == '-') && char.IsAsciiDigit((char)s[1]) && char.IsAsciiDigit((char)s[2])
        && s[3] == '\'' && char.IsAsciiDigit((char)s[4]) && char.IsAsciiDigit((char)s[5]) && s[6] == '\'';
}
