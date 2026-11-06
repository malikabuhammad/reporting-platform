using System.Text;
using Reporting.Cli;

// Messages name report files, font families and paths, which may be Arabic: write UTF-8 whatever the console's code page.
Console.OutputEncoding = Encoding.UTF8;
return ReportingCli.Run(args, Console.Out, Console.Error);
