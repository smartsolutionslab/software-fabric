using System.Text.RegularExpressions;

namespace Fabric.Packs.Tests;

/// <summary>
/// An architecture rule that looks at nothing passes without checking anything: a renamed assembly or a moved folder
/// switches it off in silence. So every rule declares its scope, a rule whose scope is empty is reported unless it says
/// why it may be, and what fabric generates leaves no rule without one (#926, the owner's decision 2).
/// </summary>
public sealed partial class RuleScopesTests
{
    private const string Rule = "EveryRuleLooksAtSomething";

    private const string Tests = "tests/Architecture.Tests/Architecture.Tests.csproj";

    private static readonly string Packs = Path.Combine(Repository.Root, "packs");

    [Fact]
    public void Every_rule_a_pack_writes_declares_its_scope()
    {
        List<string> without = [.. Directory
            .EnumerateFiles(Packs, "*.cs.sbn", SearchOption.AllDirectories)
            .Where(path => RuleClass().IsMatch(File.ReadAllText(path)))
            .Where(path => !File.ReadAllText(path).Contains("public RuleScope Scope(ArchitectureModel model)", StringComparison.Ordinal))
            .Select(path => Path.GetRelativePath(Packs, path))
            .Order(StringComparer.Ordinal)];

        without.ShouldBeEmpty();
    }

    /// <summary>What fabric writes meets the rule, before a project has a module and after: no rule is left out, and none is skipped.</summary>
    [Theory]
    [InlineData("saas-strict-react", false)]
    [InlineData("saas-strict-react", true)]
    [InlineData("saas-ai-react", true)]
    [InlineData("saas-services-vue", false)]
    [InlineData("saas-services-vue", true)]
    [InlineData("lean-crud", true)]
    [InlineData("industrial-event-driven-mfe", true)]
    public void Every_rule_of_a_generated_project_looks_at_something(string profile, bool withModule)
    {
        using var project = new GeneratedProject(profile);
        if (withModule)
        {
            project.AddModule("billing");
        }

        project.Build("tests/Architecture.Tests");
        var (exitCode, output) = project.Test(Tests);

        File.Exists(Path.Combine(project.ProjectDirectory, "tests/Architecture.Tests/Rules", $"{Rule}.cs")).ShouldBeTrue();
        exitCode.ShouldBe(0, output);
        output.ShouldContain("skipped: 0", customMessage: output);
    }

    /// <summary>
    /// A renamed assembly is what takes a module out of every rule's sight. The rules that look at it are named, each with
    /// what is missing, and so are the project's own rules: one that finds nothing to look at and one that declares
    /// nothing, but not one that says why its scope may be empty. They are listed until 0.15.0 and fail from it (ADR-0021).
    /// </summary>
    [Fact]
    public void A_rule_that_looks_at_nothing_is_named_and_fails_from_the_release_after_this_one()
    {
        using var project = new GeneratedProject("saas-strict-react");
        project.AddModule("billing");
        const string Domain = "src/Modules/Billing/Billing.Domain/Billing.Domain.csproj";
        var domain = File.ReadAllText(Path.Combine(project.ProjectDirectory, Domain));
        domain.ShouldContain("</Project>");
        project.Write(Domain, domain.Replace(
            "</Project>",
            "  <PropertyGroup>\n    <AssemblyName>Shop.Billing.Domain</AssemblyName>\n  </PropertyGroup>\n</Project>",
            StringComparison.Ordinal));
        project.WriteTypes("tests/Architecture.Tests/Rules", """
            namespace Shop.Architecture.Tests.Rules;

            public sealed class OwnRuleOfAMovedFolder : IArchitectureRule
            {
                public string Description => "Looks at a folder that is gone.";

                public RuleScope Scope(ArchitectureModel model) =>
                    RuleScope.Of(
                        "the sources under src/Moved",
                        Sources.All.Where(tree => tree.FilePath.StartsWith("src/Moved/", StringComparison.Ordinal)));

                public IEnumerable<string> Violations(ArchitectureModel model) => [];
            }

            public sealed class OwnRuleOfSagas : IArchitectureRule
            {
                public string Description => "Looks at sagas, of which there are none yet.";

                public RuleScope Scope(ArchitectureModel model) => RuleScope.MayBeEmpty("the project has no sagas yet");

                public IEnumerable<string> Violations(ArchitectureModel model) => [];
            }

            public sealed class OwnRuleWithoutAScope : IArchitectureRule
            {
                public string Description => "Was written before rules declared a scope.";

                public IEnumerable<string> Violations(ArchitectureModel model) => [];
            }
            """);
        project.Build("tests/Architecture.Tests");

        var (reported, report) = project.Test(Tests);

        reported.ShouldBe(0, report);
        report.ShouldContain("Report-only until fabric 0.15.0", customMessage: report);
        Findings(report).ShouldContain("BillingDomainIsPure looks at nothing of src/Modules/Billing/Billing.Domain: the tests load no Shop.Modules.Billing.Domain.");
        Findings(report).ShouldContain("DomainErrorsCarryNoHttp looks at nothing of src/Modules/Billing/Billing.Domain: the tests load no Shop.Modules.Billing.Domain.");
        Findings(report).ShouldContain("OwnRuleOfAMovedFolder looks at nothing: it found none of the sources under src/Moved.");
        Findings(report).ShouldContain(finding => finding.StartsWith("OwnRuleWithoutAScope declares no scope: ", StringComparison.Ordinal));
        Findings(report).ShouldNotContain(finding => finding.StartsWith("OwnRuleOfSagas", StringComparison.Ordinal));
        Findings(report).ShouldNotContain(finding => finding.StartsWith("ServicesComeThroughTheConstructor", StringComparison.Ordinal));

        var fabricYaml = File.ReadAllText(Path.Combine(project.ProjectDirectory, "fabric.yaml"));
        project.Write("fabric.yaml", Generator().Replace(fabricYaml, "generator: 0.15.0"));
        var (enforced, failure) = project.Test(Tests);

        enforced.ShouldNotBe(0, failure);
        failure.ShouldContain($"\"{Rule}\"", customMessage: failure);
        failure.ShouldContain("OwnRuleWithoutAScope declares no scope", customMessage: failure);
    }

    private static List<string> Findings(string output) =>
        [.. output.Split('\n').Select(line => line.Trim()).Where(line => line.StartsWith("- ", StringComparison.Ordinal)).Select(line => line[2..])];

    [GeneratedRegex(@"\bclass\b[^{;]*:\s*IArchitectureRule\b")]
    private static partial Regex RuleClass();

    [GeneratedRegex("^generator: .*$", RegexOptions.Multiline)]
    private static partial Regex Generator();
}
