using System.Xml.Linq;
using Reporting.Text.HarfBuzz;

namespace Reporting.Export.Pdf.Tests;

/// <summary>
/// The exporter sees the output contract and SkiaSharp, nothing else (PDF-1, ADR-010 §3, ADR-017): it cannot reach the
/// schema, the text stack, layout or the engine, and it uses Skia as a glyph painter only. These tests make that
/// mechanical rather than a convention.
/// </summary>
public class PdfExportBoundaryTests
{
    [Fact]
    public void The_exporter_references_only_the_rendering_contract_and_an_exactly_pinned_skiasharp()
    {
        var project = LoadProject("src", "Reporting.Export.Pdf", "Reporting.Export.Pdf.csproj");

        Assert.Equal(["Reporting.Rendering.csproj"], ProjectReferences(project));
        var package = Assert.Single(project.Descendants("PackageReference"));
        Assert.Equal("SkiaSharp", (string)package.Attribute("Include")!);
        Assert.Equal("[" + SkiaVersion(project) + "]", (string)package.Attribute("Version")!);
    }

    [Fact]
    public void The_exporter_assembly_cannot_see_the_schema_the_text_stack_layout_or_the_engine()
    {
        var references = typeof(PdfExporter).Assembly.GetReferencedAssemblies().Select(a => a.Name!).ToList();

        Assert.All(references, name => Assert.True(
            name.StartsWith("System.", StringComparison.Ordinal) || name is "netstandard" or "mscorlib" or "Reporting.Rendering" or "SkiaSharp",
            $"Reporting.Export.Pdf references '{name}'. An exporter draws a RenderedDocument; it never sees a ReportDefinition, a shaper or layout."));
        Assert.Contains("Reporting.Rendering", references);
    }

    [Fact]
    public void Skia_is_a_glyph_painter_no_shaping_helper_and_no_font_lookup_by_name()
    {
        var forbidden = new[] { "SKShaper", "DrawShapedText", "SkiaSharp.HarfBuzz", "HarfBuzz", "FromFamilyName", "SKFontManager", "MatchCharacter", "DrawString" };
        foreach (var file in Directory.GetFiles(Path.Combine(Root(), "src", "Reporting.Export.Pdf"), "*.cs", SearchOption.AllDirectories)
                     .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)))
        {
            // Comments may name a forbidden API (to say it is not used); only code counts.
            var code = string.Join("\n", File.ReadAllLines(file).Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal)));
            foreach (var token in forbidden)
            {
                Assert.False(code.Contains(token, StringComparison.Ordinal), $"{Path.GetFileName(file)} uses {token}.");
            }
        }
    }

    [Fact]
    public void Nothing_in_src_references_the_exporter_and_the_lower_rules_are_unchanged()
    {
        Assert.Empty(ProjectReferences(LoadProject("src", "Reporting.Rendering", "Reporting.Rendering.csproj")));
        Assert.Empty(LoadProject("src", "Reporting.Rendering", "Reporting.Rendering.csproj").Descendants("PackageReference"));

        foreach (var project in Directory.GetFiles(Path.Combine(Root(), "src"), "*.csproj", SearchOption.AllDirectories))
        {
            Assert.DoesNotContain("Reporting.Export.Pdf.csproj", ProjectReferences(XDocument.Load(project)));
        }
    }

    [Fact]
    public void This_test_executable_supplies_both_linux_natives_at_their_bindings_versions()
    {
        var test = LoadProject("tests", "Reporting.Export.Pdf.Tests", "Reporting.Export.Pdf.Tests.csproj");
        var packages = test.Descendants("PackageReference").ToList();

        var skia = Assert.Single(packages, p => (string)p.Attribute("Include")! == "SkiaSharp.NativeAssets.Linux");
        Assert.Equal("[" + SkiaVersion(LoadProject("src", "Reporting.Export.Pdf", "Reporting.Export.Pdf.csproj")) + "]", (string)skia.Attribute("Version")!);

        var harfBuzz = Assert.Single(packages, p => (string)p.Attribute("Include")! == "HarfBuzzSharp.NativeAssets.Linux");
        Assert.Equal("[" + HarfBuzzTextShaper.ExpectedBindingVersion + "]", (string)harfBuzz.Attribute("Version")!);
    }

    private static string SkiaVersion(XDocument exporterProject) =>
        ((string)exporterProject.Descendants("PackageReference").Single(p => (string)p.Attribute("Include")! == "SkiaSharp").Attribute("Version")!).Trim('[', ']');

    private static IEnumerable<string> ProjectReferences(XDocument project) =>
        project.Descendants("ProjectReference").Select(p => Path.GetFileName(((string)p.Attribute("Include")!).Replace('\\', '/')));

    private static XDocument LoadProject(params string[] path) => XDocument.Load(Path.Combine([Root(), .. path]));

    private static string Root()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Reporting.slnx"))) directory = directory.Parent;
        Assert.NotNull(directory);
        return directory.FullName;
    }
}
