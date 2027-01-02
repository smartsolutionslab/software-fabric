using Fabric.Core.Packs;
using Fabric.Core.Upgrade;

namespace Fabric.Core.Tests.Upgrade;

public class UpgradeSummaryTests
{
    private const string PersonEndpoints = "src/BuildingBlocks/Identity/Wiring/PersonEndpoints.cs";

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

    /// <summary>#1171: what a merge lists twice, with the condition and the conflict an entry stands in, and what it could not check.</summary>
    [Fact]
    public void The_summary_names_a_package_listed_twice_with_every_entry_and_a_project_file_it_cannot_read()
    {
        static PackageEntry Entry(string version, string[] conditions, int line, int conflict) =>
            new("PackageVersion", "MailKit", $"Version={version}", conditions, line, conflict, FromTheirs: conflict > 0);

        var summary = UpgradeSummary.Write(
            "shop",
            "0.16.0",
            "0.17.0",
            Outcome with
            {
                DuplicatePackages =
                [
                    new("Directory.Packages.props", [Entry("4.0.0", [], 3, 0), Entry("4.0.0", ["'$(Old)' == 'true'"], 5, 0), Entry("5.2.1", [], 9, 1)]),
                ],
                UnreadableProjectFiles = ["src/Host/Host.csproj"],
            },
            false,
            false,
            [],
            [],
            []);

        summary.ShouldContain("""
            packages the merge lists twice; keep one entry of each, then git add (1):
              Directory.Packages.props: PackageVersion MailKit, line 3 (Version=4.0.0), line 5 (Version=4.0.0, when '$(Old)' == 'true') and line 9 (Version=5.2.1, in a conflict); they differ, so the project decides
            project files the merge left as no XML; repair them, and look for packages listed twice (1):
              src/Host/Host.csproj

            """.ReplaceLineEndings("\n"));
    }

    /// <summary>#1171: an entry that lists other packages too is not one to delete as a whole.</summary>
    [Theory]
    [InlineData("", "line 3 (no version) and line 5 (no version); the same, so either goes")]
    [InlineData("Npgsql", "line 3 (no version, with Npgsql) and line 5 (no version); the same, but take out this package alone, not those listed with it")]
    public void The_summary_says_an_entry_can_go_only_where_it_lists_no_other_package(string listedWith, string expected)
    {
        string[] others = [.. listedWith.Split(';', StringSplitOptions.RemoveEmptyEntries)];
        PackageEntry first = new("PackageReference", "MailKit", string.Empty, [], 3, 0, FromTheirs: false) { ListedWith = others };
        PackageEntry second = new("PackageReference", "MailKit", string.Empty, [], 5, 0, FromTheirs: false);
        var outcome = Outcome with { DuplicatePackages = [new("src/Host/Host.csproj", [first, second])] };

        UpgradeSummary.Write("shop", "0.16.0", "0.17.0", outcome, false, false, [], [], [])
            .ShouldContain($"  src/Host/Host.csproj: PackageReference MailKit, {expected}{Environment.NewLine}");
    }

    /// <summary>ADR-0031: fabric 0.14.0 renames its identity types; a project older than that hears what changed and what is up to it.</summary>
    [Fact]
    public void An_upgrade_from_before_the_identity_names_changed_names_fabrics_renamed_types_and_leaves_the_projects_own_to_the_project()
    {
        var outcome = new UpgradeOutcome(
            [
                new ChangedFile('D', "src/Modules/Billing/Billing.Domain/Samples/SampleId.cs"),
                new ChangedFile('A', "src/Modules/Billing/Billing.Domain/Samples/SampleIdentifier.cs"),
                new ChangedFile('A', "src/Modules/Orders/Orders.Domain/Samples/SampleIdentifier.cs"),
                new ChangedFile('A', "src/BuildingBlocks.EventSourcing/IAggregateIdentifier.cs"),
                new ChangedFile('A', "src/Modules/Orders/Orders.Domain/OrderIdentifier.cs"),
            ],
            [],
            [
                new UpgradeConflict("src/BuildingBlocks.EventSourcing/IAggregateId.cs", ConflictKind.DeletedByGenerator),
                new UpgradeConflict("src/Modules/Orders/Orders.Domain/Samples/SampleId.cs", ConflictKind.DeletedByGenerator),
            ],
            ProjectEdited: true);

        var summary = UpgradeSummary.Write("shop", "0.13.0", "0.14.0", outcome, false, false, [], [], [], hasIdentities: true);

        summary.ShouldContain("IAggregateId is IAggregateIdentifier, SampleId is SampleIdentifier;");
        summary.ShouldNotContain("OrderId ");
        summary.ShouldContain("- that the project's own identity types are renamed: fabric renames none of them");
    }

    [Theory]
    [InlineData("0.13.0", true, true)]
    [InlineData("0.13.4", true, true)]
    [InlineData("0.14.0", true, false)]
    [InlineData("0.13.0", false, false)]
    public void Only_a_project_with_identities_from_before_0_14_0_hears_of_their_names(string recorded, bool hasIdentities, bool told)
    {
        var summary = UpgradeSummary.Write("shop", recorded, "0.14.1", Outcome, false, false, [], [], [], hasIdentities);

        summary.Contains("the project's own identity types", StringComparison.Ordinal).ShouldBe(told);
        summary.ShouldNotContain("fabric's identity types");
    }

    /// <summary>
    /// #1046: 0.12.0 and 0.13.0 wrote a <c>RequireAPerson()</c> that left the project's own default policy out, silently;
    /// a project upgraded from them hears that its module routes did not enforce it.
    /// </summary>
    [Theory]
    [InlineData("0.11.0", 'A', false)]
    [InlineData("0.12.0", 'M', true)]
    [InlineData("0.13.0", 'M', true)]
    [InlineData("0.14.0", 'M', false)]
    public void An_upgrade_from_a_release_that_dropped_the_default_policy_on_module_routes_says_so(string recorded, char status, bool told)
    {
        var outcome = new UpgradeOutcome([new ChangedFile(status, PersonEndpoints)], [], [], ProjectEdited: false);

        var summary = UpgradeSummary.Write("shop", recorded, "0.14.1", outcome, false, false, [], [], []);

        summary.Contains("did not enforce a DefaultPolicy of the project's own", StringComparison.Ordinal).ShouldBe(told);
    }

    [Fact]
    public void A_project_that_edited_the_person_requirement_hears_of_the_default_policy_and_one_without_it_does_not()
    {
        var conflict = new UpgradeOutcome([], [], [new UpgradeConflict(PersonEndpoints, ConflictKind.BothChanged)], ProjectEdited: true);
        var merged = new UpgradeOutcome([], [new ChangedFile('M', PersonEndpoints)], [], ProjectEdited: true);

        UpgradeSummary.Write("shop", "0.13.0", "0.14.0", conflict, false, false, [], [], []).ShouldContain("DefaultPolicy");
        UpgradeSummary.Write("shop", "0.13.0", "0.14.0", merged, false, false, [], [], []).ShouldContain("DefaultPolicy");
        UpgradeSummary.Write("shop", "0.13.0", "0.14.0", Outcome, false, false, [], [], []).ShouldNotContain("DefaultPolicy");
    }

    /// <summary>#1061: until 0.14.0 an application's own token passed for a person's on every module route.</summary>
    [Theory]
    [InlineData("0.13.0", "src/BuildingBlocks/Identity/ApplicationsAllowed.cs", true)]
    [InlineData("0.14.0", "src/BuildingBlocks/Identity/ApplicationsAllowed.cs", false)]
    [InlineData("0.13.0", "src/Host/Program.cs", false)]
    public void Only_a_project_with_sign_in_from_before_0_14_0_hears_that_applications_are_refused(string recorded, string added, bool told)
    {
        var taken = new UpgradeOutcome([new ChangedFile('A', added)], [], [], ProjectEdited: false);
        var conflict = new UpgradeOutcome([], [], [new UpgradeConflict(added, ConflictKind.BothChanged)], ProjectEdited: true);

        foreach (var outcome in new[] { taken, conflict })
        {
            UpgradeSummary.Write("shop", recorded, "0.14.1", outcome, false, false, [], [], [])
                .Contains("AllowApplications()", StringComparison.Ordinal).ShouldBe(told);
        }
    }

    /// <summary>#1086: until 0.15.0 an application's own token could listen to the browsers' stream.</summary>
    [Theory]
    [InlineData("0.13.0", "tests/Realtime.Tests/StreamAccessTests.cs", true)]
    [InlineData("0.14.0", "tests/Realtime.Tests/StreamAccessTests.cs", true)]
    [InlineData("0.14.1", "tests/Realtime.Tests/StreamAccessTests.cs", true)]
    [InlineData("0.15.0", "tests/Realtime.Tests/StreamAccessTests.cs", false)]
    [InlineData("0.14.0", "src/Host/Wiring/ServerEventsEndpoints.cs", false)]
    public void Only_a_project_with_sign_in_and_a_browsers_stream_hears_that_applications_no_longer_listen(string recorded, string added, bool told)
    {
        var taken = new UpgradeOutcome([new ChangedFile('A', added)], [], [], ProjectEdited: false);
        var conflict = new UpgradeOutcome([], [], [new UpgradeConflict(added, ConflictKind.BothChanged)], ProjectEdited: true);

        foreach (var outcome in new[] { taken, conflict })
        {
            UpgradeSummary.Write("shop", recorded, "0.15.1", outcome, false, false, [], [], [])
                .Contains("the browsers' stream", StringComparison.Ordinal).ShouldBe(told);
        }
    }

    /// <summary>#980: from 0.14.0 CI skips the jobs a change does not reach, which a branch protection counts as passed.</summary>
    [Theory]
    [InlineData("0.13.0", ".github/scripts/affected.sh", true)]
    [InlineData("0.14.0", ".github/scripts/affected.sh", false)]
    [InlineData("0.13.0", ".github/workflows/ci.yml", false)]
    public void An_upgrade_that_brings_the_scoped_ci_says_which_check_to_require(string recorded, string path, bool told)
    {
        var taken = new UpgradeOutcome([new ChangedFile('A', path)], [], [], ProjectEdited: false);
        var conflict = new UpgradeOutcome([], [], [new UpgradeConflict(path, ConflictKind.BothChanged)], ProjectEdited: true);

        foreach (var outcome in new[] { taken, conflict })
        {
            UpgradeSummary.Write("shop", recorded, "0.14.1", outcome, false, false, [], [], [])
                .Contains("- that the branch protection requires the check backend", StringComparison.Ordinal).ShouldBe(told);
        }
    }

    /// <summary>#1045: from 0.14.0 a commit of a module on Marten that mixes events, rows and announcements throws.</summary>
    [Theory]
    [InlineData("0.13.0", true, true)]
    [InlineData("0.14.0", true, false)]
    [InlineData("0.13.0", false, false)]
    public void Only_a_project_on_marten_from_before_0_14_0_hears_of_the_commits_that_are_refused(string recorded, bool hasMartenUnitOfWork, bool told)
    {
        var summary = UpgradeSummary.Write("shop", recorded, "0.14.1", Outcome, false, false, [], [], [], hasMartenUnitOfWork: hasMartenUnitOfWork);

        summary.Contains("- that the project's own use cases avoid the commit a module on Marten refuses", StringComparison.Ordinal).ShouldBe(told);
    }

    /// <summary>#1047: from 0.14.0 Vue's useFocusAfter moves no focus once the component that called it has gone.</summary>
    [Theory]
    [InlineData("0.13.0", true, true)]
    [InlineData("0.14.0", true, false)]
    [InlineData("0.13.0", false, false)]
    public void Only_a_project_with_shadcn_vue_from_before_0_14_0_hears_that_focus_moves_only_while_the_component_stays(
        string recorded,
        bool hasVueFocusAfter,
        bool told)
    {
        var summary = UpgradeSummary.Write(
            "shop",
            recorded,
            "0.14.1",
            Outcome,
            hasOpenApiDocument: false,
            hasBaseApi: false,
            skippedProbeTests: [],
            legacyAspireCode: [],
            reportOnlyRules: [],
            hasVueFocusAfter: hasVueFocusAfter);

        summary.Contains("- that the project's own components call useFocusAfter where they stay", StringComparison.Ordinal).ShouldBe(told);
    }

    /// <summary>#1054: from 0.14.0 matching a union result nobody set throws, where it passed as a success.</summary>
    [Theory]
    [InlineData("0.13.0", true, true)]
    [InlineData("0.14.0", true, false)]
    [InlineData("0.13.0", false, false)]
    public void Only_a_project_with_union_results_from_before_0_14_0_hears_of_the_unset_ones_that_are_refused(string recorded, bool hasUnionResults, bool told)
    {
        var summary = UpgradeSummary.Write("shop", recorded, "0.14.1", Outcome, false, false, [], [], [], hasUnionResults: hasUnionResults);

        summary.Contains("- that the project's own code and tests match no result nobody set", StringComparison.Ordinal).ShouldBe(told);
    }

    /// <summary>
    /// ADR-0016 C5: 0.14.0 removes the API of <c>typed-outcomes</c> and <c>option</c> that 0.13.0 kept, so an upgrade that
    /// deletes one of its files, edited or not, says how to move what still uses it.
    /// </summary>
    [Theory]
    [InlineData("0.13.0", "src/Kernel/ResultTransition.cs", 'D', true)]
    [InlineData("0.13.0", "src/Kernel/Option.cs", 'D', true)]
    [InlineData("0.13.0", "src/Kernel/ResultTransition.cs", 'M', false)]
    [InlineData("0.13.0", "src/Kernel/Unit.cs", 'D', false)]
    [InlineData("0.14.0", "src/Kernel/Option.cs", 'D', false)]
    public void An_upgrade_that_removes_the_old_api_says_what_code_that_still_uses_it_does_first(string recorded, string path, char status, bool told)
    {
        var taken = new UpgradeOutcome([new ChangedFile(status, path)], [], [], ProjectEdited: false);

        var summary = UpgradeSummary.Write("shop", recorded, "0.14.1", taken, false, false, [], [], []);

        summary.Contains("the codemod of fabric 0.13.0", StringComparison.Ordinal).ShouldBe(told);
    }

    [Fact]
    public void An_upgrade_that_removes_an_edited_file_of_the_old_api_says_the_same()
    {
        var conflict = new UpgradeOutcome([], [], [new UpgradeConflict("src/Kernel/Option.cs", ConflictKind.DeletedByGenerator)], ProjectEdited: true);

        UpgradeSummary.Write("shop", "0.13.0", "0.14.0", conflict, false, false, [], [], []).ShouldContain("the codemod of fabric 0.13.0");
    }

    /// <summary>ADR-0030 D4: from 0.14.0 every module of a project with sign-in has a caller its endpoints take.</summary>
    [Theory]
    [InlineData("0.13.0", "src/Modules/Billing/Billing.Api/BillingCaller.cs", 'A', true)]
    [InlineData("0.13.0", "src/Modules/Billing/Billing.Api/BillingCaller.cs", 'M', false)]
    [InlineData("0.13.0", "src/Modules/Billing/Billing.Api/OrdersCaller.cs", 'A', false)]
    public void An_upgrade_that_adds_a_modules_caller_says_what_the_projects_endpoints_do_with_it(string recorded, string path, char status, bool told)
    {
        var outcome = new UpgradeOutcome([new ChangedFile(status, path)], [], [], ProjectEdited: false);

        var summary = UpgradeSummary.Write("shop", recorded, "0.14.0", outcome, false, false, [], [], []);

        summary.Contains("- that the project's endpoints take the caller fabric now writes for every module", StringComparison.Ordinal).ShouldBe(told);
    }

    [Fact]
    public void A_caller_left_out_beside_the_projects_own_is_named_with_what_to_do_about_it()
    {
        const string Caller = "src/Modules/Billing/Billing.Api/BillingCaller.cs";

        var summary = UpgradeSummary.Write("shop", "0.13.0", "0.14.0", Outcome, false, false, [], [], [], skippedCallers: [Caller]);

        summary.ShouldContain($"- that {Caller} is added: the project's module has a type of that name");
        summary.ShouldContain("keep yours, or");
    }
}
