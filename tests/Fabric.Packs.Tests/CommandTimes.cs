using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Fabric.Packs.Tests;

/// <summary>What the tests of this process spend their time on: each command and generation with its project and seconds.</summary>
internal static class CommandTimes
{
    private static readonly string? File = Environment.GetEnvironmentVariable("FABRIC_COMMAND_TIMES");
    private static readonly Lock Gate = new();
    private static readonly Dictionary<string, string> Projects = new(StringComparer.Ordinal);

    public static void Name(string directory, string project)
    {
        lock (Gate)
        {
            Projects[directory] = project;
        }
    }

    public static T Measure<T>(string directory, string what, Func<T> run)
    {
        if (string.IsNullOrEmpty(File)) return run();

        var watch = Stopwatch.StartNew();
        try
        {
            return run();
        }
        finally
        {
            var test = TestContext.Current.TestCase?.TestCaseDisplayName ?? TestContext.Current.TestClass?.TestClassName ?? "?";
            lock (Gate)
            {
                var project = Projects.Where(entry => directory.StartsWith(entry.Key, StringComparison.Ordinal)).Select(entry => entry.Value).FirstOrDefault("-");
                var line = string.Create(CultureInfo.InvariantCulture, $"CMD\t{watch.Elapsed.TotalSeconds:F1}\t{test}\t{project}\t{what}");
                System.IO.File.AppendAllText(File, line.ReplaceLineEndings(" ") + "\n", Encoding.UTF8);
            }
        }
    }
}
