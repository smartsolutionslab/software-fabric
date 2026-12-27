namespace Fabric.Cli.Tests;

/// <summary>
/// ADR-0016 C5: fabric 0.13.0 alone kept the API of <c>typed-outcomes</c> and <c>option</c> in a project moved to
/// <c>union</c> and <c>nullable</c>. The upgrade to 0.14.0 deletes it from a project that has moved over, and says what to
/// do where the project's own code still uses it. The old generator is this build with the real packs and, over them,
/// <c>tests/fixtures/transition-upgrade/old</c>: the manifests and templates of the transition as 0.13.0 had them.
/// </summary>
public sealed class TransitionUpgradeTests : IDisposable
{
    private const string OwnCode = "src/Modules/Billing/Billing.Application/Totals.cs";

    private const string Totals = """
        namespace Shop.Modules.Billing.Application;

        public static class Totals
        {
            public static Result<int> Add(
                Result<int> total,
                int amount)
            {
                if (total is ApiError error) return error;

                return amount;
            }
        }

        """;

    private static readonly string[] Transition =
    [
        "src/BuildingBlocks/Http/Wiring/ResultTransitionHttpExtensions.cs",
        "src/BuildingBlocks/Grpc/Wiring/ResultTransitionGrpcExtensions.cs",
        "src/Kernel/AbsenceTransition.cs",
        "src/Kernel/Option.cs",
        "src/Kernel/ResultTransition.cs",
        "tests/Architecture.Tests/Rules/OldAbsenceApiIsReplaced.cs",
        "tests/Architecture.Tests/Rules/OldResultApiIsReplaced.cs",
        "tests/Kernel/Absence.Tests/Absence.Tests.csproj",
        "tests/Kernel/Absence.Tests/AbsenceTransitionTests.cs",
        "tests/Kernel/Results.Tests/ResultTransitionTests.cs",
    ];

    private readonly string root = Directory.CreateTempSubdirectory("fabric-upgrade-transition-").FullName;

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Fact]
    public void A_project_that_has_moved_over_loses_the_old_api_without_a_conflict_and_is_what_a_fresh_one_is()
    {
        var oldPacks = Path.Combine(root, "packs");
        CopyDirectory(Paths.RepositoryPacks, oldPacks);
        CopyDirectory(Path.Combine(Paths.Repository, "tests", "fixtures", "transition-upgrade", "old"), oldPacks);
        var oldFabric = OldFabric.Create(root, "0.13.0", Paths.RepositoryCatalog, oldPacks);
        var project = Path.Combine(root, "shop");
        Generate(project, arguments =>
        {
            var (exitCode, output, error) = Programs.Run(oldFabric, root, arguments);
            exitCode.ShouldBe(0, output + error);
        });
        foreach (var path in Transition)
        {
            File.Exists(Path.Combine(project, path)).ShouldBeTrue(path);
        }

        var run = CliRun.Of("upgrade", "--project", project, "--from", oldFabric, "--catalog", Paths.RepositoryCatalog, "--packs", Paths.RepositoryPacks);

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldNotContain("conflict");
        foreach (var path in Transition)
        {
            run.Output.ShouldContain($"  D {path}\n");
        }

        run.Output.ShouldContain("codemod of fabric 0.13.0");
        var fresh = Path.Combine(root, "fresh", "shop");
        Generate(fresh, arguments =>
        {
            var generated = CliRun.Of([.. arguments, "--catalog", Paths.RepositoryCatalog, "--packs", Paths.RepositoryPacks]);
            generated.ExitCode.ShouldBe(0, generated.Error);
        });
        Files(project).ShouldBe(Files(fresh));
    }

    private static void Generate(string directory, Action<string[]> fabric)
    {
        fabric(["new", directory, "--name", "shop", "--profile", "lean-crud", "--set", "backend.result-style=union", "--set", "backend.absence=nullable", "--set", "backend.api-protocols=rest,grpc"]);
        Git.Run(directory, "init", "-q");
        Git.Commit(directory, "generate");
        fabric(["add-module", "billing", "--project", directory]);
        File.WriteAllText(Path.Combine(directory, OwnCode), Totals);
        Git.Commit(directory, "add billing and its own code");
    }

    private static Dictionary<string, string> Files(string directory) =>
        Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(directory, file))
            .Where(path => !path.StartsWith(".git/", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .ToDictionary(path => path, path => File.ReadAllText(Path.Combine(directory, path)), StringComparer.Ordinal);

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
