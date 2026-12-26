namespace Fabric.Cli.Tests;

/// <summary>
/// ADR-0022's amendment of #1054: from 0.14.0 a union result nobody set throws where it is matched, so the upgrade tells a
/// project with union results that a test may have passed only because a stub was never set, and no other project.
/// </summary>
public sealed class UnsetResultUpgradeTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("fabric-upgrade-unset-").FullName;

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Theory]
    [InlineData("union", true)]
    [InlineData("typed-outcomes", false)]
    public void Only_a_project_whose_results_are_unions_hears_of_the_unset_ones(string resultStyle, bool told)
    {
        var project = Path.Combine(root, "shop");
        var oldFabric = OldFabric.Create(root, "0.13.0", Paths.RepositoryCatalog, Paths.RepositoryPacks);
        var (exitCode, output, error) = Programs.Run(
            oldFabric,
            root,
            ["new", project, "--profile", "lean-crud", "--set", $"backend.result-style={resultStyle}"]);
        exitCode.ShouldBe(0, output + error);
        Git.Run(project, "init", "-q");
        Git.Commit(project, "generate with fabric 0.13.0");

        var run = CliRun.Of("upgrade", "--project", project, "--from", oldFabric, "--catalog", Paths.RepositoryCatalog, "--packs", Paths.RepositoryPacks);

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.Contains("\"The result was never set\"", StringComparison.Ordinal).ShouldBe(told);
    }
}
