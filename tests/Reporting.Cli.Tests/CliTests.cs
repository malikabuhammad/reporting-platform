using Reporting.Text.Tests.Support;
using UglyToad.PdfPig;
using static Reporting.Cli.Tests.Support.CliTestSupport;
using static Reporting.Text.Tests.Support.SyntheticFont.CmapFormat;

namespace Reporting.Cli.Tests;

/// <summary>The tool in process: arguments, the font set built from --font, exit codes and messages.</summary>
public class CliTests
{
    // ------------------------------------------------------------------ success

    [Fact]
    public void The_same_command_writes_the_same_bytes()
    {
        var directory = NewDirectory();
        var first = Path.Combine(directory, "a.pdf");
        var second = Path.Combine(directory, "b.pdf");

        Assert.Equal(0, Run("render", "--template", HelloReport, "--output", first, "--font", HelloFont).Exit);
        Assert.Equal(0, Run("render", "--output", second, "--font", HelloFont, "--template", HelloReport).Exit); // any order

        Assert.Equal(File.ReadAllBytes(first), File.ReadAllBytes(second));
    }

    [Fact]
    public void Repeating_a_style_gives_it_fallback_fonts_in_order()
    {
        // Latin-only primary, Amiri as fallback: the Arabic of the sample can only come from the fallback.
        var directory = NewDirectory();
        var latin = Path.Combine(directory, "latin.ttf");
        File.WriteAllBytes(latin, SyntheticFont.Build(Format4, 2, (0x20, 0x7E)));
        var output = Path.Combine(directory, "hello.pdf");

        var (exit, stdout, stderr) = Run("render", "--template", HelloReport, "--output", output,
            "--font", $"Noto Naskh Arabic:bold={latin}", "--font", HelloFont, "--verbose");

        Assert.True(exit == 0, stderr);
        var latinId = new Text.Shaping.FontFace(File.ReadAllBytes(latin)).Id;
        var amiriId = new Text.Shaping.FontFace(File.ReadAllBytes(Amiri)).Id;
        Assert.Contains($"font \"Noto Naskh Arabic\" bold: {latinId}, {amiriId}", stdout, StringComparison.Ordinal); // primary, then fallback
        Assert.Contains("2 font(s)", stdout, StringComparison.Ordinal); // the document uses both: Latin from the primary, Arabic from the fallback
        using var pdf = PdfDocument.Open(output);
        Assert.Contains('م', string.Concat(pdf.GetPage(1).Letters.Select(l => l.Value)));
    }

    [Fact]
    public void One_font_file_may_serve_several_styles()
    {
        var directory = NewDirectory();
        var template = WriteFile(directory, "two.json", TwoStyles);
        var output = Path.Combine(directory, "two.pdf");

        var (exit, _, stderr) = Run("render", "--template", template, "--output", output,
            "--font", $"Naskh={Amiri}", "--font", $"Naskh:bold={Amiri}");

        Assert.True(exit == 0, stderr);
        using var pdf = PdfDocument.Open(output);
        Assert.Single(pdf.GetPage(1).Letters.Select(l => l.FontName).Distinct()); // the same file, embedded once
    }

    [Fact]
    public void Help_prints_the_usage_and_succeeds()
    {
        var (exit, stdout, _) = Run("--help");

        Assert.Equal(0, exit);
        Assert.Contains("reporting render --template", stdout, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ usage errors: exit 2

    [Theory]
    [InlineData(new string[0], "Usage")]
    [InlineData(new[] { "draw" }, "Unknown command \"draw\"")]
    [InlineData(new[] { "render", "--output", "x.pdf" }, "--template <file> is required")]
    [InlineData(new[] { "render", "--template", "x.json" }, "--output <file.pdf> is required")]
    [InlineData(new[] { "render", "--template" }, "--template needs a value")]
    [InlineData(new[] { "render", "--template", "--output", "x.pdf" }, "--template needs a value")]
    [InlineData(new[] { "render", "--template", "a.json", "--template", "b.json", "--output", "x.pdf" }, "--template was given twice")]
    [InlineData(new[] { "render", "--template", "a.json", "--output", "x.pdf", "--colour" }, "Unknown argument \"--colour\"")]
    [InlineData(new[] { "render", "--template", "a.json", "--output", "x.pdf", "--font", "Amiri.ttf" }, "expected Family[:bold][:italic]=path")]
    [InlineData(new[] { "render", "--template", "a.json", "--output", "x.pdf", "--font", ":bold=a.ttf" }, "the family name is empty")]
    [InlineData(new[] { "render", "--template", "a.json", "--output", "x.pdf", "--font", "A:heavy=a.ttf" }, "unknown or repeated style \"heavy\"")]
    [InlineData(new[] { "render", "--template", "a.json", "--output", "x.pdf", "--font", "A:bold:bold=a.ttf" }, "unknown or repeated style \"bold\"")]
    [InlineData(new[] { "render", "--template", "a.json", "--output", "x.pdf", "--data", "d.json" }, "--data is not supported yet")]
    [InlineData(new[] { "render", "--template", "", "--output", "x.pdf" }, "--template needs a value")]
    [InlineData(new[] { "render", "--template", "   ", "--output", "x.pdf" }, "--template needs a value")]
    [InlineData(new[] { "render", "--template", "a.json", "--output", "" }, "--output needs a value")]
    [InlineData(new[] { "render", "--template", "a.json", "--output", "x.pdf", "--font", "A=   " }, "the font file path is empty")]
    public void A_malformed_command_line_exits_2_with_a_message_and_the_usage(string[] args, string message)
    {
        var (exit, _, stderr) = Run(args);

        Assert.Equal(2, exit);
        Assert.Contains(message, stderr, StringComparison.Ordinal);
        Assert.Contains("Usage:", stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void Font_flags_are_parsed_exactly_and_the_family_keeps_its_spaces_and_case()
    {
        Assert.Equal(new FontArgument("Noto Naskh Arabic", true, true, "C:/f.ttf"), FontArgument.Parse("Noto Naskh Arabic:italic:bold=C:/f.ttf"));
        Assert.Equal(new FontArgument("amiri", false, false, "a=b.ttf"), FontArgument.Parse("amiri=a=b.ttf")); // the first '=' separates
    }

    // ------------------------------------------------------------------ input and render errors: exit 1, nothing written

    [Fact]
    public void A_style_without_a_font_exits_1_with_a_hint_and_no_default_font_is_used()
    {
        var output = Path.Combine(NewDirectory(), "hello.pdf");

        var (exit, _, stderr) = Run("render", "--template", HelloReport, "--output", output);

        Assert.Equal(1, exit);
        Assert.Contains("'Noto Naskh Arabic' (bold: True", stderr, StringComparison.Ordinal);
        Assert.Contains("hint: map every style", stderr, StringComparison.Ordinal);
        Assert.False(File.Exists(output));
    }

    [Fact]
    public void A_font_for_another_style_does_not_stand_in()
    {
        var output = Path.Combine(NewDirectory(), "hello.pdf");

        var (exit, _, stderr) = Run("render", "--template", HelloReport, "--output", output, "--font", $"Noto Naskh Arabic={Amiri}"); // regular, not bold

        Assert.Equal(1, exit);
        Assert.Contains("bold: True", stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void A_file_that_is_not_a_font_exits_1_naming_the_file()
    {
        var directory = NewDirectory();
        var notAFont = WriteFile(directory, "notes.txt", "not a font");

        var (exit, _, stderr) = Run("render", "--template", HelloReport, "--output", Path.Combine(directory, "x.pdf"), "--font", $"Noto Naskh Arabic:bold={notAFont}");

        Assert.Equal(1, exit);
        Assert.Contains("notes.txt\" is not a usable font file", stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_files_exit_1_naming_the_file()
    {
        var directory = NewDirectory();

        var template = Run("render", "--template", Path.Combine(directory, "missing.json"), "--output", Path.Combine(directory, "x.pdf"));
        var font = Run("render", "--template", HelloReport, "--output", Path.Combine(directory, "x.pdf"), "--font", $"A={Path.Combine(directory, "missing.ttf")}");

        Assert.Equal(1, template.Exit);
        Assert.Contains("cannot read the template", template.Error, StringComparison.Ordinal);
        Assert.Equal(1, font.Exit);
        Assert.Contains("cannot read the font", font.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void An_unwritable_output_exits_1()
    {
        var output = Path.Combine(NewDirectory(), "no-such-directory", "hello.pdf");

        var (exit, _, stderr) = Run("render", "--template", HelloReport, "--output", output, "--font", HelloFont);

        Assert.Equal(1, exit);
        Assert.Contains("cannot write", stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void A_report_the_engine_refuses_exits_1_with_the_engines_message()
    {
        var directory = NewDirectory();
        var template = WriteFile(directory, "empty.json", """{ "schemaVersion": "1.0", "name": "Empty", "pages": [] }""");

        var (exit, _, stderr) = Run("render", "--template", template, "--output", Path.Combine(directory, "x.pdf"));

        Assert.Equal(1, exit); // an empty report renders to no pages, and a PDF needs one
        Assert.Contains("the PDF cannot be written", stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void A_path_the_file_system_cannot_represent_exits_1_instead_of_crashing()
    {
        var directory = NewDirectory();

        var template = Run("render", "--template", "bad\0name.json", "--output", Path.Combine(directory, "x.pdf"));
        var output = Run("render", "--template", HelloReport, "--output", Path.Combine(directory, "bad\0name.pdf"), "--font", HelloFont);
        var font = Run("render", "--template", HelloReport, "--output", Path.Combine(directory, "x.pdf"), "--font", "Noto Naskh Arabic:bold=bad\0name.ttf");

        Assert.Equal((1, 1, 1), (template.Exit, output.Exit, font.Exit));
        Assert.Contains("cannot read the template", template.Error, StringComparison.Ordinal);
        Assert.Contains("is not a valid path", output.Error, StringComparison.Ordinal);
        Assert.Contains("is not a valid path", font.Error, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFileSystemEntries(directory));
    }

    [Fact]
    public void A_font_list_the_render_context_refuses_exits_1_with_its_reason()
    {
        var args = new List<string> { "render", "--template", HelloReport, "--output", Path.Combine(NewDirectory(), "x.pdf") };
        for (var i = 0; i <= 255; i++) args.AddRange(["--font", HelloFont]); // 256 fonts for one style; itemisation takes 255

        var (exit, _, stderr) = Run([.. args]);

        Assert.Equal(1, exit);
        Assert.Contains("the --font list cannot be used", stderr, StringComparison.Ordinal);
        Assert.Contains("At most 255 fonts", stderr, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ the output file: replaced whole, or not at all

    [Fact]
    public void An_existing_output_file_is_replaced_by_the_complete_pdf_and_no_temporary_file_is_left()
    {
        var directory = NewDirectory();
        var output = WriteFile(directory, "hello.pdf", "an older file");
        var reference = Path.Combine(NewDirectory(), "reference.pdf");
        Assert.Equal(0, Run("render", "--template", HelloReport, "--output", reference, "--font", HelloFont).Exit);

        var (exit, _, stderr) = Run("render", "--template", HelloReport, "--output", output, "--font", HelloFont);

        Assert.True(exit == 0, stderr);
        Assert.Equal(File.ReadAllBytes(reference), File.ReadAllBytes(output));
        Assert.Equal([output], Directory.GetFileSystemEntries(directory));
    }

    [Fact]
    public void When_the_pdf_cannot_be_put_in_place_the_target_is_untouched_and_no_temporary_file_is_left()
    {
        var directory = NewDirectory();
        var target = Directory.CreateDirectory(Path.Combine(directory, "taken.pdf")).FullName; // a directory where the file should go

        var (exit, _, stderr) = Run("render", "--template", HelloReport, "--output", target, "--font", HelloFont);

        Assert.Equal(1, exit);
        Assert.Contains("cannot write", stderr, StringComparison.Ordinal);
        Assert.True(Directory.Exists(target));
        Assert.Empty(Directory.GetFileSystemEntries(target));
        Assert.Equal([target], Directory.GetFileSystemEntries(directory)); // the complete PDF was written to a temporary file, then removed
    }

    [Fact]
    public void A_failed_render_leaves_an_existing_output_file_untouched()
    {
        var output = WriteFile(NewDirectory(), "hello.pdf", "the previous, good file");

        var (exit, _, _) = Run("render", "--template", HelloReport, "--output", output); // no --font: the engine refuses

        Assert.Equal(1, exit);
        Assert.Equal("the previous, good file", File.ReadAllText(output));
    }

    private const string TwoStyles = """
        {
          "schemaVersion": "1.0",
          "name": "TwoStyles",
          "pages": [
            {
              "size": { "width": 210, "height": 297 },
              "components": [
                { "type": "text", "name": "A", "position": { "x": 20, "y": 20 }, "size": { "width": 170, "height": 12 }, "text": "Regular",
                  "style": { "fontFamily": "Naskh", "fontSize": 12 } },
                { "type": "text", "name": "B", "position": { "x": 20, "y": 40 }, "size": { "width": 170, "height": 12 }, "text": "Bold",
                  "style": { "fontFamily": "Naskh", "fontSize": 12, "bold": true } }
              ]
            }
          ]
        }
        """;
}
