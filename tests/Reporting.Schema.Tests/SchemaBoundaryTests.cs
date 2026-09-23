using System.Xml.Linq;

namespace Reporting.Schema.Tests;

/// <summary>
/// ADR-008: the report definition is the contract shared with designers, SDKs and the server, so it carries no engine
/// and no infrastructure code. Reporting.Schema references nothing but the .NET base class library - the one project in
/// the dependency diagram (docs/architecture.md) whose rule was not yet checked by a test.
/// </summary>
public class SchemaBoundaryTests
{
    [Fact]
    public void The_project_references_nothing()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Reporting.slnx"))) directory = directory.Parent;
        Assert.NotNull(directory);

        var project = XDocument.Load(Path.Combine(directory.FullName, "src", "Reporting.Schema", "Reporting.Schema.csproj"));

        Assert.Empty(project.Descendants("ProjectReference"));
        Assert.Empty(project.Descendants("PackageReference"));
    }

    [Fact]
    public void The_assembly_references_only_the_base_class_library()
    {
        var references = typeof(ReportDefinition).Assembly.GetReferencedAssemblies().Select(a => a.Name!).ToList();

        Assert.NotEmpty(references);
        Assert.All(references, name => Assert.True(
            name.StartsWith("System.", StringComparison.Ordinal) || name is "netstandard" or "mscorlib",
            $"Reporting.Schema references '{name}'. The input contract must not depend on the engine or on any library."));
    }
}
