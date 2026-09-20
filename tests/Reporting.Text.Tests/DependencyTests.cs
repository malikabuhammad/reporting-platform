using System.Xml.Linq;
using Reporting.Text.Bidi;

namespace Reporting.Text.Tests;

/// <summary>
/// ADR-008 / ADR-010: the text algorithms are pure managed code. Reporting.Text may depend on the .NET base
/// class library and on nothing else - no SkiaSharp, HarfBuzzSharp, PDF library, ICU wrapper or spike code.
/// </summary>
public class DependencyTests
{
    [Fact]
    public void The_compiled_assembly_references_only_the_base_class_library()
    {
        var references = typeof(BidiResolver).Assembly.GetReferencedAssemblies().Select(a => a.Name!).ToList();

        Assert.NotEmpty(references);
        Assert.All(references, name => Assert.True(
            name.StartsWith("System.", StringComparison.Ordinal) || name is "netstandard" or "mscorlib",
            $"Reporting.Text references '{name}'. It must stay free of third-party and engine dependencies."));
    }

    [Fact]
    public void The_project_file_declares_no_package_or_project_references()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Reporting.slnx"))) directory = directory.Parent;
        Assert.NotNull(directory);

        var project = XDocument.Load(Path.Combine(directory.FullName, "src", "Reporting.Text", "Reporting.Text.csproj"));

        Assert.Empty(project.Descendants("PackageReference"));
        Assert.Empty(project.Descendants("ProjectReference"));
    }
}
