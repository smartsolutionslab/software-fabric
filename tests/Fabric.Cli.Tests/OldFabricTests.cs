namespace Fabric.Cli.Tests;

/// <summary>
/// The stand-in for a released fabric is started by the tests and by <c>fabric upgrade --from</c>. Linux refuses to start
/// a file that any process holds open for writing (ETXTBSY), and a process forked by a test running in parallel inherits
/// every descriptor this process has open at that moment, until it calls exec. So the file that is started must be one
/// this process never opened for writing, however briefly.
/// </summary>
public sealed class OldFabricTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("fabric-old-").FullName;

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Fact]
    public void The_old_fabric_is_started_from_a_file_the_build_wrote_not_the_tests()
    {
        var script = OldFabric.Create(root, "0.0.1", Paths.FixtureCatalog, Paths.FixturePacks);

        var started = File.ResolveLinkTarget(script, returnFinalTarget: true);

        started.ShouldNotBeNull($"{script} is a file the tests wrote, so a process forked meanwhile may still hold it open for writing");
        Path.GetDirectoryName(started.FullName).ShouldBe(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory));
    }

    [Fact]
    public void The_old_fabric_reports_the_version_it_stands_in_for()
    {
        var script = OldFabric.Create(root, "0.0.1", Paths.FixtureCatalog, Paths.FixturePacks);

        var (exitCode, output, error) = Programs.Run(script, root, ["--version"]);

        exitCode.ShouldBe(0, error);
        output.Trim().ShouldBe("0.0.1");
    }

    /// <summary>Most projects the upgrade tests start from are generated in this process, and upgraded from what the script writes.</summary>
    [Fact]
    public void What_the_old_fabric_writes_in_the_tests_process_is_what_it_writes_when_started()
    {
        var script = OldFabric.Create(root, "0.0.1", Paths.FixtureCatalog, Paths.FixturePacks);
        var (here, started) = (Path.Combine(root, "here", "shop"), Path.Combine(root, "started", "shop"));

        Generate(here, arguments => OldFabric.Run(script, arguments));
        Generate(started, arguments =>
        {
            var (exitCode, output, error) = Programs.Run(script, root, arguments);
            exitCode.ShouldBe(0, output + error);
        });

        File.ReadAllText(Path.Combine(here, "fabric.yaml")).ShouldContain("\ngenerator: 0.0.1\n");
        Git.Run(here, "log", "--format=%T %s").ShouldBe(Git.Run(started, "log", "--format=%T %s"));
    }

    private static void Generate(string directory, Action<string[]> fabric)
    {
        fabric(["new", directory, "--profile", "minimal"]);
        Git.Run(directory, "init", "-q");
        Git.Commit(directory, "generate");
        fabric(["add-module", "billing", "--project", directory]);
        Git.Commit(directory, "add billing");
    }
}
