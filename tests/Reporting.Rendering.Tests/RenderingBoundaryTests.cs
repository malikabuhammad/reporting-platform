using System.Reflection;
using System.Xml.Linq;

namespace Reporting.Rendering.Tests;

/// <summary>
/// Reporting.Rendering is the engine's output contract and must stay a LEAF: exporters reference it and nothing
/// else of ours. These tests make the rule mechanical (ADR-003, ADR-008, ADR-011).
/// </summary>
public class RenderingBoundaryTests
{
    private static readonly Assembly Rendering = typeof(RenderedDocument).Assembly;

    [Fact]
    public void The_project_references_nothing()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Reporting.slnx"))) directory = directory.Parent;
        var project = XDocument.Load(Path.Combine(directory!.FullName, "src", "Reporting.Rendering", "Reporting.Rendering.csproj"));

        Assert.Empty(project.Descendants("ProjectReference"));
        Assert.Empty(project.Descendants("PackageReference"));
    }

    [Fact]
    public void The_assembly_references_only_the_base_class_library()
    {
        var references = Rendering.GetReferencedAssemblies().Select(a => a.Name!).ToList();

        Assert.NotEmpty(references);
        Assert.All(references, name => Assert.True(
            name.StartsWith("System.", StringComparison.Ordinal) || name is "netstandard" or "mscorlib",
            $"Reporting.Rendering references '{name}'. No Schema, no Text, no HarfBuzz, no Skia, no PDF library."));
    }

    [Fact]
    public void Every_type_in_every_public_signature_is_ours_or_the_base_class_librarys()
    {
        const BindingFlags Public = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var foreign = new List<string>();

        foreach (var type in Rendering.GetExportedTypes())
        {
            var signatureTypes = type.GetMembers(Public).SelectMany(member => member switch
            {
                MethodBase method => method.GetParameters().Select(p => p.ParameterType).Append((method as MethodInfo)?.ReturnType ?? typeof(void)),
                PropertyInfo property => [property.PropertyType],
                FieldInfo field => [field.FieldType],
                _ => Enumerable.Empty<Type>(),
            });

            foreign.AddRange(signatureTypes.SelectMany(Flatten)
                .Where(t => t.Assembly != Rendering && !(t.Assembly.GetName().Name ?? "").StartsWith("System.", StringComparison.Ordinal))
                .Select(t => $"{type.Name} exposes {t.FullName}"));
        }

        Assert.Empty(foreign.Distinct());

        static IEnumerable<Type> Flatten(Type t) =>
            t.HasElementType ? Flatten(t.GetElementType()!) : t.IsGenericType ? t.GetGenericArguments().SelectMany(Flatten).Append(t) : [t];
    }

    [Fact]
    public void The_command_vocabulary_is_closed_and_is_exactly_these_three()
    {
        var commands = Rendering.GetExportedTypes().Where(t => t.IsSubclassOf(typeof(RenderCommand))).Select(t => t.Name).Order();

        Assert.Equal(["DrawGlyphRun", "DrawLine", "DrawRectangle"], commands);
        Assert.All(Rendering.GetExportedTypes().Where(t => t.IsSubclassOf(typeof(RenderCommand))), t => Assert.True(t.IsSealed));

        // Nobody outside the assembly can add a command: the base constructor is not accessible to them.
        var constructor = typeof(RenderCommand).GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance).Single();
        Assert.True(constructor.IsFamilyAndAssembly);
    }

    [Fact]
    public void There_is_no_serializer_and_no_file_format()
    {
        // RenderedDocument is an in-memory engine contract, unlike ReportDefinition. If this test starts failing,
        // someone is turning it into a persisted format - which needs a versioning decision first (ADR-011).
        var names = Rendering.GetTypes().Select(t => t.Name);

        Assert.DoesNotContain(names, n => n.Contains("Serializ", StringComparison.OrdinalIgnoreCase) || n.Contains("Json", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(Rendering.GetReferencedAssemblies(), a => a.Name == "System.Text.Json");
    }
}
