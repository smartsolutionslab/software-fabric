using System.Reflection;
using System.Text.RegularExpressions;

namespace Fabric.Cli.Tests;

/// <summary>
/// Stands in for a released fabric, which a test cannot install: a script that reports <c>version</c>, runs this build's
/// CLI with the given catalog and packs, and records <c>version</c> in the <c>fabric.yaml</c> it writes, as that release
/// would. What it generates is what this build generates from those packs, except that with <c>numberedAdrs</c> it names
/// the pack ADRs <c>docs/adr/NNNN-&lt;dimension&gt;-&lt;option&gt;.md</c>, as fabric 0.7.0 and earlier did (#840).
/// </summary>
/// <remarks>
/// The script is <c>old-fabric.sh</c>, which the build copies beside the tests; a test gets a link to it and a settings
/// file, never a script of its own. Linux refuses to start a file any process holds open for writing (ETXTBSY), and a
/// process forked by a test running in parallel holds every descriptor this process had open at that moment until it
/// calls exec, so a script the tests had just written could not be started safely.
/// </remarks>
internal static partial class OldFabric
{
    private static readonly string Running =
        typeof(FabricCli).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;

    public static string Create(string directory, string version, string catalog, string packs, bool numberedAdrs = false)
    {
        var script = Path.Combine(directory, $"fabric-{version}");
        File.WriteAllText($"{script}.settings", $"{version}\n{catalog}\n{packs}\n{Running}\n{(numberedAdrs ? "numbered-adrs" : string.Empty)}\n");
        File.CreateSymbolicLink(script, Path.Combine(AppContext.BaseDirectory, "old-fabric.sh"));
        return script;
    }

    /// <summary>
    /// What starting <paramref name="script"/> with <paramref name="arguments"/> does, in this process: a project a test
    /// starts from needs no process of its own, which takes half a second to a second to compile what this one has
    /// compiled (#1147). <c>fabric upgrade --from</c> starts the script itself.
    /// </summary>
    public static void Run(string script, params string[] arguments)
    {
        var settings = File.ReadAllLines($"{script}.settings");
        if (settings[4].Length > 0)
        {
            var (exitCode, output, error) = Programs.Run(script, Path.GetDirectoryName(script)!, arguments);
            exitCode.ShouldBe(0, output + error);
            return;
        }

        var project = arguments[0] == "new" ? arguments[1] : arguments[Array.IndexOf(arguments, "--project") + 1];
        if (arguments[0] != "new")
        {
            Record(project, Running);
            if (Directory.Exists(Path.Combine(project, ".git")))
            {
                Git.Run(project, "commit", "-q", "--allow-empty", "--no-verify", "-m", $"fabric.yaml as fabric {settings[0]} reads it", "--", "fabric.yaml");
            }
        }

        var run = CliRun.Of([.. arguments, "--catalog", settings[1], "--packs", settings[2]]);
        run.ExitCode.ShouldBe(0, run.Output + run.Error);
        Record(project, settings[0]);
    }

    private static void Record(string project, string version)
    {
        var path = Path.Combine(project, "fabric.yaml");
        File.WriteAllText(path, GeneratorLine().Replace(File.ReadAllText(path), $"generator: {version}"));
    }

    [GeneratedRegex("(?m)^generator: .*$")]
    private static partial Regex GeneratorLine();
}
