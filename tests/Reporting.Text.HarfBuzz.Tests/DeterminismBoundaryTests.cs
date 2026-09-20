using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using HarfBuzzSharp;
using Reporting.Text.Shaping;

namespace Reporting.Text.HarfBuzz.Tests;

/// <summary>
/// BiDi is ours and pinned to one Unicode version. Shaping is HarfBuzz's, and its results are reproducible only
/// for a pinned HarfBuzz and a pinned font. These tests pin the pin, and record - as executable facts - which
/// parts of shaping come from HarfBuzz's own Unicode data. See docs/text-layout.md, "Determinism boundary".
/// </summary>
public class DeterminismBoundaryTests
{
    // Two DIFFERENT versions, recorded and checked independently. The NuGet package version is the version of the
    // managed binding; the engine that actually shapes is the native library. A package revision may ship another
    // engine, and a deployment may load another native library than the package brought (that is exactly what
    // happens on Linux, where the application supplies it). Neither may be inferred from the other.

    [Fact]
    public void The_native_harfbuzz_engine_is_the_version_the_goldens_were_made_with()
    {
        Assert.Equal("14.2.1", HarfBuzzTextShaper.ExpectedNativeVersion);
        Assert.Equal(HarfBuzzTextShaper.ExpectedNativeVersion, HarfBuzzTextShaper.NativeVersion); // asked from the loaded native library
    }

    [Fact]
    public void The_managed_binding_is_the_version_the_code_was_written_against()
    {
        Assert.Equal("14.2.1.201", HarfBuzzTextShaper.ExpectedBindingVersion);
        Assert.Equal(HarfBuzzTextShaper.ExpectedBindingVersion, HarfBuzzTextShaper.BindingVersion); // asked from the loaded managed assembly
    }

    [Fact]
    public void The_library_pins_the_managed_binding_exactly_and_brings_no_native_asset_package()
    {
        var packages = Packages(Path.Combine("src", "Reporting.Text.HarfBuzz", "Reporting.Text.HarfBuzz.csproj"));

        // Exactly one package: the managed binding, pinned with "[x]" = this version and no other.
        var binding = Assert.Single(packages);
        Assert.Equal("HarfBuzzSharp", binding.Id);
        Assert.Equal("[" + HarfBuzzTextShaper.ExpectedBindingVersion + "]", binding.Version);

        // Native runtime assets are a DEPLOYMENT concern: executables reference them, never this library.
        Assert.DoesNotContain(packages, p => p.Id.Contains("NativeAssets", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void A_deployed_executable_supplies_the_linux_native_library_at_the_same_version()
    {
        // This test project is the first "executable" that uses the shaper, so it demonstrates the deployment rule
        // that Reporting.Cli / Reporting.Server will follow: reference HarfBuzzSharp.NativeAssets.Linux yourself, at
        // exactly the binding's version. (Windows and macOS natives arrive through the HarfBuzzSharp package.)
        var packages = Packages(Path.Combine("tests", "Reporting.Text.HarfBuzz.Tests", "Reporting.Text.HarfBuzz.Tests.csproj"));

        var linux = Assert.Single(packages, p => p.Id == "HarfBuzzSharp.NativeAssets.Linux");
        Assert.Equal("[" + HarfBuzzTextShaper.ExpectedBindingVersion + "]", linux.Version);
    }

    private static List<(string Id, string Version)> Packages(string relativeProjectPath) =>
        [.. XDocument.Load(Path.Combine(RepositoryRoot(), relativeProjectPath)).Descendants("PackageReference")
            .Select(p => ((string)p.Attribute("Include")!, (string)p.Attribute("Version")!))];

    [Fact]
    public void Harfbuzz_uses_its_own_unicode_data_not_ours()
    {
        // FACT 1 - script inference: HarfBuzz knows scripts from its built-in Unicode Character Database. It recognises
        // scripts first encoded in Unicode 16 and 17, so its data is at least that new - and it is NOT the 18.0.0 data
        // pinned under /unicode. The two are independent and may differ for recently encoded characters.
        var unicode = UnicodeFunctions.Default;
        Assert.Equal("Arab", unicode.GetScript(0x0627).ToString());
        Assert.Equal("Gara", unicode.GetScript(0x10D40).ToString()); // GARAY, Unicode 16
        Assert.Equal("Sidt", unicode.GetScript(0x10940).ToString()); // SIDETIC, Unicode 17

        // FACT 2 - bidi mirroring (UAX #9 rule L4) also comes from HarfBuzz's Unicode functions.
        Assert.Equal(0x0029, unicode.GetMirroring(0x0028)); // ( -> )
        Assert.Equal(0x232A, unicode.GetMirroring(0x2329)); // LEFT-POINTING ANGLE BRACKET -> RIGHT-POINTING ANGLE BRACKET
        Assert.Equal(0x0061, unicode.GetMirroring(0x0061)); // "a" has no mirror

        // FACT 3 - so do combining classes and canonical composition / decomposition, which HarfBuzz uses to reorder
        // marks and to find a glyph when the font has only the composed or only the decomposed form.
        Assert.Equal(230, (int)unicode.GetCombiningClass(0x0301));                       // COMBINING ACUTE ACCENT: above
        Assert.Equal(33, (int)unicode.GetCombiningClass(0x0651));                        // ARABIC SHADDA
        Assert.True(unicode.TryCompose(0x0065, 0x0301, out int composed) && composed == 0x00E9); // e + acute -> e-acute
        Assert.True(unicode.TryDecompose(0x0623, out int first, out int second) && first == 0x0627 && second == 0x0654); // ALEF WITH HAMZA ABOVE
    }

    [Fact]
    public void Harfbuzz_default_language_is_not_something_to_rely_on()
    {
        // HarfBuzz derives a "default language" from the process locale, and GuessSegmentProperties would use it.
        // The shaper never lets that happen: it always sets the language itself. (Note: in this binding the
        // Language GETTER on a buffer returns an empty value even after a set, so the shaper never reads it back.)
        using var buffer = new HarfBuzzSharp.Buffer { Language = new Language("ur") };
        Assert.True(string.IsNullOrEmpty(buffer.Language?.Name), "The binding's Language getter started working: the note in docs/text-layout.md can be updated.");
    }

    [Fact]
    public void No_harfbuzz_type_appears_in_any_public_api()
    {
        var harfBuzzAssembly = typeof(Font).Assembly;
        var offenders = new List<string>();

        foreach (var assembly in new[] { typeof(ITextShaper).Assembly, typeof(HarfBuzzTextShaper).Assembly })
        {
            foreach (var type in assembly.GetExportedTypes())
            {
                const BindingFlags Public = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
                var signatureTypes = type.GetMembers(Public).SelectMany(member => member switch
                {
                    MethodBase method => method.GetParameters().Select(p => p.ParameterType).Append((method as MethodInfo)?.ReturnType ?? typeof(void)),
                    PropertyInfo property => [property.PropertyType],
                    FieldInfo field => [field.FieldType],
                    EventInfo @event => [@event.EventHandlerType!],
                    _ => [],
                }).Append(type.BaseType ?? typeof(object)).Concat(type.GetInterfaces());

                offenders.AddRange(signatureTypes.SelectMany(Flatten).Where(t => t.Assembly == harfBuzzAssembly).Select(t => $"{type.FullName} exposes {t.FullName}"));
            }
        }

        Assert.Empty(offenders.Distinct());

        static IEnumerable<Type> Flatten(Type t) =>
            t.HasElementType ? Flatten(t.GetElementType()!) : t.IsGenericType ? t.GetGenericArguments().SelectMany(Flatten).Append(t) : [t];
    }

    [Fact]
    public void Project_references_follow_the_dependency_rule()
    {
        // Reporting.Text.HarfBuzz -> Reporting.Text, and nothing else of ours. Reporting.Text -> nothing at all.
        var harfBuzzProject = XDocument.Load(Path.Combine(RepositoryRoot(), "src", "Reporting.Text.HarfBuzz", "Reporting.Text.HarfBuzz.csproj"));
        var references = harfBuzzProject.Descendants("ProjectReference").Select(p => Path.GetFileName(((string)p.Attribute("Include")!).Replace('\\', '/'))).ToList();
        Assert.Equal(["Reporting.Text.csproj"], references);

        var textProject = XDocument.Load(Path.Combine(RepositoryRoot(), "src", "Reporting.Text", "Reporting.Text.csproj"));
        Assert.Empty(textProject.Descendants("PackageReference"));
        Assert.Empty(textProject.Descendants("ProjectReference"));

        var neutralReferences = typeof(ITextShaper).Assembly.GetReferencedAssemblies().Select(a => a.Name!);
        Assert.All(neutralReferences, name => Assert.False(Regex.IsMatch(name, "HarfBuzz|Skia|Pdf", RegexOptions.IgnoreCase), $"Reporting.Text references {name}"));
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Reporting.slnx"))) directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
