using System.Xml.Linq;
using Reporting.Text.HarfBuzz;

namespace Reporting.Layout.Tests;

/// <summary>
/// Reporting.Layout sits between the text layer and the rendered model and reaches both through their own neutral
/// types only: no shaping, font or PDF library, no package, and - until the report engine exists - not the report
/// schema either (ADR-008, ADR-010, docs/architecture.md §4). These tests make its part of the dependency diagram
/// mechanical.
/// </summary>
public class LayoutBoundaryTests
{
    [Fact]
    public void The_project_references_exactly_the_text_layer_and_the_rendered_model()
    {
        var project = LoadProject("src", "Reporting.Layout", "Reporting.Layout.csproj");

        var references = project.Descendants("ProjectReference").Select(p => Path.GetFileName(((string)p.Attribute("Include")!).Replace('\\', '/')));
        Assert.Equal(["Reporting.Rendering.csproj", "Reporting.Text.csproj"], references.Order());
        Assert.Empty(project.Descendants("PackageReference"));
    }

    [Fact]
    public void The_assembly_references_our_two_contracts_and_the_base_class_library_only()
    {
        var references = typeof(LineLayout).Assembly.GetReferencedAssemblies().Select(a => a.Name!).ToList();

        Assert.Contains("Reporting.Text", references);
        Assert.Contains("Reporting.Rendering", references);
        Assert.All(references, name => Assert.True(
            name.StartsWith("System.", StringComparison.Ordinal) || name is "netstandard" or "mscorlib" or "Reporting.Text" or "Reporting.Rendering",
            $"Reporting.Layout references '{name}'. No HarfBuzz, no Skia, no PDF library, no Schema: the shaper is handed in as an ITextShaper, and reports are read by a later layer."));
    }

    [Fact]
    public void This_test_executable_supplies_the_linux_native_library_at_the_bindings_version()
    {
        // It runs the real shaper in its integration tests, so like every executable that shapes text it brings the
        // Linux native HarfBuzz itself, at exactly the managed binding's version.
        var packages = LoadProject("tests", "Reporting.Layout.Tests", "Reporting.Layout.Tests.csproj").Descendants("PackageReference");

        var linux = Assert.Single(packages, p => (string)p.Attribute("Include")! == "HarfBuzzSharp.NativeAssets.Linux");
        Assert.Equal("[" + HarfBuzzTextShaper.ExpectedBindingVersion + "]", (string)linux.Attribute("Version")!);
    }

    private static XDocument LoadProject(params string[] path)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Reporting.slnx"))) directory = directory.Parent;
        Assert.NotNull(directory);
        return XDocument.Load(Path.Combine([directory.FullName, .. path]));
    }
}
