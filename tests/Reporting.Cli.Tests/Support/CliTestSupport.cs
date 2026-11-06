using System.Diagnostics;
using System.Text;

namespace Reporting.Cli.Tests.Support;

internal static class CliTestSupport
{
    public static string Base => AppContext.BaseDirectory;

    public static string Amiri => Path.Combine(Base, "fonts", "Amiri", "Amiri-Regular.ttf");

    public static string HelloReport => Path.Combine(Base, "samples", "hello-report.json");

    /// <summary>The font argument the shipped sample needs: its "Noto Naskh Arabic" bold, served by the pinned Amiri.</summary>
    public static string HelloFont => $"Noto Naskh Arabic:bold={Amiri}";

    /// <summary>A fresh, empty directory for one test's files.</summary>
    public static string NewDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "reporting-cli-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    public static string WriteFile(string directory, string name, string content)
    {
        var path = Path.Combine(directory, name);
        File.WriteAllText(path, content, new UTF8Encoding(false));
        return path;
    }

    /// <summary>Runs the tool in process.</summary>
    public static (int Exit, string Out, string Error) Run(params string[] args)
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var exit = ReportingCli.Run(args, stdout, stderr);
        return (exit, stdout.ToString(), stderr.ToString());
    }

    /// <summary>Runs the BUILT tool as a separate process: <c>dotnet reporting.dll ...</c>, as a user would.</summary>
    public static (int Exit, string Out, string Error) RunProcess(params string[] args)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            WorkingDirectory = Base,
        };
        start.ArgumentList.Add(Path.Combine(Base, "reporting.dll"));
        foreach (var arg in args) start.ArgumentList.Add(arg);

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromMinutes(2)))
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail("reporting did not finish within two minutes.");
        }

        return (process.ExitCode, output.Result, error.Result);
    }
}
