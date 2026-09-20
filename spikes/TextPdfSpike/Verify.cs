using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Docnet.Core;
using Docnet.Core.Models;
using SkiaSharp;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace TextPdfSpike;

public sealed record Expected(string CaseId, string Logical, string Visual);

public static class Verify
{
    private const string XpdfPath = @"C:\Program Files\Git\mingw64\bin\pdftotext.exe";

    // ------------------------------------------------------------------ extraction

    public static Dictionary<string, string> ExtractAll(string pdfPath)
    {
        var result = new Dictionary<string, string>();
        result["PdfPig"] = Try(() =>
        {
            using var document = PdfDocument.Open(pdfPath);
            return string.Join("\n", document.GetPages().Select(p => ContentOrderTextExtractor.GetText(p)));
        });
        result["PDFium"] = Try(() =>
        {
            using var reader = DocLib.Instance.GetDocReader(pdfPath, new PageDimensions(1.0));
            using var page = reader.GetPageReader(0);
            return page.GetText();
        });
        if (File.Exists(XpdfPath))
        {
            result["xpdf"] = Try(() =>
            {
                var psi = new ProcessStartInfo(XpdfPath) { RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8, UseShellExecute = false };
                foreach (var a in new[] { "-enc", "UTF-8", pdfPath, "-" }) psi.ArgumentList.Add(a);
                using var process = Process.Start(psi)!;
                var text = process.StandardOutput.ReadToEnd();
                process.WaitForExit();
                return text;
            });
        }

        return result;

        static string Try(Func<string> f)
        {
            try { return f(); } catch (Exception ex) { return $"<<extractor failed: {ex.GetType().Name}: {ex.Message}>>"; }
        }
    }

    /// <summary>How usable is the extracted text for one expected line?</summary>
    public static (string Verdict, string BestLine, int Similarity) Classify(Expected expected, string extracted)
    {
        var text = StripControls(extracted);
        var logical = expected.Logical;

        if (Contains(text, logical, Spaces.Collapse, nfkc: false)) return ("LOGICAL (exact)", logical, 100);
        if (Contains(text, logical, Spaces.Remove, nfkc: false)) return ("LOGICAL (whitespace differs)", BestLine(text, logical).Line, 100);
        if (Contains(text, logical, Spaces.Remove, nfkc: true)) return ("LOGICAL after NFKC (presentation forms)", BestLine(text, logical).Line, 100);
        if (Contains(text, expected.Visual, Spaces.Remove, nfkc: true) && expected.Visual != logical)
            return ("VISUAL ORDER (reader must undo BiDi)", BestLine(text, expected.Visual).Line, 100);

        var (line, similarity) = BestLine(text, logical);
        return (similarity >= 90 ? "NEAR (minor loss/reordering)" : similarity >= 60 ? "DEGRADED" : "BROKEN", line, similarity);
    }

    /// <summary>Order-insensitive: what share of the expected characters is present in the best matching line?
    /// Separates "characters were lost" (no Unicode mapping) from "characters were merely reordered".</summary>
    public static int CharacterRecall(Expected expected, string extracted)
    {
        var wanted = Normalize(expected.Logical, Spaces.Remove, nfkc: true);
        if (wanted.Length == 0) return 100;

        // Best line by recall itself, so that a correctly mapped but reordered line is not penalised.
        var best = 0;
        foreach (var raw in StripControls(extracted).Split((char)10, StringSplitOptions.RemoveEmptyEntries))
        {
            var line = Normalize(raw, Spaces.Remove, nfkc: true);
            var available = line.GroupBy(c => c).ToDictionary(g => g.Key, g => g.Count());
            var found = 0;
            foreach (var c in wanted)
            {
                if (available.TryGetValue(c, out var n) && n > 0) { available[c] = n - 1; found++; }
            }

            // Do not reward a long unrelated line that happens to contain the letters.
            var score = (int)Math.Round(100.0 * found / Math.Max(wanted.Length, line.Length));
            best = Math.Max(best, score);
        }

        return best;
    }

    private enum Spaces { Collapse, Remove }

    private static bool Contains(string haystack, string needle, Spaces spaces, bool nfkc) =>
        Normalize(haystack, spaces, nfkc).Contains(Normalize(needle, spaces, nfkc), StringComparison.Ordinal);

    private static string Normalize(string s, Spaces spaces, bool nfkc)
    {
        // Extractors can emit lone surrogates / non-characters for glyphs without a Unicode mapping.
        var clean = new StringBuilder(s.Length);
        for (var i = 0; i < s.Length; i++)
        {
            if (char.IsSurrogatePair(s, i)) { clean.Append(s[i]).Append(s[++i]); }
            else if (char.IsSurrogate(s[i]) || s[i] >= 0xFFFE || s[i] == 0) clean.Append((char)0xFFFD);
            else clean.Append(s[i]);
        }

        s = clean.ToString();
        if (nfkc) s = s.Normalize(NormalizationForm.FormKC);
        return spaces == Spaces.Remove ? Regex.Replace(s, @"\s+", "") : Regex.Replace(s, @"\s+", " ").Trim();
    }

    private static string StripControls(string s) => Regex.Replace(s, "[\u200E\u200F\u202A-\u202E\u2066-\u2069\uFEFF]", "");

    private static (string Line, int Similarity) BestLine(string text, string target)
    {
        var wanted = Normalize(target, Spaces.Remove, nfkc: true);
        var best = ("", 0);
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var candidate = Normalize(line, Spaces.Remove, nfkc: true);
            var distance = Levenshtein(candidate, wanted);
            var similarity = (int)Math.Round(100.0 * (1 - (double)distance / Math.Max(candidate.Length, wanted.Length)));
            if (similarity > best.Item2) best = (line, similarity);
        }

        return best;
    }

    private static int Levenshtein(string a, string b)
    {
        var previous = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var current = new int[b.Length + 1];
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            }

            previous = current;
        }

        return previous[b.Length];
    }

    /// <summary>The characters of a line in the order their glyphs appear on the page, left to right.</summary>
    public static string VisualOrderText(ShapedLine line)
    {
        var sb = new StringBuilder();
        foreach (var run in line.Runs)
        {
            var seen = new HashSet<int>();
            for (var i = 0; i < run.Glyphs.Count; i++)
            {
                if (seen.Add(run.Glyphs[i].Cluster)) sb.Append(Diagnostics.ClusterChars(run, i, line.ParagraphText));
            }
        }

        return sb.ToString();
    }

    // ------------------------------------------------------------------ structure

    public static string Structure(string pdfPath)
    {
        var bytes = File.ReadAllBytes(pdfPath);
        var raw = Encoding.Latin1.GetString(bytes);
        int Count(string token) => Regex.Matches(raw, Regex.Escape(token) + @"(?![A-Za-z0-9])").Count;
        var baseFonts = Regex.Matches(raw, @"/BaseFont\s*/([^\s/\[\]<>()]+)").Select(m => m.Groups[1].Value).Distinct();
        var textObjects = Count("BT");
        return $"size {bytes.Length / 1024.0:F0} KB | BaseFont: {string.Join(", ", baseFonts.DefaultIfEmpty("(none visible / compressed)"))} | " +
               $"FontFile2 {Count("/FontFile2")} | FontFile3 {Count("/FontFile3")} | CIDFontType2 {Count("/CIDFontType2")} | Identity-H {Count("/Identity-H")} | " +
               $"ToUnicode {Count("/ToUnicode")} | ActualText (uncompressed only) {Count("/ActualText")}";
    }

    /// <summary>Counts operators inside the (decompressed) page content stream, via PdfPig.</summary>
    public static string ContentStats(string pdfPath)
    {
        try
        {
            using var document = PdfDocument.Open(pdfPath);
            var page = document.GetPage(1);
            var ops = page.Operations;
            int N(string name) => ops.Count(o => o.Operator == name);
            var fonts = page.Letters.Select(l => l.FontName).Distinct();
            var actualText = ops.Count(o => o.ToString()!.Contains("ActualText"));
            return $"letters {page.Letters.Count} | BT {N("BT")} | Tj {N("Tj")} | TJ {N("TJ")} | BDC {N("BDC")} | ops mentioning ActualText {actualText} | fonts used: {string.Join(", ", fonts)}";
        }
        catch (Exception ex)
        {
            return $"(content stats failed: {ex.Message})";
        }
    }

    public static string Sha256(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)))[..16];

    // ------------------------------------------------------------------ rasterise with PDFium (an engine independent of both candidates)

    public static void RasterizeWithPdfium(string pdfPath, string pngPath, double scale = 2.0)
    {
        using var reader = DocLib.Instance.GetDocReader(pdfPath, new PageDimensions(scale));
        using var page = reader.GetPageReader(0);
        int width = page.GetPageWidth(), height = page.GetPageHeight();
        var bgra = page.GetImage();

        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Unpremul));
        System.Runtime.InteropServices.Marshal.Copy(bgra, 0, bitmap.GetPixels(), bgra.Length);
        using var surface = SKSurface.Create(new SKImageInfo(width, height));
        surface.Canvas.Clear(SKColors.White);
        surface.Canvas.DrawBitmap(bitmap, 0, 0);
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(pngPath, data.ToArray());
    }
}
