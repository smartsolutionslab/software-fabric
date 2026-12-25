namespace Fabric.Packs.Tests;

/// <summary>
/// ADR-0021: a pack's enforced-from makes only the rules that pack generates report-only. Strict depth writes its
/// AggregatesHaveNoPublicSetters once per strict module, light depth one rule of the same name for the whole project;
/// with strict's rule report-only, light's still fails on a light module's public setter.
/// </summary>
public sealed class ReportOnlyRuleScopeTests
{
    [Fact]
    public void A_report_only_rule_of_strict_depth_leaves_light_depth_s_rule_of_the_same_name_failing()
    {
        var strict = Repository.Packs.Packs["module.ddd-depth.strict"];
        var reportOnlyStrict = strict with
        {
            Gates = [.. strict.Gates.Select(gate => gate.File == "templates/AggregatesHaveNoPublicSetters.cs.sbn" ? gate with { EnforcedFrom = "99.0.0" } : gate with { EnforcedFrom = null })],
        };
        reportOnlyStrict.Gates.Count(gate => gate.EnforcedFrom == "99.0.0").ShouldBe(1);
        using var project = new GeneratedProject("saas-standard-react", [reportOnlyStrict]);
        project.Regenerate(("billing", ["module.ddd-depth=light"]), ("orders", ["module.ddd-depth=strict"]));
        project.Write("src/Modules/Billing/Billing.Domain/Samples/Leaky.cs", """
            namespace Shop.Modules.Billing.Domain.Samples;

            public sealed class Leaky(SampleIdentifier id) : Shop.BuildingBlocks.Domain.AggregateRoot<SampleIdentifier>(id)
            {
                public string Label { get; set; } = string.Empty;
            }

            """);
        project.Build();

        var (exitCode, output) = project.Test("tests/Architecture.Tests/Architecture.Tests.csproj");

        exitCode.ShouldNotBe(0, output);
        output.ShouldContain("failed Shop.Architecture.Tests.ArchitectureRulesTests.Rule_holds(rule: \"AggregatesHaveNoPublicSetters\")", customMessage: output);
        output.ShouldContain("Shop.Modules.Billing.Domain.Samples.Leaky.Label has a public setter.", customMessage: output);
    }
}
