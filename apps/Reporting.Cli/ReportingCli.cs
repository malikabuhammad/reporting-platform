using Reporting.Engine;
using Reporting.Export.Pdf;
using Reporting.Schema;
using Reporting.Text.HarfBuzz;
using Reporting.Text.Shaping;
using SkiaVersion = SkiaSharp.SkiaSharpVersion;

namespace Reporting.Cli;

/// <summary>
/// <c>reporting render --template report.json --output report.pdf --font "Family[:bold][:italic]=file" ...</c>
///
/// Exit codes: 0 the PDF was written; 1 an input could not be used or the report could not be rendered or exported
/// (schema error, missing font, ...); 2 the command line is malformed. Messages go to standard error; nothing is written
/// to the output path unless the whole PDF was produced.
/// </summary>
public static class ReportingCli
{
    public const int Success = 0;
    public const int Failure = 1;
    public const int UsageError = 2;

    public const string Usage = """
        Usage:
          reporting render --template <report.json> --output <file.pdf> --font "<Family>[:bold][:italic]=<font file>" ... [--verbose]

          --template   the report definition (JSON)
          --output     the PDF to write
          --font       maps a style the report uses to a font file. Family is the report's fontFamily, exactly; add
                       :bold and/or :italic for those styles. Repeat for each style; repeating the same style adds
                       fallback fonts in order. There are no default fonts and no system fonts.
          --data       accepted, but data binding is not available yet
          --verbose    print the native library versions and what was rendered

        Example:
          reporting render --template samples/hello-report.json --output hello.pdf --font "Noto Naskh Arabic:bold=tests/assets/fonts/Amiri/Amiri-Regular.ttf"
        """;

    public static int Run(IReadOnlyList<string> args, TextWriter stdout, TextWriter stderr)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);

        if (args.Count == 0 || args[0] is "--help" or "-h" or "help")
        {
            (args.Count == 0 ? stderr : stdout).WriteLine(Usage);
            return args.Count == 0 ? UsageError : Success;
        }

        try
        {
            if (args[0] != "render") throw new UsageException($"Unknown command \"{args[0]}\". The only command is \"render\".");
            return Render(RenderArguments.Parse([.. args.Skip(1)]), stdout);
        }
        catch (UsageException e)
        {
            stderr.WriteLine($"error: {e.Message}");
            stderr.WriteLine();
            stderr.WriteLine(Usage);
            return UsageError;
        }
        catch (InputException e)
        {
            stderr.WriteLine($"error: {e.Message}");
            return Failure;
        }
        catch (ReportSchemaException e)
        {
            stderr.WriteLine($"error: the template is not a valid report definition: {e.Message}");
            return Failure;
        }
        catch (ReportRenderException e)
        {
            stderr.WriteLine($"error: the report cannot be rendered: {e.Message}");
            if (e.Message.Contains("font set", StringComparison.Ordinal))
            {
                stderr.WriteLine("hint: map every style the report uses with --font \"Family[:bold][:italic]=file\".");
            }

            return Failure;
        }
        catch (PdfExportException e)
        {
            stderr.WriteLine($"error: the PDF cannot be written: {e.Message}");
            return Failure;
        }
    }

    private static int Render(RenderArguments arguments, TextWriter stdout)
    {
        if (arguments.Data is not null)
        {
            throw new UsageException("--data is not supported yet: data binding arrives with EPIC 2. Render templates with literal text only.");
        }

        var report = ReportSerializer.Deserialize(ReadText(arguments.Template, "template"));
        using var shaper = new HarfBuzzTextShaper();
        var fontFiles = LoadFonts(arguments.Fonts, shaper);
        var fontSet = arguments.Fonts
            .GroupBy(f => (f.Family, f.Bold, f.Italic))
            .Select(g => new FontMapping(g.Key.Family, g.Key.Bold, g.Key.Italic, [.. g.Select(f => fontFiles[FullPath(f.Path)])]))
            .ToList();

        if (arguments.Verbose)
        {
            stdout.WriteLine($"HarfBuzz native {HarfBuzzTextShaper.NativeVersion} (binding {HarfBuzzTextShaper.ExpectedBindingVersion}); Skia native {SkiaVersion.Native}");
            foreach (var mapping in fontSet)
            {
                stdout.WriteLine($"font \"{mapping.Family}\"{(mapping.Bold ? " bold" : "")}{(mapping.Italic ? " italic" : "")}: {string.Join(", ", mapping.Fonts.Select(f => f.Id))}");
            }
        }

        var document = ReportEngine.Render(report, new ReportRenderContext(shaper, fontSet));
        var pdf = PdfExporter.Export(document, fontFiles.Values.Select(f => f.Data), new PdfExportOptions { Title = report.Name });

        try
        {
            File.WriteAllBytes(arguments.Output, pdf);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new InputException($"cannot write \"{arguments.Output}\": {e.Message}");
        }

        if (arguments.Verbose) stdout.WriteLine($"{document.Pages.Length} page(s), {document.FontResources.Length} font(s), {pdf.Length} bytes");
        stdout.WriteLine($"wrote {arguments.Output}");
        return Success;
    }

    /// <summary>
    /// Each distinct file once, by full path, in the order first named. Every file is loaded by the shaper here, before
    /// rendering: a file that is not a usable font is an input error naming the file - not a failure deep in layout, and
    /// not only when a style happens to use it.
    /// </summary>
    private static Dictionary<string, FontFace> LoadFonts(IReadOnlyList<FontArgument> fonts, HarfBuzzTextShaper shaper)
    {
        var loaded = new Dictionary<string, FontFace>(StringComparer.Ordinal);
        foreach (var font in fonts)
        {
            var path = FullPath(font.Path);
            if (loaded.ContainsKey(path)) continue;

            var bytes = ReadBytes(font.Path, "font");
            try
            {
                var face = new FontFace(bytes);
                shaper.GetFontMetrics(face);
                loaded.Add(path, face);
            }
            catch (Exception e) when (e is ArgumentException or FormatException or InvalidDataException)
            {
                throw new InputException($"\"{font.Path}\" is not a usable font file: {e.Message}");
            }
        }

        return loaded;
    }

    private static string FullPath(string path) => Path.GetFullPath(path);

    private static string ReadText(string path, string what) => Read(path, what, File.ReadAllText);

    private static byte[] ReadBytes(string path, string what) => Read(path, what, File.ReadAllBytes);

    private static T Read<T>(string path, string what, Func<string, T> read)
    {
        try
        {
            return read(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new InputException($"cannot read the {what} \"{path}\": {e.Message}");
        }
    }
}
