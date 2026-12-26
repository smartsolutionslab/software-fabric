namespace Fabric.Cli.Tests;

/// <summary>
/// The upgrade that turns <c>tests/Fakes</c> into a class library every project using a fake references, instead of
/// compiling the fakes' files into each (#926). A project nobody edited upgrades without a conflict to what fabric writes
/// today, and a fake the project added to <c>tests/Fakes</c> itself stays and is compiled by the library. The old
/// generator is this build with the real packs, less the library: <c>tests/fixtures/fakes-library-upgrade/old</c> holds
/// the templates the change touches as 0.13.0 wrote them.
/// </summary>
public sealed class FakesLibraryUpgradeTests : IDisposable
{
    private const string OldVersion = "0.13.0";

    private const string Library = "tests/Fakes/Fakes.csproj";

    private const string ModuleTests = "tests/Modules/Billing.Tests/Billing.Tests.csproj";

    private const string OwnFake = """
        using Microsoft.AspNetCore.Http;

        namespace Shop.Tests.Fakes;

        /// <summary>A service of the project's own that always answers the same.</summary>
        public static class OwnFake
        {
            public const string Answer = "own";

            public static Task<LoopbackHttpServer> StartAsync(CancellationToken cancellationToken) =>
                LoopbackHttpServer.StartAsync(
                    context => context.Response.WriteAsync(
                        Answer,
                        cancellationToken),
                    cancellationToken);
        }
        """;

    private const string OwnFakeTests = """
        using Shop.Tests.Fakes;

        namespace Shop.Modules.Billing.Tests;

        public class OwnFakeTests
        {
            [Fact]
            public async Task A_modules_test_uses_the_projects_own_fake()
            {
                var cancellationToken = TestContext.Current.CancellationToken;
                await using var server = await OwnFake.StartAsync(cancellationToken);
                using var client = new HttpClient();

                (await client.GetStringAsync(server.Address, cancellationToken)).ShouldBe(OwnFake.Answer);
            }
        }
        """;

    private static readonly string[] Choices = ["--profile", "saas-standard-react", "--set", "backend.email=smtp"];

    private readonly string root = Directory.CreateTempSubdirectory("fabric-upgrade-fakes-library-").FullName;

    private readonly string project;

    private readonly string oldFabric;

    public FakesLibraryUpgradeTests()
    {
        project = Path.Combine(root, "shop");
        var oldPacks = Path.Combine(root, "packs");
        CopyDirectory(Paths.RepositoryPacks, oldPacks);
        CopyDirectory(Path.Combine(Paths.Repository, "tests", "fixtures", "fakes-library-upgrade", "old"), oldPacks);
        foreach (var manifest in Directory.EnumerateFiles(oldPacks, "pack.yaml", SearchOption.AllDirectories))
        {
            File.WriteAllLines(manifest, File.ReadAllLines(manifest)
                .Where(line => !line.Contains($"target: {Library}", StringComparison.Ordinal)));
        }

        oldFabric = OldFabric.Create(root, OldVersion, Paths.RepositoryCatalog, oldPacks);
        Generate(project, arguments =>
        {
            var (exitCode, output, error) = Programs.Run(oldFabric, root, arguments);
            exitCode.ShouldBe(0, output + error);
        });
    }

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Fact]
    public void An_untouched_project_upgrades_without_conflict_to_what_fabric_writes_with_the_fakes_as_a_library()
    {
        File.Exists(Path.Combine(project, Library)).ShouldBeFalse();

        var run = Upgrade();

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldNotContain("conflict");
        Git.Run(project, "ls-files", "-u").ShouldBeEmpty();
        run.Output.ShouldContain($"  A {Library}");
        run.Output.ShouldContain($"  M {ModuleTests}");

        var fresh = Path.Combine(root, "fresh", "shop");
        Generate(fresh, arguments =>
        {
            var generated = CliRun.Of([.. arguments, "--catalog", Paths.RepositoryCatalog, "--packs", Paths.RepositoryPacks]);
            generated.ExitCode.ShouldBe(0, generated.Error);
        });
        Files(project).ShouldBe(Files(fresh));
    }

    [Fact]
    public void A_projects_own_fake_stays_and_the_library_compiles_it()
    {
        Write("tests/Fakes/OwnFake.cs", OwnFake);
        Write("tests/Modules/Billing.Tests/OwnFakeTests.cs", OwnFakeTests);
        Git.Commit(project, "the project's own fake");

        var run = Upgrade();

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldNotContain("conflict");
        Git.Run(project, "ls-files", "-u").ShouldBeEmpty();
        File.ReadAllText(Path.Combine(project, "tests/Fakes/OwnFake.cs")).ShouldBe(OwnFake + "\n");
        File.Exists(Path.Combine(project, Library)).ShouldBeTrue();
        File.ReadAllText(Path.Combine(project, ModuleTests)).ShouldNotContain("<Compile");
        var built = DotNet("build", ModuleTests, "-c", "Release");
        built.ExitCode.ShouldBe(0, built.Output);
    }

    private static void Generate(string directory, Action<string[]> fabric)
    {
        fabric(["new", directory, "--name", "shop", .. Choices]);
        Git.Run(directory, "init", "-q");
        Git.Commit(directory, "generate");
        fabric(["add-module", "billing", "--project", directory]);
        Git.Commit(directory, "add billing");
    }

    private CliRun Upgrade() =>
        CliRun.Of("upgrade", "--project", project, "--from", oldFabric, "--catalog", Paths.RepositoryCatalog, "--packs", Paths.RepositoryPacks);

    private void Write(string path, string content)
    {
        var file = Path.Combine(project, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, content + "\n");
    }

    private (int ExitCode, string Output) DotNet(params string[] arguments)
    {
        var (exitCode, output, error) = Programs.Run("dotnet", project, arguments);
        return (exitCode, output + error);
    }

    private static Dictionary<string, string> Files(string directory) =>
        Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
            .Select(file => (Path: Path.GetRelativePath(directory, file), File: file))
            .Where(file => !file.Path.StartsWith(".git" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            .OrderBy(file => file.Path, StringComparer.Ordinal)
            .ToDictionary(file => file.Path, file => File.ReadAllText(file.File), StringComparer.Ordinal);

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
