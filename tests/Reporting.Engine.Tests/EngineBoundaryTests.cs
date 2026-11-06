using System.Xml.Linq;
using Reporting.Text.HarfBuzz;

namespace Reporting.Engine.Tests;

/// <summary>
/// Reporting.Engine is the composition boundary between the report schema and the rendering pipeline
/// (docs/architecture.md §4, ADR-016). It references the four contracts - Schema, Text, Layout, Rendering - and nothing
/// else; nothing below it may reference it, and the lower layers keep their own rules. These tests make that mechanical.
/// </summary>
public class EngineBoundaryTests
{
    [Fact]
    public void The_engine_references_exactly_schema_text_layout_and_rendering()
    {
        var project = LoadProject("src", "Reporting.Engine", "Reporting.Engine.csproj");

        Assert.Equal(["Reporting.Layout.csproj", "Reporting.Rendering.csproj", "Reporting.Schema.csproj", "Reporting.Text.csproj"], ProjectReferences(project).Order());
        Assert.Empty(project.Descendants("PackageReference"));
    }

    [Fact]
    public void The_engine_assembly_references_our_contracts_and_the_base_class_library_only()
    {
        var references = typeof(ReportEngine).Assembly.GetReferencedAssemblies().Select(a => a.Name!).ToList();

        Assert.All(references, name => Assert.True(
            name.StartsWith("System.", StringComparison.Ordinal) || name is "netstandard" or "mscorlib"
                or "Reporting.Schema" or "Reporting.Text" or "Reporting.Layout" or "Reporting.Rendering",
            $"Reporting.Engine references '{name}'. No HarfBuzz, no Skia, no PDF library: the shaper and fonts are handed in by the host."));
    }

    [Fact]
    public void No_lower_layer_references_the_engine_and_the_lower_rules_are_unchanged()
    {
        Assert.Empty(ProjectReferences(LoadProject("src", "Reporting.Schema", "Reporting.Schema.csproj")));
        Assert.Empty(ProjectReferences(LoadProject("src", "Reporting.Text", "Reporting.Text.csproj")));
        Assert.Empty(ProjectReferences(LoadProject("src", "Reporting.Rendering", "Reporting.Rendering.csproj")));
        Assert.Equal(["Reporting.Rendering.csproj", "Reporting.Text.csproj"], ProjectReferences(LoadProject("src", "Reporting.Layout", "Reporting.Layout.csproj")).Order());
        Assert.Equal(["Reporting.Text.csproj"], ProjectReferences(LoadProject("src", "Reporting.Text.HarfBuzz", "Reporting.Text.HarfBuzz.csproj")));

        foreach (var project in Directory.GetFiles(Path.Combine(Root(), "src"), "*.csproj", SearchOption.AllDirectories))
        {
            Assert.DoesNotContain("Reporting.Engine.csproj", ProjectReferences(XDocument.Load(project)));
        }
    }

    [Fact]
    public void This_test_executable_supplies_the_linux_native_library_at_the_bindings_version()
    {
        var packages = LoadProject("tests", "Reporting.Engine.Tests", "Reporting.Engine.Tests.csproj").Descendants("PackageReference");

        var linux = Assert.Single(packages, p => (string)p.Attribute("Include")! == "HarfBuzzSharp.NativeAssets.Linux");
        Assert.Equal("[" + HarfBuzzTextShaper.ExpectedBindingVersion + "]", (string)linux.Attribute("Version")!);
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
