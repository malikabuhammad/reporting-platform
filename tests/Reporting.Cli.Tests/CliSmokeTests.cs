using UglyToad.PdfPig;
using static Reporting.Cli.Tests.Support.CliTestSupport;

namespace Reporting.Cli.Tests;

/// <summary>
/// CLI-1 acceptance, at process level: the built tool, started as a user would start it.
///   reporting render --template samples/hello-report.json --output hello.pdf --font "Noto Naskh Arabic:bold=Amiri-Regular.ttf"
/// creates the PDF; an invalid template prints the schema error and returns non-zero. (Decision for CLI-1:
/// fonts are always given explicitly - there is no default font - so the acceptance command carries --font.)
/// </summary>
public class CliSmokeTests
{
    [Fact]
    public void The_milestone_command_writes_the_hello_world_pdf()
    {
        var output = Path.Combine(NewDirectory(), "hello.pdf");

        var (exit, stdout, stderr) = RunProcess("render", "--template", HelloReport, "--output", output, "--font", HelloFont);

        Assert.True(exit == 0, $"exit {exit}: {stderr}");
        Assert.Contains("wrote", stdout, StringComparison.Ordinal);
        using var pdf = PdfDocument.Open(output);
        var page = Assert.Single(pdf.GetPages());
        Assert.Equal((595.0, 842.0), (page.Width, page.Height));
        Assert.Contains('م', string.Concat(page.Letters.Select(l => l.Value)));
        Assert.Equal("HelloReport", pdf.Information.Title);
    }

    [Fact]
    public void An_invalid_template_prints_the_schema_error_and_returns_non_zero_without_writing_a_pdf()
    {
        var directory = NewDirectory();
        var template = WriteFile(directory, "invalid.json", """{ "schemaVersion": "1.0", "name": "Broken", "pages": [ { "size": { "width": 210 } } ] }""");
        var output = Path.Combine(directory, "out.pdf");

        var (exit, _, stderr) = RunProcess("render", "--template", template, "--output", output, "--font", HelloFont);

        Assert.Equal(1, exit);
        Assert.Contains("not a valid report definition", stderr, StringComparison.Ordinal);
        Assert.Contains("height", stderr, StringComparison.Ordinal); // the schema's own message
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void Verbose_output_names_the_native_library_versions()
    {
        var output = Path.Combine(NewDirectory(), "hello.pdf");

        var (exit, stdout, stderr) = RunProcess("render", "--template", HelloReport, "--output", output, "--font", HelloFont, "--verbose");

        Assert.True(exit == 0, $"exit {exit}: {stderr}");
        Assert.Contains("HarfBuzz native 14.2.1", stdout, StringComparison.Ordinal);
        Assert.Contains("Skia native", stdout, StringComparison.Ordinal);
        Assert.Contains("1 page(s), 1 font(s)", stdout, StringComparison.Ordinal);
    }
}
