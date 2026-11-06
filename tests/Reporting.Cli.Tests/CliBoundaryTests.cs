using System.Xml.Linq;
using Reporting.Text.HarfBuzz;

namespace Reporting.Cli.Tests;

/// <summary>
/// The CLI is the composition root (docs/architecture.md §4): the one place where the engine, the shaper and the PDF
/// exporter meet. Nothing references it, and as a deployment unit it supplies the Linux natives itself.
/// </summary>
public class CliBoundaryTests
{
    [Fact]
    public void The_cli_wires_the_engine_the_shaper_and_the_exporter_and_nothing_references_it()
    {
        var project = LoadProject("apps", "Reporting.Cli", "Reporting.Cli.csproj");

        Assert.Equal(
            ["Reporting.Engine.csproj", "Reporting.Export.Pdf.csproj", "Reporting.Schema.csproj", "Reporting.Text.HarfBuzz.csproj", "Reporting.Text.csproj"],
            ProjectReferences(project).Order(StringComparer.Ordinal));

        foreach (var other in Directory.GetFiles(Path.Combine(Root(), "src"), "*.csproj", SearchOption.AllDirectories))
        {
            Assert.DoesNotContain("Reporting.Cli.csproj", ProjectReferences(XDocument.Load(other)));
        }
    }

    [Fact]
    public void Argument_parsing_needs_no_package_only_the_linux_natives_are_referenced_at_their_bindings_versions()
    {
        var packages = LoadProject("apps", "Reporting.Cli", "Reporting.Cli.csproj").Descendants("PackageReference")
            .ToDictionary(p => (string)p.Attribute("Include")!, p => (string)p.Attribute("Version")!);
        var skia = LoadProject("src", "Reporting.Export.Pdf", "Reporting.Export.Pdf.csproj").Descendants("PackageReference")
            .Single(p => (string)p.Attribute("Include")! == "SkiaSharp");

        Assert.Equal(["HarfBuzzSharp.NativeAssets.Linux", "SkiaSharp.NativeAssets.Linux"], packages.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("[" + HarfBuzzTextShaper.ExpectedBindingVersion + "]", packages["HarfBuzzSharp.NativeAssets.Linux"]);
        Assert.Equal((string)skia.Attribute("Version")!, packages["SkiaSharp.NativeAssets.Linux"]);
    }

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
