using System.Text.RegularExpressions;
using Fabric.Core.Generation;

namespace Fabric.Packs.Tests;

/// <summary>
/// The coverage gate the xUnit pack ships: the backend CI runs the tests with code coverage, and each module's Domain
/// and Application, and the Kernel, keep the line coverage tests/coverage.props sets, whatever the test discipline.
/// </summary>
public sealed class CoverageGateTests
{
    private const string Profile = "lean-crud";
    private const string TestStep = "bash .github/scripts/test.sh";
    private const string Thresholds = "tests/coverage.props";

    public static TheoryData<string, string, int> Layers => new()
    {
        { "Domain", "src/Modules/Billing/Billing.Domain", 90 },
        { "Application", "src/Modules/Billing/Billing.Application", 80 },
    };

    /// <summary>
    /// The Kernel's packs: the defaults, and the other option of each dimension that has one with a pack; the minimal
    /// result style with the option absence, the pair whose union members the Kernel tests must reach themselves;
    /// saas-standard-react, whose Wolverine source generator writes code into each module's Application; and the
    /// tests on NUnit and on TUnit, whose packs carry the same gate.
    /// </summary>
    public static TheoryData<string, string> FreshProjects => new()
    {
        { Profile, string.Empty },
        { Profile, "backend.guards=bcl backend.absence=nullable backend.result-style=minimal" },
        { Profile, "backend.guards=bcl backend.result-style=minimal" },
        { "saas-standard-react", string.Empty },
        { Profile, "backend.test.framework=nunit" },
        { Profile, "backend.test.framework=tunit" },
    };

    [Theory]
    [MemberData(nameof(Layers))]
    public void An_untested_method_fails_the_gate_naming_the_layer_and_the_number_and_its_test_makes_it_pass(string layer, string directory, int threshold)
    {
        using var project = new GeneratedProject(Profile);
        project.AddModule("billing");
        // Without the module's well-tested sample (#734), which would carry the untested method over the line.
        project.DeleteSample("billing");
        project.Write($"{directory}/Discount.cs", Discount(layer));
        project.Build();

        var (failedExitCode, failedOutput) = RunTestsWithoutAppHost(project);

        failedExitCode.ShouldNotBe(0, failedOutput);
        CoverageFailure(layer, threshold).IsMatch(failedOutput).ShouldBeTrue(failedOutput);

        project.Write("tests/Modules/Billing.Tests/DiscountTests.cs", DiscountTests(layer));
        project.Build();

        var (exitCode, output) = RunTestsWithoutAppHost(project);

        exitCode.ShouldBe(0, output);
    }

    [Fact]
    public void The_thresholds_are_the_ones_tests_coverage_props_sets()
    {
        using var project = new GeneratedProject(Profile);
        project.AddModule("billing");
        project.Write("src/Modules/Billing/Billing.Domain/Discount.cs", Discount("Domain"));
        project.Build();

        var thresholds = File.ReadAllText(Path.Combine(project.ProjectDirectory, Thresholds));
        thresholds.ShouldContain("<CoverageThresholdDomain>90</CoverageThresholdDomain>");
        thresholds.ShouldContain("<CoverageThresholdApplication>80</CoverageThresholdApplication>");
        thresholds.ShouldContain("<CoverageThresholdKernel>90</CoverageThresholdKernel>");
        project.Write(Thresholds, thresholds.Replace("<CoverageThresholdDomain>90<", "<CoverageThresholdDomain>0<", StringComparison.Ordinal));

        var (exitCode, output) = RunTestsWithoutAppHost(project);

        exitCode.ShouldBe(0, output);
    }

    [Theory]
    [MemberData(nameof(FreshProjects))]
    public void A_fresh_project_with_a_module_passes_the_gate_its_kernel_included(string profile, string overrides)
    {
        using var project = new GeneratedProject(profile, overrides.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        project.AddModule("billing");
        project.Build();

        var (exitCode, output) = RunTests(project);

        exitCode.ShouldBe(0, output);
        output.ShouldContain("Shop.Kernel: ");
    }

    /// <summary>
    /// The dashboards module's Domain and Application meet the gate through the module's own tests, without the
    /// integration tests: with the user-editable pack alone, with the generative pack beside it (saas-ai-react), and
    /// under strict DDD depth, whose value objects are more code to cover.
    /// </summary>
    public static TheoryData<string, string> DashboardProjects => new()
    {
        { "saas-standard-react", "frontend.dashboards=user-editable" },
        { "saas-ai-react", string.Empty },
        { "saas-strict-react", "frontend.dashboards=user-editable" },
    };

    [Theory]
    [MemberData(nameof(DashboardProjects))]
    public void The_dashboards_module_passes_the_gate_on_its_own_tests_without_the_integration_tests(string profile, string overrides)
    {
        using var project = new GeneratedProject(profile, overrides.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        project.AddModule("billing");
        project.Build();

        var (exitCode, output) = RunTestsWithoutAppHost(project);

        exitCode.ShouldBe(0, output);
        output.ShouldContain("Shop.Modules.Dashboards.Domain: ");
        output.ShouldContain("Shop.Modules.Dashboards.Application: ");
    }

    /// <summary>A crud project's dashboards, changed to strict DDD (ADR-0016 C4, #1056), meet the gate as a new project's do.</summary>
    [Fact]
    public void The_dashboards_module_passes_the_gate_after_it_changed_to_strict_ddd()
    {
        using var project = new GeneratedProject(Profile, "frontend.dashboards=user-editable");
        project.Commit("generate");
        project.ChangeModule("dashboards", "module.style=ddd", "module.ddd-depth=strict");
        project.Build();

        var (exitCode, output) = RunTestsWithoutAppHost(project);

        exitCode.ShouldBe(0, output);
        output.ShouldContain("Shop.Modules.Dashboards.Domain: ");
        output.ShouldContain("Shop.Modules.Dashboards.Application: ");
    }

    [Fact]
    public void Test_after_generates_from_the_real_packs_with_the_coverage_gate_and_without_the_red_first_check()
    {
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", Profile, ["test.discipline=test-after"]);

        generated.Errors.ShouldBeEmpty();
        var files = generated.Files.ToDictionary(file => file.Path, file => file.Content);
        files.ShouldContainKey(".github/scripts/test.sh");
        files.ShouldContainKey(Thresholds);
        files.ShouldNotContainKey(".github/workflows/red-first.yml");
        files[".github/workflows/ci.yml"].ShouldContain(TestStep);
        files["AGENTS.md"].ShouldContain("## Test discipline: test after");
        files["AGENTS.md"].ShouldContain(Thresholds);
    }

    /// <summary>
    /// Runs the script the backend CI's test step runs, on every test project but the integration tests, which need
    /// Docker. Their coverage of the host is measured too, but a module must meet the gate through its own tests.
    /// </summary>
    private static (int ExitCode, string Output) RunTests(GeneratedProject project) =>
        RunTests(project, "tests/Integration.Tests/");

    /// <summary>
    /// The same without the advisory locks' tests, which start the AppHost for its database and run no line of a module or
    /// the Kernel the other tests do not: for a project whose advisory locks AdvisoryLockTests and the profile jobs run.
    /// </summary>
    private static (int ExitCode, string Output) RunTestsWithoutAppHost(GeneratedProject project) =>
        RunTests(project, "tests/Integration.Tests/", "tests/AdvisoryLocks.Tests/");

    private static (int ExitCode, string Output) RunTests(GeneratedProject project, params string[] leftOut)
    {
        var ci = File.ReadAllText(Path.Combine(project.ProjectDirectory, ".github", "workflows", "ci.yml"));
        ci.ShouldContain(TestStep, Case.Sensitive, "the generated backend CI does not run its tests through .github/scripts/test.sh");

        var tests = Path.Combine(project.ProjectDirectory, "tests");
        string[] projects =
        [
            .. Directory.EnumerateFiles(tests, "*.Tests.csproj", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(project.ProjectDirectory, path).Replace('\\', '/'))
                .Where(path => !leftOut.Any(directory => path.StartsWith(directory, StringComparison.Ordinal)))
                .Order(StringComparer.Ordinal),
        ];

        return Shell.Run(project.ProjectDirectory, "bash", [".github/scripts/test.sh", .. projects]);
    }

    private static Regex CoverageFailure(string layer, int threshold) =>
        new($@"Shop\.Modules\.Billing\.{layer}: \d+(\.\d)? % line coverage, below the {layer} threshold of {threshold} %");

    private static string Discount(string layer) => $$"""
        namespace Shop.Modules.Billing.{{layer}};

        public static class Discount
        {
            public static decimal Apply(
                decimal amount,
                decimal percent)
            {
                if (percent <= 0) return amount;

                var reduction = amount * percent / 100;
                var reduced = amount - reduction;
                return reduced < 0 ? 0 : reduced;
            }
        }
        """;

    private static string DiscountTests(string layer) => $$"""
        using Shop.Modules.Billing.{{layer}};

        namespace Shop.Modules.Billing.Tests;

        public class DiscountTests
        {
            [Fact]
            public void No_percent_leaves_the_amount() => Discount.Apply(100m, 0m).ShouldBe(100m);

            [Fact]
            public void A_percent_reduces_the_amount() => Discount.Apply(100m, 10m).ShouldBe(90m);

            [Fact]
            public void More_than_everything_reduces_it_to_zero() => Discount.Apply(100m, 150m).ShouldBe(0m);
        }
        """;
}
