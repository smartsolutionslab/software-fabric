using System.Text.RegularExpressions;
using Fabric.Core.Generation;

namespace Fabric.Cli.Tests;

/// <summary>
/// The upgrade that replaces each module's own copy of an architecture rule with a class that names the module and
/// derives from the project's one generic rule (#926). A project nobody edited upgrades without a conflict, every
/// per-module class keeps its file and its name, and the upgraded rules find what the copies found. The old generator is
/// this build with the real packs, less the generic rules: <c>tests/fixtures/module-rules-upgrade/old</c> holds the
/// per-module templates as 0.13.0 wrote them.
/// </summary>
public sealed partial class ModuleRulesUpgradeTests : IDisposable
{
    private const string OldVersion = "0.13.0";

    private const string ArchitectureTests = "tests/Architecture.Tests/Architecture.Tests.csproj";

    private const string Rules = "tests/Architecture.Tests/Rules";

    /// <summary>A rule 0.13.0 did not have yet.</summary>
    private const string NewerRule = "QueriesHoldNoPrimitives";

    private static readonly string[] Choices = ["--profile", "saas-strict-react", "--set", "backend.tenancy=none"];

    private static readonly string[][] Modules =
    [
        ["billing"],
        ["ledger", "--set", "module.style=event-sourced", "--set", "module.event-store=marten"],
        ["notes", "--set", "module.style=crud", "--set", "module.cqrs=none"],
    ];

    private readonly string root = Directory.CreateTempSubdirectory("fabric-upgrade-module-rules-").FullName;

    private readonly string project;

    private readonly string oldFabric;

    public ModuleRulesUpgradeTests()
    {
        project = Path.Combine(root, "shop");
        var oldPacks = Path.Combine(root, "packs");
        CopyDirectory(Paths.RepositoryPacks, oldPacks);
        CopyDirectory(Path.Combine(Paths.Repository, "tests", "fixtures", "module-rules-upgrade", "old"), oldPacks);
        foreach (var manifest in Directory.EnumerateFiles(Path.Combine(oldPacks, "module"), "pack.yaml", SearchOption.AllDirectories))
        {
            File.WriteAllLines(manifest, File.ReadAllLines(manifest)
                .Where(line => !GenericRule().IsMatch(line) && !line.Contains(NewerRule, StringComparison.Ordinal)));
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
    public void An_untouched_project_upgrades_without_conflict_to_what_fabric_writes_and_keeps_every_per_module_rule()
    {
        List<string> before = [.. RuleNames()];
        before.ShouldContain("BillingHoldsNoPrimitives");
        before.ShouldContain("LedgerEventsTakeValueObjectsByConstructor");
        before.ShouldContain("NotesHasOneModel");
        before.ShouldNotContain("ModuleHoldsNoPrimitives");

        var run = Upgrade();

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldNotContain("conflict");
        Git.Run(project, "ls-files", "-u").ShouldBeEmpty();
        before.Except(RuleNames(), StringComparer.Ordinal).ShouldBeEmpty();
        run.Output.ShouldContain($"  M {Rules}/BillingHoldsNoPrimitives.cs");
        run.Output.ShouldContain($"  A {Rules}/ModuleHoldsNoPrimitives.cs");

        var fresh = Path.Combine(root, "fresh", "shop");
        Generate(fresh, arguments =>
        {
            var generated = CliRun.Of([.. arguments, "--catalog", Paths.RepositoryCatalog, "--packs", Paths.RepositoryPacks]);
            generated.ExitCode.ShouldBe(0, generated.Error);
        });
        Files(project).ShouldBe(Files(fresh));
    }

    /// <summary>
    /// Code the 0.13.0 copies failed on fails the upgraded rules by the same names, with the same findings; so does code
    /// written after the upgrade, since the class a project already has is the one that runs. A rule of the project's own
    /// that knows neither scope nor probe still compiles: the rules about them name it, and it is not among the failed.
    /// </summary>
    [Fact]
    public void The_upgraded_rules_fail_on_what_the_copies_failed_on_under_the_same_names()
    {
        Write("src/Modules/Billing/Billing.Domain/Invoices/Invoice.cs", """
            using Shop.BuildingBlocks.Domain;
            using Shop.Modules.Billing.Domain.Samples;

            namespace Shop.Modules.Billing.Domain.Invoices;

            public sealed class Invoice(SampleIdentifier id) : AggregateRoot<SampleIdentifier>(id)
            {
                public string Note { get; set; } = "none";
            }
            """);
        Write("src/Modules/Ledger/Ledger.Domain/Invoices/Box.cs", """
            namespace Shop.Modules.Ledger.Domain.Invoices;

            public sealed record Box<T>(T Content);
            """);
        Write("src/Modules/Notes/Notes.Application/EntryReadModel.cs", """
            namespace Shop.Modules.Notes.Application;

            public sealed record EntryReadModel(Guid Id);
            """);
        Write($"{Rules}/OwnRule.cs", """
            namespace Shop.Architecture.Tests.Rules;

            public sealed class OwnRule : IArchitectureRule
            {
                public string Description => "Was written before rules declared a scope.";

                public IEnumerable<string> Violations(ArchitectureModel model) => [];
            }
            """);
        Git.Commit(project, "the project's own code");

        var run = Upgrade();

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldNotContain("conflict");
        var built = DotNet("build", ArchitectureTests, "-c", "Release");
        built.ExitCode.ShouldBe(0, built.Output);
        var (exitCode, output) = DotNet("test", "--project", ArchitectureTests, "-c", "Release", "--no-build", "--no-ansi");

        exitCode.ShouldNotBe(0, output);
        // OwnRule's missing scope is only reported until 0.15.0, which fails on it, and its missing probe until 0.16.0.
        var version = CliRun.Of("--version").Output.Trim();
        string[] scopes = Releases.IsBefore(version, "0.15.0") ? [] : ["EveryRuleLooksAtSomething"];
        string[] probes = Releases.IsBefore(version, "0.16.0") ? [] : ["EveryRuleFailsOnItsProbe"];
        FailedRule().Matches(output).Select(match => match.Groups[1].Value).Order(StringComparer.Ordinal).ShouldBe(
            ["BillingAggregatesHaveNoPublicSetters", "BillingHoldsNoPrimitives", .. probes, .. scopes, "LedgerTypeParametersExcludeNull", "NotesHasOneModel"]);
        output.ShouldContain("Shop.Modules.Billing.Domain.Invoices.Invoice.Note has a public setter.", customMessage: output);
        output.ShouldContain("Shop.Modules.Billing.Domain.Invoices.Invoice.Note holds String", customMessage: output);
        output.ShouldContain("Shop.Modules.Ledger.Domain.Invoices.Box`1 does not constrain its type parameter T", customMessage: output);
        output.ShouldContain("Shop.Modules.Notes.Application.EntryReadModel is a separate read model;", customMessage: output);
        output.ShouldContain("OwnRule declares no scope", customMessage: output);
        output.ShouldContain("OwnRule declares no probe", customMessage: output);
    }

    private static void Generate(string directory, Action<string[]> fabric)
    {
        fabric(["new", directory, "--name", "shop", .. Choices]);
        Git.Run(directory, "init", "-q");
        Git.Commit(directory, "generate");
        foreach (var module in Modules)
        {
            fabric(["add-module", .. module, "--project", directory]);
            Git.Commit(directory, $"add {module[0]}");
        }
    }

    private CliRun Upgrade() =>
        CliRun.Of("upgrade", "--project", project, "--from", oldFabric, "--catalog", Paths.RepositoryCatalog, "--packs", Paths.RepositoryPacks);

    private IEnumerable<string> RuleNames() =>
        Directory.EnumerateFiles(Path.Combine(project, Rules)).Select(file => Path.GetFileNameWithoutExtension(file)).Order(StringComparer.Ordinal);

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

    /// <summary>A manifest line that writes a generic rule once per project.</summary>
    [GeneratedRegex(@"target: tests/Architecture\.Tests/Rules/Module(?!ApisBelong)\w+\.cs\b")]
    private static partial Regex GenericRule();

    [GeneratedRegex(@"failed Shop\.Architecture\.Tests\.ArchitectureRulesTests\.Rule_holds\(rule: ""(\w+)""\)")]
    private static partial Regex FailedRule();
}
