using Fabric.Core.Generation;

namespace Fabric.Cli.Tests;

/// <summary>
/// The upgrade that renames fabric's identity types from <c>…Id</c> to <c>…Identifier</c> (ADR-0031), in a project that
/// did not touch them: no conflict, the tree the current fabric writes, and no change to what is not a type's name. The
/// old generator is this build with the real packs under the old names and without the rule.
/// </summary>
public sealed class IdentityNamesUpgradeTests : IDisposable
{
    private const string OldVersion = "0.13.0";

    private const string Rule = "IdentitiesAreNamedIdentifier";

    private const string UpToTheProject = "- that the project's own identity types are renamed: fabric renames none of them";

    private static readonly (string New, string Old)[] Renamed =
    [
        ("SampleIdentifier", "SampleId"),
        ("DashboardIdentifier", "DashboardId"),
        ("IAggregateIdentifier", "IAggregateId"),
    ];

    private readonly string root = Directory.CreateTempSubdirectory("fabric-upgrade-identities-").FullName;

    private readonly string project;

    private readonly string oldFabric;

    public IdentityNamesUpgradeTests()
    {
        project = Path.Combine(root, "shop");
        var oldPacks = Path.Combine(root, "packs");
        CopyUnderTheOldNames(Paths.RepositoryPacks, oldPacks);
        oldFabric = OldFabric.Create(root, OldVersion, Paths.RepositoryCatalog, oldPacks);
    }

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Theory]
    [InlineData("saas-standard-react")]
    [InlineData("saas-strict-react")]
    [InlineData("industrial-event-driven-mfe", "module.ddd-depth=strict")]
    public void An_untouched_project_upgrades_without_conflict_to_what_fabric_writes_and_only_type_names_change(string profile, params string[] overrides)
    {
        string[] choices = ["--profile", profile, "--set", "frontend.dashboards=user-editable", .. overrides.SelectMany(choice => (string[])["--set", choice])];
        Generate(choices);
        File.Exists(Path.Combine(project, "src/Modules/Billing/Billing.Domain/Samples/SampleId.cs")).ShouldBeTrue();
        File.Exists(Path.Combine(project, "src/Modules/Dashboards/Dashboards.Domain/Dashboards/DashboardId.cs")).ShouldBeTrue();

        var run = Upgrade();

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldNotContain("conflict");
        Git.Run(project, "ls-files", "-u").ShouldBeEmpty();
        run.Output.ShouldContain("  D src/Modules/Billing/Billing.Domain/Samples/SampleId.cs");
        run.Output.ShouldContain("  A src/Modules/Billing/Billing.Domain/Samples/SampleIdentifier.cs");
        run.Output.ShouldContain("  D src/Modules/Dashboards/Dashboards.Domain/Dashboards/DashboardId.cs");
        run.Output.ShouldContain("  A src/Modules/Dashboards/Dashboards.Domain/Dashboards/DashboardIdentifier.cs");

        var changed = Git.Run(project, "diff", "--cached", "--name-only", "--no-renames", "HEAD").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        changed.ShouldNotBeEmpty();
        changed.ShouldAllBe(path => !path.StartsWith("web/", StringComparison.Ordinal) && !path.StartsWith("src/Contracts/", StringComparison.Ordinal)
            && !path.Contains("/Migrations/", StringComparison.Ordinal) && !path.Contains("/DTOs/", StringComparison.Ordinal));

        var fresh = Path.Combine(root, "fresh");
        CliRun.Of(["new", fresh, "--name", "shop", .. choices, "--catalog", Paths.RepositoryCatalog, "--packs", Paths.RepositoryPacks]).ExitCode.ShouldBe(0);
        CliRun.Of("add-module", "billing", "--project", fresh, "--catalog", Paths.RepositoryCatalog, "--packs", Paths.RepositoryPacks).ExitCode.ShouldBe(0);
        Files(project).ShouldBe(Files(fresh));
    }

    [Fact]
    public void The_projects_own_identities_are_left_alone_and_the_summary_says_what_was_renamed_and_that_theirs_are_up_to_the_project()
    {
        Generate(["--profile", "industrial-event-driven-mfe", "--set", "module.ddd-depth=strict"]);
        var own = Path.Combine(project, "src/Modules/Billing/Billing.Domain/Invoices/InvoiceId.cs");
        Directory.CreateDirectory(Path.GetDirectoryName(own)!);
        const string Source = "namespace Shop.Modules.Billing.Domain.Invoices;\n\npublic sealed record InvoiceId(Guid Value) : IValueObject<Guid>, IAggregateId;\n";
        File.WriteAllText(own, Source);
        Git.Commit(project, "an identity of the project's own");

        var run = Upgrade();

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldNotContain("conflict");
        File.ReadAllText(own).ShouldBe(Source);
        run.Output.ShouldContain("names fabric's identity types as they are called now: IAggregateId is IAggregateIdentifier, SampleId is SampleIdentifier;");
        run.Output.ShouldContain(UpToTheProject);
        // From that release on the rule fails, and the summary has nothing to announce.
        run.Output.Contains($"  {Rule}: fails from fabric 0.15.0", StringComparison.Ordinal)
            .ShouldBe(Releases.IsBefore(CliRun.Of("--version").Output.Trim(), "0.15.0"), run.Output);
        // The profile keeps its events in Marten, whose unit of work refuses a commit from 0.14.0 (#1045).
        run.Output.ShouldContain("- that the project's own use cases avoid the commit a module on Marten refuses");
    }

    [Fact]
    public void A_project_without_identities_hears_nothing_of_them()
    {
        Generate(["--profile", "lean-crud"]);

        var run = Upgrade();

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldNotContain("identity types");
    }

    /// <summary>
    /// ADR-0029: a sample file under its new name is still the sample's, so <c>remove-sample</c> takes it out of a project
    /// an older fabric generated once it is upgraded; before that the command refuses and names the upgrade.
    /// </summary>
    [Theory]
    [InlineData("saas-strict-react")]
    [InlineData("industrial-event-driven-mfe")]
    public void A_project_generated_under_the_old_names_loses_the_whole_sample_with_remove_sample_once_it_is_upgraded(string profile)
    {
        Generate(["--profile", profile]);
        var early = RemoveSample();
        early.ExitCode.ShouldBe(1);
        early.Error.ShouldContain("run fabric upgrade first");
        SampleFiles().ShouldContain("src/Modules/Billing/Billing.Domain/Samples/SampleId.cs");
        Upgrade().ExitCode.ShouldBe(0);
        Git.Commit(project, "upgrade");
        SampleFiles().ShouldContain("src/Modules/Billing/Billing.Domain/Samples/SampleIdentifier.cs");

        var run = RemoveSample();

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldNotContain("conflict");
        SampleFiles().ShouldBeEmpty();
    }

    [Theory]
    [InlineData("saas-strict-react")]
    [InlineData("industrial-event-driven-mfe")]
    public void A_sample_removed_under_the_old_names_does_not_return_under_the_new_ones(string profile)
    {
        Generate(["--profile", profile]);
        Run(["remove-sample", "billing", "module-sample", "--project", project]);
        Git.Commit(project, "remove the sample");

        var run = Upgrade();

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldNotContain("conflict");
        SampleFiles().ShouldBeEmpty();
    }

    [Fact]
    public void A_sample_deleted_by_hand_under_the_old_names_is_recorded_after_the_upgrade_and_leaves_no_file()
    {
        Generate(["--profile", "saas-strict-react"]);
        DeleteSampleFiles("delete the sample by hand");
        Upgrade();
        DeleteSampleFiles("upgrade, the sample still deleted");

        var run = RemoveSample();

        run.ExitCode.ShouldBe(0, run.Error);
        SampleFiles().ShouldBeEmpty();
        File.ReadAllText(Path.Combine(project, "fabric.yaml")).ShouldContain("removed-samples: [module-sample]");
    }

    private void DeleteSampleFiles(string message)
    {
        foreach (var file in SampleFiles())
        {
            File.Delete(Path.Combine(project, file));
        }

        Git.Commit(project, message);
    }

    private CliRun RemoveSample() =>
        CliRun.Of("remove-sample", "billing", "module-sample", "--project", project, "--catalog", Paths.RepositoryCatalog, "--packs", Paths.RepositoryPacks);

    /// <summary>Billing's C# files with Sample in their name: the sample's own.</summary>
    private List<string> SampleFiles() =>
        [.. Files(project).Keys.Where(path => path.Contains("Billing", StringComparison.Ordinal)
            && path.EndsWith(".cs", StringComparison.Ordinal) && Path.GetFileName(path).Contains("Sample", StringComparison.Ordinal))];

    private void Generate(string[] choices)
    {
        Run(["new", project, .. choices]);
        Run(["add-module", "billing", "--project", project]);
        Git.Run(project, "init", "-q");
        Git.Commit(project, $"generate with fabric {OldVersion}");
    }

    private CliRun Upgrade() =>
        CliRun.Of("upgrade", "--project", project, "--from", oldFabric, "--catalog", Paths.RepositoryCatalog, "--packs", Paths.RepositoryPacks);

    private void Run(string[] arguments)
    {
        var (exitCode, output, error) = Programs.Run(oldFabric, root, arguments);
        exitCode.ShouldBe(0, output + error);
    }

    private static Dictionary<string, string> Files(string directory) =>
        Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
            .Select(file => (Path: Path.GetRelativePath(directory, file), File: file))
            .Where(file => !file.Path.StartsWith(".git" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            .OrderBy(file => file.Path, StringComparer.Ordinal)
            .ToDictionary(file => file.Path, file => File.ReadAllText(file.File), StringComparer.Ordinal);

    private static string UnderTheOldNames(string text) =>
        Renamed.Aggregate(text, (renamed, name) => renamed.Replace(name.New, name.Old, StringComparison.Ordinal));

    private static void CopyUnderTheOldNames(string source, string target)
    {
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(target, UnderTheOldNames(Path.GetRelativePath(source, file)));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            if (Path.GetExtension(file) is not (".sbn" or ".yaml" or ".md"))
            {
                File.Copy(file, copy);
                continue;
            }

            var lines = UnderTheOldNames(File.ReadAllText(file)).Split('\n');
            File.WriteAllText(copy, string.Join('\n', Path.GetFileName(file) == "pack.yaml" ? lines.Where(line => !line.Contains(Rule, StringComparison.Ordinal)) : lines));
        }
    }
}
