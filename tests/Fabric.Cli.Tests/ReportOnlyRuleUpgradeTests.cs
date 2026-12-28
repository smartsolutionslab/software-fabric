using Fabric.Core.Generation;

namespace Fabric.Cli.Tests;

/// <summary>
/// ADR-0021: an upgrade that brings a rule the project's code does not meet yet, which the rule's pack ships
/// report-only. The project upgrades, its architecture tests pass and list the findings, and once its fabric.yaml records
/// the release that enforces the rule, as the upgrade to that release writes it, the same findings fail them. The old
/// generator is this build with the real packs; the new one adds the rule to the base.
/// </summary>
public sealed class ReportOnlyRuleUpgradeTests : IDisposable
{
    private const string OldVersion = "0.11.0";

    private const string Rule = "NoProbeMarkers";

    private const string RuleTemplate = """
        namespace {{ namespace }}.Architecture.Tests.Rules;

        public sealed class NoProbeMarkers : IArchitectureRule
        {
            public string Description => "No file under docs/ ends in .probe-marker.";

            public RuleScope Scope(ArchitectureModel model) => RuleScope.MayBeEmpty("a project without markers has none.");

            public IEnumerable<string> Violations(ArchitectureModel model)
            {
                {{ not_null "model" }}

                var directory = new DirectoryInfo(AppContext.BaseDirectory);
                while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "build.proj")))
                {
                    directory = directory.Parent;
                }

                if (directory is null) return [];

                return Directory.EnumerateFiles(Path.Combine(directory.FullName, "docs"), "*.probe-marker")
                    .Select(path => $"docs/{Path.GetFileName(path)} is a probe marker.")
                    .Order(StringComparer.Ordinal);
            }
        }

        """;

    private const string ArchitectureTests = "tests/Architecture.Tests/Architecture.Tests.csproj";

    private readonly string root = Directory.CreateTempSubdirectory("fabric-upgrade-report-only-").FullName;

    private readonly string project;

    private readonly string oldFabric;

    private readonly string newPacks;

    private readonly string enforcedFrom;

    public ReportOnlyRuleUpgradeTests()
    {
        project = Path.Combine(root, "shop");
        var oldPacks = Path.Combine(root, "old-packs");
        newPacks = Path.Combine(root, "new-packs");
        CopyDirectory(Paths.RepositoryPacks, oldPacks);
        CopyDirectory(Paths.RepositoryPacks, newPacks);

        var version = CliRun.Of("--version").Output.Trim();
        enforcedFrom = Releases.NextMinor(version);
        var core = Path.Combine(newPacks, "base", "core");
        File.WriteAllText(Path.Combine(core, "templates", "tests", $"{Rule}.cs.sbn"), RuleTemplate);
        var manifest = File.ReadAllText(Path.Combine(core, "pack.yaml"));
        var withRule = manifest
            .Replace(
                "files:\n",
                $"files:\n  - {{ template: templates/tests/{Rule}.cs.sbn, target: tests/Architecture.Tests/Rules/{Rule}.cs }}\n",
                StringComparison.Ordinal)
            .Replace(
                "gates:\n",
                $"gates:\n  - {{ kind: architecture-test, describes: \"No probe markers.\", file: templates/tests/{Rule}.cs.sbn, enforced-from: {enforcedFrom} }}\n",
                StringComparison.Ordinal);
        withRule.ShouldNotBe(manifest);
        File.WriteAllText(Path.Combine(core, "pack.yaml"), withRule);

        oldFabric = OldFabric.Create(root, OldVersion, Paths.RepositoryCatalog, oldPacks);
        var (exitCode, output, error) = Programs.Run(oldFabric, root, ["new", project, "--profile", "lean-crud"]);
        exitCode.ShouldBe(0, output + error);
        Git.Run(project, "init", "-q");
        Git.Commit(project, $"generate with fabric {OldVersion}");
    }

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Fact]
    public void A_project_with_findings_for_a_new_report_only_rule_upgrades_passes_its_tests_lists_them_and_fails_them_from_the_next_minor()
    {
        File.WriteAllText(Path.Combine(project, "docs", "first.probe-marker"), "one\n");
        File.WriteAllText(Path.Combine(project, "docs", "second.probe-marker"), "two\n");
        Git.Commit(project, "the project's own markers");

        var upgrade = CliRun.Of("upgrade", "--project", project, "--from", oldFabric, "--catalog", Paths.RepositoryCatalog, "--packs", newPacks);

        upgrade.ExitCode.ShouldBe(0, upgrade.Error);
        upgrade.Output.ShouldContain($"  A tests/Architecture.Tests/Rules/{Rule}.cs");
        upgrade.Output.ShouldContain($"  {Rule}: fails from fabric {enforcedFrom}");

        var built = DotNet("build", ArchitectureTests, "-c", "Release");
        built.ExitCode.ShouldBe(0, built.Output);
        var reported = DotNet("test", "--project", ArchitectureTests, "-c", "Release", "--no-build", "--no-ansi");

        reported.ExitCode.ShouldBe(0, reported.Output);
        reported.Output.ShouldContain($"skipped Shop.Architecture.Tests.ArchitectureRulesTests.Rule_holds(rule: \"{Rule}\")", customMessage: reported.Output);
        reported.Output.ShouldContain($"Report-only until fabric {enforcedFrom}", customMessage: reported.Output);
        reported.Output.ShouldContain("docs/first.probe-marker is a probe marker.", customMessage: reported.Output);
        reported.Output.ShouldContain("docs/second.probe-marker is a probe marker.", customMessage: reported.Output);

        var fabricYaml = Path.Combine(project, "fabric.yaml");
        var recorded = File.ReadAllLines(fabricYaml);
        File.WriteAllLines(fabricYaml, recorded.Select(line => line.StartsWith("generator: ", StringComparison.Ordinal) ? $"generator: {enforcedFrom}" : line));
        var enforced = DotNet("test", "--project", ArchitectureTests, "-c", "Release", "--no-build", "--no-ansi");

        enforced.ExitCode.ShouldNotBe(0, enforced.Output);
        enforced.Output.ShouldContain($"failed Shop.Architecture.Tests.ArchitectureRulesTests.Rule_holds(rule: \"{Rule}\")", customMessage: enforced.Output);
        enforced.Output.ShouldContain("docs/first.probe-marker is a probe marker.", customMessage: enforced.Output);
        enforced.Output.ShouldContain("docs/second.probe-marker is a probe marker.", customMessage: enforced.Output);
    }

    private (int ExitCode, string Output) DotNet(params string[] arguments)
    {
        var (exitCode, output, error) = Programs.Run("dotnet", project, arguments);
        return (exitCode, output + error);
    }

    private static void CopyDirectory(string source, string target)
    {
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }
    }
}
