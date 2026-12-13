using Fabric.Core.Packs;
using Fabric.Core.Upgrade;

namespace Fabric.Core.Tests.Upgrade;

public class UpgradeSummaryTests
{
    private static readonly UpgradeOutcome Outcome = new([new ChangedFile('A', "tests/Architecture.Tests/Rules/NamesIdentifiers.cs")], [], [], ProjectEdited: true);

    [Fact]
    public void The_summary_names_every_report_only_rule_with_the_release_that_fails_on_it_and_where_its_findings_are_listed()
    {
        var summary = UpgradeSummary.Write(
            "shop",
            "0.11.0",
            "0.12.0",
            Outcome,
            hasOpenApiDocument: false,
            hasBaseApi: false,
            skippedProbeTests: [],
            legacyAspireCode: [],
            reportOnlyRules: [new ReportOnlyRule("*HoldsNoPrimitives", "0.13.0"), new ReportOnlyRule("NamesIdentifiers", "0.13.0")]);

        summary.ShouldContain("""
            rules report-only until a later release, which fails on their findings; dotnet test --project tests/Architecture.Tests lists them, each as a skipped test (ADR-0021) (2):
              *HoldsNoPrimitives: fails from fabric 0.13.0
              NamesIdentifiers: fails from fabric 0.13.0

            """.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void A_summary_without_report_only_rules_has_no_such_section()
    {
        var summary = UpgradeSummary.Write("shop", "0.11.0", "0.12.0", Outcome, false, false, [], [], []);

        summary.ShouldNotContain("report-only");
    }
}
