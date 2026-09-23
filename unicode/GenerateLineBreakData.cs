// Generates src/Reporting.Text/LineBreaking/UnicodeLineBreakData.g.cs from the Unicode Character Database.
//
//   dotnet run unicode/GenerateLineBreakData.cs -- 18.0.0
//
// A single-file .NET app on purpose: a development-time tool, not part of the product or the solution.
// Procedure and update instructions: unicode/README.md

using System.Globalization;
using System.Text;

if (args.Length != 1)
{
    Console.Error.WriteLine("usage: dotnet run unicode/GenerateLineBreakData.cs -- <unicode version, e.g. 18.0.0>");
    return 1;
}

var version = args[0];
var repoRoot = FindRepoRoot();
var dataDir = Path.Combine(repoRoot, "unicode", version);
var outputPath = Path.Combine(repoRoot, "src", "Reporting.Text", "LineBreaking", "UnicodeLineBreakData.g.cs");
const int CodePointCount = 0x110000;

// Must match the numeric values of Reporting.Text.LineBreaking.LineBreakClass. (A test compares the generated table
// with DerivedLineBreak.txt by class NAME, so a disagreement between this list and the enum fails the build's tests.)
string[] shortNames =
[
    "AI", "AK", "AL", "AP", "AS", "B2", "BA", "BB", "BK", "CB", "CJ", "CL", "CM", "CP", "CR", "EB", "EM", "EX", "GL", "H2",
    "H3", "HH", "HL", "HY", "ID", "IN", "IS", "JL", "JT", "JV", "LF", "NL", "NS", "NU", "OP", "PO", "PR", "QU", "RI", "SA",
    "SG", "SP", "SY", "VF", "VI", "WJ", "XX", "ZW", "ZWJ",
];

// Must match the flag values of Reporting.Text.LineBreaking.UnicodeLineBreakData (each flag is verified by a test
// against its own source file).
const byte EastAsian = 1;             // East_Asian_Width is F, W or H: the $EastAsian set of UAX #14 (LB19a, LB30)
const byte ExtendedPictographic = 2;  // emoji-data.txt                                              (LB30b)
const byte Unassigned = 4;            // General_Category Cn                                          (LB30b)
const byte Mark = 8;                  // General_Category Mn or Mc                                    (LB1: SA)
const byte InitialPunctuation = 16;   // General_Category Pi                                          (LB15a, LB19)
const byte FinalPunctuation = 32;     // General_Category Pf                                          (LB15b, LB19)

// ---------------------------------------------------------------- property value names, and the guard against unknown classes
var aliasLines = File.ReadAllLines(Path.Combine(dataDir, "PropertyValueAliases.txt"));
ExpectHeader(aliasLines[0], $"PropertyValueAliases-{version}.txt");
var lineBreakShortOf = new Dictionary<string, string>(); // long name -> short name, for the @missing lines
var eastAsianShortOf = new Dictionary<string, string>();
var lineBreakValuesInFile = new HashSet<string>();
foreach (var line in aliasLines)
{
    var parts = line.Split('#')[0].Split(';').Select(p => p.Trim()).ToArray();
    if (parts.Length < 3) continue;
    if (parts[0] == "lb")
    {
        lineBreakValuesInFile.Add(parts[1]);
        foreach (var alias in parts.Skip(1)) lineBreakShortOf[alias] = parts[1];
    }
    else if (parts[0] == "ea")
    {
        foreach (var alias in parts.Skip(1)) eastAsianShortOf[alias] = parts[1];
    }
}

var unknownClasses = lineBreakValuesInFile.Except(shortNames).Order(StringComparer.Ordinal).ToList();
if (unknownClasses.Count > 0)
{
    throw new InvalidDataException($"Unicode {version} defines Line_Break classes this generator does not know: {string.Join(", ", unknownClasses)}. " +
        "A new class needs a decision in the algorithm (a rule that mentions it), not just a table entry.");
}

var missingClasses = shortNames.Except(lineBreakValuesInFile).ToList();
if (missingClasses.Count > 0) throw new InvalidDataException($"PropertyValueAliases.txt no longer lists the Line_Break classes {string.Join(", ", missingClasses)}.");

// ---------------------------------------------------------------- Line_Break (lb) for every code point
var lineBreakLines = File.ReadAllLines(Path.Combine(dataDir, "DerivedLineBreak.txt"));
ExpectHeader(lineBreakLines[0], $"DerivedLineBreak-{version}.txt");
var classes = new byte[CodePointCount];

// Pass 1: "@missing" lines give the defaults for code points that are not listed (unassigned code points in the
// ideographic blocks are ID, in the currency block PR, everywhere else XX). Ordered general -> specific; later lines win.
foreach (var line in lineBreakLines)
{
    const string marker = "# @missing:";
    if (!line.StartsWith(marker, StringComparison.Ordinal)) continue;
    var parts = line[marker.Length..].Split(';');
    Fill(classes, parts[0], ClassValue(parts[1].Trim()));
}

// Pass 2: explicit assignments override the defaults.
foreach (var line in lineBreakLines)
{
    var content = line.Split('#')[0];
    if (string.IsNullOrWhiteSpace(content)) continue;
    var parts = content.Split(';');
    Fill(classes, parts[0], ClassValue(parts[1].Trim()));
}

// ---------------------------------------------------------------- the flags the rules need besides the class
var flags = new byte[CodePointCount];

// East_Asian_Width: only "is F, W or H" matters to the rules. Defaults from @missing (Neutral everywhere, Wide in
// the ideographic blocks), then explicit values.
var eastAsianLines = File.ReadAllLines(Path.Combine(dataDir, "DerivedEastAsianWidth.txt"));
ExpectHeader(eastAsianLines[0], $"DerivedEastAsianWidth-{version}.txt");
var eastAsian = new string[CodePointCount];
foreach (var line in eastAsianLines)
{
    const string marker = "# @missing:";
    if (!line.StartsWith(marker, StringComparison.Ordinal)) continue;
    var parts = line[marker.Length..].Split(';');
    FillNames(eastAsian, parts[0], EastAsianValue(parts[1].Trim()));
}

foreach (var line in eastAsianLines)
{
    var content = line.Split('#')[0];
    if (string.IsNullOrWhiteSpace(content)) continue;
    var parts = content.Split(';');
    FillNames(eastAsian, parts[0], EastAsianValue(parts[1].Trim()));
}

for (var cp = 0; cp < CodePointCount; cp++)
{
    if (eastAsian[cp] is "F" or "W" or "H") flags[cp] |= EastAsian;
}

// Extended_Pictographic from emoji-data.txt (the file holds several properties; only this one is read).
var emojiLines = File.ReadAllLines(Path.Combine(dataDir, "emoji-data.txt"));
if (!emojiLines.Any(l => l.Contains($"# Version: {version}", StringComparison.Ordinal)))
{
    throw new InvalidDataException($"emoji-data.txt does not declare '# Version: {version}'. Wrong version folder?");
}

var pictographicCount = 0;
foreach (var line in emojiLines)
{
    var content = line.Split('#')[0];
    if (string.IsNullOrWhiteSpace(content)) continue;
    var parts = content.Split(';');
    if (parts[1].Trim() != "Extended_Pictographic") continue;
    FillFlag(parts[0], ExtendedPictographic);
    pictographicCount++;
}

if (pictographicCount == 0) throw new InvalidDataException("emoji-data.txt lists no Extended_Pictographic ranges.");

// General_Category, from the file already pinned for itemisation: Cn (LB30b), Mn/Mc (LB1), Pi and Pf (LB15a/b, LB19).
var categoryLines = File.ReadAllLines(Path.Combine(dataDir, "DerivedGeneralCategory.txt"));
ExpectHeader(categoryLines[0], $"DerivedGeneralCategory-{version}.txt");
foreach (var line in categoryLines)
{
    var content = line.Split('#')[0];
    if (string.IsNullOrWhiteSpace(content)) continue;
    var parts = content.Split(';');
    byte flag = parts[1].Trim() switch
    {
        "Cn" => Unassigned,
        "Mn" or "Mc" => Mark,
        "Pi" => InitialPunctuation,
        "Pf" => FinalPunctuation,
        _ => 0,
    };
    if (flag != 0) FillFlag(parts[0], flag);
}

// ---------------------------------------------------------------- write
var sb = new StringBuilder();
sb.AppendLine("// <auto-generated>");
sb.AppendLine($"//   Generated by unicode/GenerateLineBreakData.cs from the Unicode Character Database, version {version}:");
sb.AppendLine($"//     {lineBreakLines[0].TrimStart('#', ' ')}   ({lineBreakLines[1].TrimStart('#', ' ')})");
sb.AppendLine($"//     {eastAsianLines[0].TrimStart('#', ' ')}   ({eastAsianLines[1].TrimStart('#', ' ')})");
sb.AppendLine($"//     {emojiLines[0].TrimStart('#', ' ')}   ({emojiLines[1].TrimStart('#', ' ')})");
sb.AppendLine($"//     {categoryLines[0].TrimStart('#', ' ')}   ({categoryLines[1].TrimStart('#', ' ')})");
sb.AppendLine($"//     {aliasLines[0].TrimStart('#', ' ')}   ({aliasLines[1].TrimStart('#', ' ')})");
sb.AppendLine("//   DO NOT EDIT BY HAND. To update Unicode, follow unicode/README.md.");
sb.AppendLine("//   Unicode data is used under the Unicode License v3 (unicode/LICENSE-UNICODE.txt).");
sb.AppendLine("// </auto-generated>");
sb.AppendLine();
sb.AppendLine("namespace Reporting.Text.LineBreaking;");
sb.AppendLine();
sb.AppendLine("internal static partial class UnicodeLineBreakData");
sb.AppendLine("{");
sb.AppendLine($"    public const string UnicodeVersion = \"{version}\";");
sb.AppendLine();
AppendRanges("ClassRanges", "Line_Break (lb) for the whole code space as contiguous ranges: (range start << 8) | LineBreakClass.", classes, c => shortNames[c]);
AppendRanges("FlagRanges", "The other properties the rules need, as flags: (range start << 8) | flags. 1 = East_Asian_Width F/W/H, 2 = Extended_Pictographic, 4 = Cn, 8 = Mn/Mc, 16 = Pi, 32 = Pf.", flags, DescribeFlags);
sb.AppendLine("}");

Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
File.WriteAllText(outputPath, sb.ToString().ReplaceLineEndings("\n"), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
Console.WriteLine($"Unicode {version}: {shortNames.Length} Line_Break classes, {pictographicCount} Extended_Pictographic ranges -> {Path.GetRelativePath(repoRoot, outputPath)}");
return 0;

// ---------------------------------------------------------------- helpers
void AppendRanges(string name, string comment, byte[] values, Func<byte, string> describe)
{
    var count = 0;
    var body = new StringBuilder();
    for (var cp = 0; cp < CodePointCount;)
    {
        var end = cp;
        while (end + 1 < CodePointCount && values[end + 1] == values[cp]) end++;
        body.AppendLine($"        0x{((uint)cp << 8) | values[cp]:X8}, // {cp:X4}..{end:X4} {describe(values[cp])}");
        count++;
        cp = end + 1;
    }

    sb.AppendLine($"    // {comment}");
    sb.AppendLine($"    // A range ends where the next one starts; the last one ends at U+10FFFF. {count} ranges.");
    sb.AppendLine("    // (A static readonly array, not a ReadOnlySpan property: see UnicodeBidiData.g.cs.)");
    sb.AppendLine($"    private static readonly uint[] {name} =");
    sb.AppendLine("    [");
    sb.Append(body);
    sb.AppendLine("    ];");
    sb.AppendLine();
}

static string DescribeFlags(byte f)
{
    if (f == 0) return "-";
    var names = new List<string>();
    if ((f & EastAsian) != 0) names.Add("EastAsian");
    if ((f & ExtendedPictographic) != 0) names.Add("ExtPict");
    if ((f & Unassigned) != 0) names.Add("Cn");
    if ((f & Mark) != 0) names.Add("Mn/Mc");
    if ((f & InitialPunctuation) != 0) names.Add("Pi");
    if ((f & FinalPunctuation) != 0) names.Add("Pf");
    return string.Join("|", names);
}

byte ClassValue(string name)
{
    if (lineBreakShortOf.TryGetValue(name, out var shortName)) name = shortName;
    var index = Array.IndexOf(shortNames, name);
    return index >= 0 ? (byte)index : throw new InvalidDataException($"Unknown Line_Break class '{name}'. A new class needs a decision in the algorithm, not just in the table.");
}

string EastAsianValue(string name) =>
    eastAsianShortOf.TryGetValue(name, out var shortName) ? shortName : throw new InvalidDataException($"Unknown East_Asian_Width value '{name}'.");

void FillFlag(string rangeText, byte flag)
{
    var (first, last) = Bounds(rangeText);
    for (var cp = first; cp <= last; cp++) flags[cp] |= flag;
}

static void Fill(byte[] target, string rangeText, byte value)
{
    var (first, last) = Bounds(rangeText);
    Array.Fill(target, value, first, last - first + 1);
}

static void FillNames(string[] target, string rangeText, string value)
{
    var (first, last) = Bounds(rangeText);
    Array.Fill(target, value, first, last - first + 1);
}

static (int First, int Last) Bounds(string rangeText)
{
    var bounds = rangeText.Trim().Split("..");
    var first = int.Parse(bounds[0], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
    var last = bounds.Length == 2 ? int.Parse(bounds[1], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture) : first;
    return (first, last);
}

static void ExpectHeader(string firstLine, string expected)
{
    if (!firstLine.Contains(expected, StringComparison.Ordinal))
        throw new InvalidDataException($"Expected the file to start with '# {expected}' but found '{firstLine}'. Wrong version folder?");
}

static string FindRepoRoot()
{
    var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
    while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Reporting.slnx"))) dir = dir.Parent;
    return dir?.FullName ?? throw new InvalidOperationException("Run from inside the repository.");
}
