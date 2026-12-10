namespace Fabric.Cli.Tests;

/// <summary>
/// <c>fabric upgrade</c> of a project that adopted the four code-style rules (#914) before the generator wrote them: its
/// generated files were reshaped by hand, as smartsolutionslab/pharma-training did, and the upgrade leaves them as they
/// are, with no conflict, because the generator now writes the same shape. The old generator is this build with the real
/// packs, less the reshape of those files: <c>tests/fixtures/style-upgrade/old</c> holds their templates as the previous
/// release wrote them, and <c>reshaped</c> the files as the project reshaped them.
/// </summary>
public sealed class StyleUpgradeTests : IDisposable
{
    private const string OldVersion = "0.11.0";

    private static readonly string Fixture = Path.Combine(Paths.Repository, "tests", "fixtures", "style-upgrade");

    private static readonly string[] ReshapedFiles =
    [
        "src/Kernel/Page.cs",
        "src/Kernel/PagedResult.cs",
        "src/Kernel/EnsuredObject.cs",
        "src/ServiceDefaults/Wiring/IdempotentRetry.cs",
    ];

    private readonly string root = Directory.CreateTempSubdirectory("fabric-upgrade-style-").FullName;

    private readonly string project;

    private readonly string oldFabric;

    public StyleUpgradeTests()
    {
        project = Path.Combine(root, "shop");
        var oldPacks = Path.Combine(root, "packs");
        CopyDirectory(Paths.RepositoryPacks, oldPacks);
        CopyDirectory(Path.Combine(Fixture, "old"), oldPacks);

        oldFabric = OldFabric.Create(root, OldVersion, Paths.RepositoryCatalog, oldPacks);
        Run(oldFabric, ["new", project, "--profile", "lean-crud"]);
        Run(oldFabric, ["add-module", "billing", "--project", project]);
        Git.Run(project, "init", "-q");
        Git.Commit(project, "generate with fabric 0.11.0");
    }

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Fact]
    public void A_project_whose_generated_files_follow_the_style_rules_upgrades_with_no_conflict_in_them()
    {
        foreach (var file in ReshapedFiles)
        {
            var reshaped = File.ReadAllText(Path.Combine(Fixture, "reshaped", file));
            File.ReadAllText(Path.Combine(project, file)).ShouldNotBe(reshaped, file);
            File.WriteAllText(Path.Combine(project, file), reshaped);
        }

        Git.Commit(project, "follow the style rules");

        var run = CliRun.Of("upgrade", "--project", project, "--from", oldFabric, "--catalog", Paths.RepositoryCatalog, "--packs", Paths.RepositoryPacks);

        run.ExitCode.ShouldBe(0, run.Error);
        Git.Run(project, "ls-files", "-u").ShouldBeEmpty();
        run.Output.ShouldNotContain("conflict");
        var fresh = Path.Combine(root, "fresh");
        CliRun.Of("new", fresh, "--name", "shop", "--profile", "lean-crud", "--catalog", Paths.RepositoryCatalog, "--packs", Paths.RepositoryPacks).ExitCode.ShouldBe(0);
        foreach (var file in ReshapedFiles)
        {
            var reshaped = File.ReadAllText(Path.Combine(Fixture, "reshaped", file));
            File.ReadAllText(Path.Combine(project, file)).ShouldBe(reshaped, file);
            File.ReadAllText(Path.Combine(fresh, file)).ShouldBe(reshaped, file);
        }
    }

    private static void Run(string fabric, string[] arguments)
    {
        var (exitCode, output, error) = Programs.Run(fabric, Path.GetDirectoryName(fabric)!, arguments);
        exitCode.ShouldBe(0, output + error);
    }

    private static void CopyDirectory(string source, string target)
    {
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy, overwrite: true);
        }
    }
}
