using System.Text.RegularExpressions;

namespace Fabric.Packs.Tests;

/// <summary>
/// An architecture rule whose own filter no longer matches anything passes like one that finds nothing wrong. So a rule
/// carries a probe, an example that breaks it, and the generated tests name each rule that does not report its own
/// (#1075). Until every rule of the packs has one, those without are listed, and the list says exactly which they are.
/// </summary>
public sealed partial class RuleProbesTests
{
    private const string Tests = "tests/Architecture.Tests/Architecture.Tests.csproj";

    private const string Rules = "tests/Architecture.Tests/Rules";

    private static readonly string Packs = Path.Combine(Repository.Root, "packs");

    /// <summary>
    /// Which rules the generated project says nothing about: a rule that gets its probe leaves the list, and a new one
    /// brings a probe. Each rule says <c>Pending</c> itself, so a project holds no name of a rule it does not have.
    /// </summary>
    [Fact]
    public void The_packs_rules_without_a_probe_are_exactly_the_listed_ones()
    {
        var rules = Directory
            .EnumerateFiles(Packs, "*.cs.sbn", SearchOption.AllDirectories)
            .Select(path => (Name: Path.GetFileName(path)[..^".cs.sbn".Length], Source: File.ReadAllText(path)))
            .Where(rule => RuleClass().IsMatch(rule.Source))
            .ToList();

        rules
            .Where(rule => !rule.Source.Contains("public RuleProbe Probe =>", StringComparison.Ordinal))
            .Select(rule => rule.Name)
            .ShouldBeEmpty();

        rules
            .Where(rule => rule.Source.Contains("RuleProbe.Pending", StringComparison.Ordinal))
            .Select(rule => rule.Name)
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ShouldBe(RulesWithoutAProbe.Names);
    }

    /// <summary>The project's own files say nothing of a rule it does not have, whether or not that rule has a probe (ADR-0001).</summary>
    [Fact]
    public void A_project_names_no_rule_without_a_probe_that_it_does_not_have()
    {
        using var project = new GeneratedProject("lean-crud");
        var sources = Directory
            .EnumerateFiles(Path.Combine(project.ProjectDirectory, "tests", "Architecture.Tests"), "*.cs", SearchOption.AllDirectories)
            .ToDictionary(path => Path.GetFileNameWithoutExtension(path), File.ReadAllText);

        RulesWithoutAProbe.Names
            .Where(rule => !sources.ContainsKey(rule))
            .Where(rule => sources.Values.Any(source => source.Contains($"\"{rule}\"", StringComparison.Ordinal)))
            .ShouldBeEmpty();
    }

    /// <summary>
    /// Each kind of input a probe plants (compiled types, two modules, sources, a workflow, a host's endpoints, one
    /// module) with a rule whose filter is broken there. All of them pass on the project; the probe finds each.
    /// </summary>
    [Fact]
    public void A_rule_whose_filter_matches_nothing_is_named_by_its_probe()
    {
        using var project = new GeneratedProject("lean-crud", "backend.authorization=claims");
        project.AddModule("billing");
        Record(project, "0.15.0");
        Break(project, "NoControllers", "\"Microsoft.AspNetCore.Mvc.ControllerBase\"", "\"Microsoft.AspNetCore.Mvc.ControllerRoot\"");
        Break(project, "EveryPolicyIsRegisteredByOneModule", "\".Api\"", "\".Web\"");
        Break(project, "OnlyModulePoliciesCheckClaims", "\"HasClaim\" when", "\"HasClaims\" when");
        Break(project, "WorkflowsDeclareTheirPermissions", "\".yml\"", "\".yml.txt\"");
        Break(project, "EveryEndpointDeclaresItsAuthorization", "GetOrderedMetadata<IAuthorizeData>().Count == 0", "GetOrderedMetadata<IAuthorizeData>().Count < 0");
        Break(project, "ModuleHasOneModel", "\"ReadModel\"", "\"ReadSide\"");
        project.Build("tests/Architecture.Tests");

        var (exitCode, output) = project.Test(Tests);

        exitCode.ShouldBe(0, output);
        Findings(output).Select(finding => finding.Split(' ')[0]).ShouldBe(
            [
                "BillingHasOneModel",
                "EveryEndpointDeclaresItsAuthorization",
                "EveryPolicyIsRegisteredByOneModule",
                "NoControllers",
                "OnlyModulePoliciesCheckClaims",
                "WorkflowsDeclareTheirPermissions",
            ],
            ignoreOrder: true,
            customMessage: output);
        Findings(output).ShouldAllBe(finding => finding.Contains("does not report its probe: no violation names the planted example", StringComparison.Ordinal), output);
    }

    /// <summary>
    /// A project's own rule written before rules had a probe compiles, is reported, and fails from the release after; a
    /// probe that proves nothing is a finding too. No rule of fabric's is named, whether or not it has its probe yet.
    /// </summary>
    [Fact]
    public void A_projects_own_rule_without_a_probe_is_reported_and_fails_from_the_release_after()
    {
        using var project = new GeneratedProject("lean-crud");
        project.AddModule("billing");
        project.WriteTypes(Rules, """
            namespace Shop.Architecture.Tests.Rules;

            public sealed class OwnRuleFromBefore : IArchitectureRule
            {
                public string Description => "Was written before rules had a probe.";

                public RuleScope Scope(ArchitectureModel model) => RuleScope.Of("the sources under src and tests", Sources.All);

                public IEnumerable<string> Violations(ArchitectureModel model) => [];
            }

            public sealed class OwnRuleWithAProbe : IArchitectureRule
            {
                public string Description => "No source is named after a planet.";

                public RuleScope Scope(ArchitectureModel model) => RuleScope.Of("the sources under src and tests", model.Sources);

                public RuleProbe Probe => RuleProbe.Planting("src/PlantedMars.cs", "public class PlantedMars;");

                public IEnumerable<string> Violations(ArchitectureModel model) =>
                    model.Sources
                        .Where(tree => tree.FilePath.EndsWith("Mars.cs", StringComparison.Ordinal))
                        .Select(tree => $"{tree.FilePath} is a planet.");
            }

            public sealed class OwnRuleThatNamesSomethingElse : IArchitectureRule
            {
                public string Description => "Finds something, but not what is wrong.";

                public RuleScope Scope(ArchitectureModel model) => RuleScope.Of("the sources under src and tests", model.Sources);

                public RuleProbe Probe => RuleProbe.Planting("src/PlantedMars.cs", "public class PlantedMars;");

                public IEnumerable<string> Violations(ArchitectureModel model) =>
                    model.Sources
                        .Where(tree => tree.FilePath.EndsWith("Mars.cs", StringComparison.Ordinal))
                        .Select(_ => "Something is wrong.");
            }

            public sealed class OwnRuleWhoseExampleDoesNotCompile : IArchitectureRule
            {
                public string Description => "No module holds a type of another planet.";

                public RuleScope Scope(ArchitectureModel model) => RuleScope.OfModules(model);

                public RuleProbe Probe => RuleProbe.Planting(
                    "src/Modules/Planted/Planted.Domain/PlantedMars.cs",
                    "public class PlantedMars : Planet;");

                public IEnumerable<string> Violations(ArchitectureModel model) =>
                    model.ModuleAssemblies
                        .SelectMany(assembly => assembly.GetTypes())
                        .Where(type => type.Name.EndsWith("Mars", StringComparison.Ordinal))
                        .Select(type => type.Name);
            }
            """);
        project.Build("tests/Architecture.Tests");
        Record(project, "0.15.0");

        var (reported, report) = project.Test(Tests);

        reported.ShouldBe(0, report);
        Findings(report).ShouldBe(
            [
                "OwnRuleFromBefore declares no probe: implement Probe with RuleProbe.Planting, a file that breaks the rule and whose path or content is named planted, so that its violation names it.",
                "OwnRuleThatNamesSomethingElse does not report its probe: no violation names the planted example. It reported: Something is wrong.",
                "OwnRuleWhoseExampleDoesNotCompile has a probe that could not run: the example planted under src/Modules/Planted/Planted.Domain does not compile: src/Modules/Planted/Planted.Domain/PlantedMars.cs(1,28): error CS0246: The type or namespace name 'Planet' could not be found (are you missing a using directive or an assembly reference?)",
            ],
            customMessage: report);

        Record(project, "0.16.0");
        var (enforced, failure) = project.Test(Tests);

        enforced.ShouldNotBe(0, failure);
        failure.ShouldContain("OwnRuleFromBefore declares no probe", customMessage: failure);
    }

    /// <summary>The project as the given fabric wrote it, so what is report-only does not depend on this build's version.</summary>
    private static void Record(GeneratedProject project, string generator)
    {
        var fabricYaml = File.ReadAllText(Path.Combine(project.ProjectDirectory, "fabric.yaml"));
        project.Write("fabric.yaml", Generator().Replace(fabricYaml, $"generator: {generator}"));
    }

    private static void Break(
        GeneratedProject project,
        string rule,
        string filter,
        string broken)
    {
        var file = $"{Rules}/{rule}.cs";
        var source = File.ReadAllText(Path.Combine(project.ProjectDirectory, file));
        source.ShouldContain(filter, Case.Sensitive, rule);
        project.Write(file, source.Replace(filter, broken, StringComparison.Ordinal));
    }

    private static List<string> Findings(string output) =>
        [.. output.Split('\n').Select(line => line.Trim()).Where(line => line.StartsWith("- ", StringComparison.Ordinal)).Select(line => line[2..])];

    [GeneratedRegex(@"\bclass\b[^{;]*:\s*IArchitectureRule\b")]
    private static partial Regex RuleClass();

    [GeneratedRegex("^generator: .*$", RegexOptions.Multiline)]
    private static partial Regex Generator();
}
