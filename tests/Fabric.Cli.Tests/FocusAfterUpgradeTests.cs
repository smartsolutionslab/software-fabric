namespace Fabric.Cli.Tests;

/// <summary>
/// #1047: from 0.14.0 Vue's <c>useFocusAfter</c> moves no focus once the component that called it has gone, without an
/// error, so the upgrade of a project from before it says so. React's never did; its project hears nothing.
/// </summary>
public sealed class FocusAfterUpgradeTests : IDisposable
{
    private const string Note = "- that the project's own components call useFocusAfter where they stay";

    private readonly string root = Directory.CreateTempSubdirectory("fabric-upgrade-focus-").FullName;

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Theory]
    [InlineData("saas-standard-vue", true)]
    [InlineData("saas-standard-react", false)]
    public void Only_a_vue_project_hears_that_focus_moves_only_while_the_component_stays(string profile, bool told)
    {
        var project = Path.Combine(root, "shop");
        var oldFabric = OldFabric.Create(root, "0.13.0", Paths.RepositoryCatalog, Paths.RepositoryPacks);
        var (exitCode, output, error) = Programs.Run(oldFabric, root, ["new", project, "--profile", profile]);
        exitCode.ShouldBe(0, output + error);
        Git.Run(project, "init", "-q");
        Git.Commit(project, "generate with fabric 0.13.0");

        var run = CliRun.Of(
            "upgrade",
            "--project",
            project,
            "--from",
            oldFabric,
            "--catalog",
            Paths.RepositoryCatalog,
            "--packs",
            Paths.RepositoryPacks);

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.Contains(Note, StringComparison.Ordinal).ShouldBe(told);
    }
}
