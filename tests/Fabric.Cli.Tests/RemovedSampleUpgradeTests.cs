namespace Fabric.Cli.Tests;

/// <summary>
/// ADR-0029 (#927): a sample a module removed stays removed when its template changes and the project is upgraded. The old
/// generator is this build with the real packs, whose templates of the two samples differ from today's in a line.
/// </summary>
public sealed class RemovedSampleUpgradeTests : IDisposable
{
    private const string OldVersion = "0.1.0";

    private const string OldLine = "// As an older release wrote it.\n";

    private static readonly string[] ChangedTemplates =
    [
        "base/core/templates/Llm/Modules/AskTheModel.cs.sbn",
        "base/core/templates/Llm/Modules/AskTheModelHandler.cs.sbn",
        "base/core/templates/Llm/Modules/AskTheModelTests.cs.sbn",
        "base/core/templates/Modules/SamplesTests.cs.sbn",
        "module/style/ddd/templates/Sample/Sample.cs.sbn",
        "module/style/ddd/templates/Sample/CreateSampleTests.cs.sbn",
        "backend/data-access/ef-core/templates/Sample/CreateSamples.cs.sbn",
        "frontend/api-client/rtk-query-codegen/templates/Sample/useSamples.ts.sbn",
        "frontend/forms/react-hook-form/templates/CreateSampleForm.tsx.sbn",
    ];

    private readonly string root = Directory.CreateTempSubdirectory("fabric-upgrade-sample-").FullName;

    private readonly string project;

    private readonly string oldFabric;

    public RemovedSampleUpgradeTests()
    {
        project = Path.Combine(root, "shop");
        var oldPacks = Path.Combine(root, "packs");
        foreach (var file in Directory.EnumerateFiles(Paths.RepositoryPacks, "*", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(oldPacks, Path.GetRelativePath(Paths.RepositoryPacks, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }

        foreach (var template in ChangedTemplates)
        {
            var path = Path.Combine(oldPacks, template);
            File.WriteAllText(path, OldLine + File.ReadAllText(path));
        }

        oldFabric = OldFabric.Create(root, OldVersion, Paths.RepositoryCatalog, oldPacks);
        Run("new", project, "--profile", "saas-ai-react");
        Git.Run(project, "init", "-q");
        Git.Commit(project, "generate with fabric 0.1.0");
        foreach (var module in new[] { "billing", "shipping" })
        {
            Run("add-module", module, "--project", project);
            Git.Commit(project, $"add module {module}");
        }
    }

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Theory]
    [InlineData("ask-the-model", "AskTheModel", "src/Modules/{0}/{0}.Application/Queries/AskTheModel/AskTheModelHandler.cs")]
    [InlineData("module-sample", "Sample", "src/Modules/{0}/{0}.Domain/Samples/Sample.cs")]
    public void A_removed_sample_whose_templates_changed_upgrades_without_a_conflict_and_does_not_return(string sample, string named, string changedFile)
    {
        BillingFiles(named).ShouldNotBeEmpty();
        Run("remove-sample", "billing", sample, "--project", project);
        BillingFiles(named).ShouldBeEmpty();
        Git.Commit(project, $"remove {sample}");

        var run = Upgrade();

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldNotContain("conflict");
        Git.Run(project, "ls-files", "-u").ShouldBeEmpty();
        BillingFiles(named).ShouldBeEmpty();
        Read("fabric.yaml").ShouldContain($"\n    removed-samples: [{sample}]\n");

        // The change is real: the module that kept the sample took it.
        run.Output.ShouldContain($"  M {string.Format(System.Globalization.CultureInfo.InvariantCulture, changedFile, "Shipping")}");
        Read(string.Format(System.Globalization.CultureInfo.InvariantCulture, changedFile, "Shipping")).ShouldNotContain(OldLine);
    }

    [Fact]
    public void Both_samples_removed_upgrade_without_a_conflict_and_do_not_return()
    {
        Run("remove-sample", "billing", "module-sample", "--project", project);
        Git.Commit(project, "remove module-sample");
        Run("remove-sample", "billing", "ask-the-model", "--project", project);
        Git.Commit(project, "remove ask-the-model");

        var run = Upgrade();

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldNotContain("conflict");
        BillingFiles("Sample").ShouldBeEmpty();
        BillingFiles("AskTheModel").ShouldBeEmpty();
        Read("fabric.yaml").ShouldContain("\n    removed-samples: [module-sample, ask-the-model]\n");
    }

    /// <summary>The kept migration is the project's own from then on: an upgrade neither changes nor deletes it.</summary>
    [Fact]
    public void A_kept_migration_survives_the_upgrade_as_it_is()
    {
        const string Migration = "src/Modules/Billing/Billing.Infrastructure/Migrations/20261118000000_CreateSamples.cs";
        Run("remove-sample", "billing", "module-sample", "--keep-migration", "--project", project);
        Git.Commit(project, "remove module-sample, keep its migration");

        var run = Upgrade();

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldNotContain("conflict");
        Read(Migration).ShouldStartWith(OldLine);
        BillingFiles("Sample").ShouldBe([Migration, Migration.Replace(".cs", ".Designer.cs", StringComparison.Ordinal)], ignoreOrder: true);
    }

    /// <summary>Today's way out of the sample, deleting it by hand, is what upgrades answer with a conflict per file.</summary>
    [Fact]
    public void A_sample_deleted_by_hand_and_not_recorded_conflicts_when_its_templates_change()
    {
        foreach (var file in BillingFiles("AskTheModel"))
        {
            File.Delete(Path.Combine(project, file));
        }

        Git.Commit(project, "delete AskTheModel by hand");

        Upgrade().Output.ShouldContain("deleted by the project, changed by fabric");
    }

    /// <summary>The module's own files, code, tests and page, whose path names the sample.</summary>
    private List<string> BillingFiles(string named) =>
        [.. Git.Run(project, "ls-files", "--cached", "--others", "--exclude-standard").Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Where(path => File.Exists(Path.Combine(project, path)))
            .Where(path => path.Contains("illing", StringComparison.Ordinal))
            .Where(path => path.Contains(named, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.Ordinal)];

    private CliRun Upgrade() =>
        CliRun.Of("upgrade", "--project", project, "--from", oldFabric, "--catalog", Paths.RepositoryCatalog, "--packs", Paths.RepositoryPacks);

    private void Run(params string[] arguments)
    {
        var (exitCode, output, error) = Programs.Run(oldFabric, root, arguments);
        exitCode.ShouldBe(0, output + error);
    }

    private string Read(string path) => File.ReadAllText(Path.Combine(project, path));
}
