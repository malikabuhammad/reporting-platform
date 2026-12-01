namespace Reporting.Cli;

/// <summary>
/// One <c>--font</c> value: <c>Family[:bold][:italic]=path</c>. The family is the schema's <c>fontFamily</c>, compared
/// exactly; the flags select the style it serves. Several values for the same (family, bold, italic) form that style's
/// fallback list, in the order given (ADR-016: an explicit font set, no lookup by name, no default font).
/// </summary>
internal sealed record FontArgument(string Family, bool Bold, bool Italic, string Path)
{
    public static FontArgument Parse(string value)
    {
        var equals = value.IndexOf('=');
        if (equals <= 0 || equals == value.Length - 1)
        {
            throw new UsageException($"--font \"{value}\": expected Family[:bold][:italic]=path, e.g. --font \"Noto Naskh Arabic:bold=fonts/Amiri-Regular.ttf\".");
        }

        var parts = value[..equals].Split(':');
        var family = parts[0];
        if (family.Trim().Length == 0) throw new UsageException($"--font \"{value}\": the family name is empty.");

        bool bold = false, italic = false;
        foreach (var flag in parts.Skip(1))
        {
            switch (flag)
            {
                case "bold" when !bold: bold = true; break;
                case "italic" when !italic: italic = true; break;
                default: throw new UsageException($"--font \"{value}\": unknown or repeated style \"{flag}\"; the styles are \"bold\" and \"italic\".");
            }
        }

        var path = value[(equals + 1)..];
        if (string.IsNullOrWhiteSpace(path)) throw new UsageException($"--font \"{value}\": the font file path is empty.");

        return new FontArgument(family, bold, italic, path);
    }
}

/// <summary>The arguments of <c>reporting render</c>, parsed and checked for form (not yet for content).</summary>
internal sealed record RenderArguments(string Template, string Output, IReadOnlyList<FontArgument> Fonts, string? Data, bool Verbose)
{
    public static RenderArguments Parse(IReadOnlyList<string> args)
    {
        string? template = null, output = null, data = null;
        var fonts = new List<FontArgument>();
        var verbose = false;

        for (var i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--template": template = Single(template, "--template", Value(args, ref i)); break;
                case "--output": output = Single(output, "--output", Value(args, ref i)); break;
                case "--data": data = Single(data, "--data", Value(args, ref i)); break;
                case "--font": fonts.Add(FontArgument.Parse(Value(args, ref i))); break;
                case "--verbose": verbose = true; break;
                default: throw new UsageException($"Unknown argument \"{args[i]}\".");
            }
        }

        if (template is null) throw new UsageException("--template <file> is required.");
        if (output is null) throw new UsageException("--output <file.pdf> is required.");
        return new RenderArguments(template, output, fonts, data, verbose);
    }

    /// <summary>The value after an option. Missing, another option, or blank ("" or spaces - no file has that name) is a usage error.</summary>
    private static string Value(IReadOnlyList<string> args, ref int i)
    {
        var option = args[i];
        if (i + 1 >= args.Count || args[i + 1].StartsWith("--", StringComparison.Ordinal) || string.IsNullOrWhiteSpace(args[i + 1]))
        {
            throw new UsageException($"{option} needs a value.");
        }

        return args[++i];
    }

    private static string Single(string? existing, string name, string value) =>
        existing is null ? value : throw new UsageException($"{name} was given twice.");
}

/// <summary>The command line is malformed: print the message and the usage, exit 2.</summary>
internal sealed class UsageException(string message) : Exception(message);

/// <summary>The command line is well-formed but an input cannot be used (a file is missing, unreadable, or not a font): exit 1.</summary>
internal sealed class InputException(string message) : Exception(message);
