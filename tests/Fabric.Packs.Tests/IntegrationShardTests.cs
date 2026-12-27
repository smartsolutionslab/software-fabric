using System.Text.RegularExpressions;

namespace Fabric.Packs.Tests;

/// <summary>
/// The setting <c>backend.test.integration.aspire-fixture.shards</c> (#985), which a project reads from its fabric.yaml
/// when CI runs (ADR-0014), so every project has the same workflow. At 1, the default, <c>backend</c> tests everything and
/// <c>unit</c> and <c>integration</c> are skipped. Above it the integration tests run in up to that many jobs, planned by
/// measured time, each class in exactly one, and <c>backend</c> runs the coverage gate over every job's reports.
/// </summary>
public sealed partial class IntegrationShardTests(ShardedProject sharded) : IClassFixture<ShardedProject>
{
    private const string Setting = "backend.test.integration.aspire-fixture.shards";
    private const string Rule = "tests/Architecture.Tests/Rules/EveryIntegrationTestClassRunsInOneShard.cs";
    private const string Script = ".github/scripts/integration-shards.sh";
    private const string Weights = "tests/Integration.Tests/shard-weights.txt";
    private const string ArchitectureTests = "tests/Architecture.Tests/Architecture.Tests.csproj";

    /// <summary>In place of <c>dotnet</c>: only the integration tests run, with what test.sh gives them, and each test is named.</summary>
    private const string IntegrationTestsOnly = """
        #!/usr/bin/env bash
        case "$*" in
          "test --project tests/Integration.Tests/"*) exec "$DOTNET" "$@" --no-ansi --output Detailed ;;
        esac
        """;

    [Fact]
    public void The_setting_changes_fabric_yaml_alone_so_a_project_changes_it_there()
    {
        using var one = new GeneratedProject("lean-crud");
        using var three = new GeneratedProject("lean-crud", $"{Setting}=3");

        var (exitCode, output) = Shell.Run(one.ProjectDirectory, "diff", "--recursive", "--brief", one.ProjectDirectory, three.ProjectDirectory);

        exitCode.ShouldBe(1, output);
        output.Split('\n', StringSplitOptions.RemoveEmptyEntries).ShouldHaveSingleItem().ShouldContain("/fabric.yaml ");
        File.ReadAllText(Path.Combine(one.ProjectDirectory, "fabric.yaml")).ShouldContain($"  {Setting}: 1\n");
        foreach (var file in new[] { Script, Weights, Rule })
        {
            File.Exists(Path.Combine(one.ProjectDirectory, file)).ShouldBeTrue(file);
        }
    }

    [Fact]
    public void Testcontainers_has_no_shards()
    {
        var generated = Fabric.Core.Generation.Generator.New(
            Repository.Catalog, Repository.GeneratorPacks, "shop", "lean-crud", ["backend.test.integration=testcontainers", $"{Setting}=3"]);

        generated.Errors.ShouldHaveSingleItem().ShouldContain("it only applies when backend.test.integration");
        CiWorkflow.Of("lean-crud", "backend.test.integration=testcontainers").Jobs.ShouldBe(["changes", "backend", "frontend", "e2e"]);
    }

    [Theory]
    [InlineData("saas-ai-react")]
    [InlineData("saas-services-vue")]
    public void The_unit_tests_and_each_shard_have_a_job_and_backend_waits_for_them(string profile)
    {
        var ci = CiWorkflow.Of(profile);

        ci.Jobs.ShouldBe(["changes", "unit", "integration", "backend", "frontend", "e2e"]);
        ci.Needs("unit").ShouldBe(["changes"]);
        ci.Needs("integration").ShouldBe(["changes"]);
        ci.Needs("backend").ShouldBe(["changes", "unit", "integration"]);
        CiWorkflow.Scalar(ci.Job("unit"), "if").ShouldBe("needs.changes.outputs.integration-shards != '[]'");
        CiWorkflow.Scalar(ci.Job("integration"), "if").ShouldBe("needs.changes.outputs.integration-shards != '[]'");
        var strategy = CiWorkflow.Value(ci.Job("integration"), "strategy")!;
        CiWorkflow.Scalar(strategy, "fail-fast").ShouldBe("false");
        CiWorkflow.Scalar(CiWorkflow.Value(strategy, "matrix")!, "shard").ShouldBe("${{ fromJSON(needs.changes.outputs.integration-shards) }}");
        ci.Steps("integration").Select(CiWorkflow.Name).ShouldContain(name => name.StartsWith("actions/setup-node@", StringComparison.Ordinal), "the application's web app needs Node.js");
        foreach (var job in new[] { "unit", "integration" })
        {
            CiWorkflow.Scalar(CiWorkflow.Value(ci.Job(job), "env")!, "ASPIRE_CONTAINER_RUNTIME").ShouldBe("docker");
            ci.Steps(job).Select(CiWorkflow.Name).ShouldContain("dotnet build build.proj -c Release");
        }
    }

    /// <summary>
    /// The workflow's own conditions and scripts, from the setting to <c>backend</c>, the required check: what the changes
    /// job plans, which jobs GitHub then skips, and what backend does with their results.
    /// </summary>
    [Theory]
    [InlineData("1", "true", "success", "skipped", "skipped", "tests everything")]
    [InlineData("1", "false", "success", "skipped", "skipped", "passes")]
    [InlineData("3", "true", "success", "success", "success", "runs the gate")]
    [InlineData("3", "false", "success", "skipped", "skipped", "passes")]
    [InlineData("3", "true", "failure", "failure", "failure", "fails")]
    [InlineData("3", "true", "cancelled", "cancelled", "cancelled", "fails")]
    public void At_one_backend_tests_everything_beside_two_skipped_jobs_and_above_it_waits_for_them(
        string setting, string backend, string testJobs, string unit, string integration, string backendDoes)
    {
        sharded.Weigh("600 HostTests\n600 BillingSamplesTests\n600 ShippingSamplesTests\n");
        var ci = CiWorkflow.Of("lean-crud");
        var plan = sharded.WithSetting(setting, () => sharded.Plan("full", backend, "[]", "[]", "[]"));
        var context = Context("success", backend, plan.Shards);

        context["needs.unit.result"] = Result(ci, "unit", context, testJobs);
        context["needs.integration.result"] = Result(ci, "integration", context, testJobs);

        plan.Shards.ShouldBe(setting == "3" && backend == "true" ? "[1,2,3]" : "[]");
        context["needs.unit.result"].ShouldBe(unit);
        context["needs.integration.result"].ShouldBe(integration);
        Backend(ci, context).ShouldBe(backendDoes);
    }

    /// <summary>What the jobs came to, and what <c>backend</c>, the required check, makes of it.</summary>
    [Theory]
    [InlineData("success", "true", "[1,2]", "success", "success", "runs the gate")]
    [InlineData("success", "true", "[]", "skipped", "skipped", "tests everything")]
    [InlineData("success", "false", "[]", "skipped", "skipped", "passes")]
    [InlineData("success", "true", "[1,2]", "failure", "success", "fails")]
    [InlineData("success", "true", "[1,2]", "success", "failure", "fails")]
    [InlineData("success", "true", "[1,2]", "success", "cancelled", "fails")]
    [InlineData("success", "true", "[1,2]", "success", "skipped", "fails")]
    [InlineData("success", "true", "[1,2]", "skipped", "success", "fails")]
    [InlineData("success", "true", "", "skipped", "skipped", "fails")]
    [InlineData("failure", "", "", "skipped", "skipped", "fails")]
    public void Backend_passes_only_with_every_test_job_the_change_needs(
        string changes, string backend, string shards, string unit, string integration, string backendDoes)
    {
        var context = Context(changes, backend, shards);
        context["needs.unit.result"] = unit;
        context["needs.integration.result"] = integration;

        Backend(CiWorkflow.Of("lean-crud"), context).ShouldBe(backendDoes);
    }

    /// <summary>From the change's scope to each job's run of test.sh, through the scripts of the workflow's own steps.</summary>
    [Fact]
    public void The_changes_job_plans_the_shards_and_every_job_tests_its_part_of_the_same_selection()
    {
        sharded.Weigh("600 HostTests\n600 BillingSamplesTests\n600 ShippingSamplesTests\n");

        var full = sharded.Plan("full", "true", "[]", "[]", "[]");
        var billing = sharded.Plan("partial", "true", """["Billing"]""", "[]", "[]");
        var kernel = sharded.Plan("partial", "true", "[]", "[]", """["tests/Architecture.Tests/ArchitectureRulesTests.cs"]""");
        var none = sharded.Plan("partial", "false", "[]", "[]", "[]");

        full.ShouldBe(("[]", "[1,2,3]"));
        billing.Selection.ShouldBe("""["--modules","Billing"]""");
        billing.Shards.ShouldBe("[1,2,3]");
        kernel.ShouldBe(("""["--source","tests/Architecture.Tests/ArchitectureRulesTests.cs"]""", "[]"));
        none.ShouldBe(("[]", "[]"));

        var unit = sharded.Job("unit", billing);
        var first = sharded.Job("integration", billing, "1", "3");
        var last = sharded.Job("integration", billing, "3", "3");
        var gate = sharded.Job("backend", billing);

        unit.ExitCode.ShouldBe(0, unit.Output);
        unit.Tested.ShouldContain("Billing.Tests");
        unit.Tested.ShouldNotContain("Integration.Tests");
        unit.Tested.ShouldNotContain("Shipping.Tests");
        unit.Gate.ShouldBeNull();
        first.ExitCode.ShouldBe(0, first.Output);
        first.Tested.ShouldBe(["Integration.Tests"]);
        first.Gate.ShouldBeNull();
        first.Arguments["Integration.Tests"].ShouldContain("--filter-class");
        first.Traits.ShouldBeEmpty("a shard below the last names its classes");
        last.Traits.ShouldBe(["Module=All", "Module=Billing"]);
        last.Arguments["Integration.Tests"].ShouldContain("--filter-not-class");
        gate.ExitCode.ShouldNotBe(0, gate.Output);
        gate.Output.ShouldContain("shard 2 left no coverage report");
        sharded.Job("integration", billing, "2", "3").ExitCode.ShouldBe(0);
        var complete = sharded.Job("backend", billing);
        complete.ExitCode.ShouldBe(0, complete.Output);
        complete.Tested.ShouldBeEmpty();
        complete.Gate.ShouldNotBeNull().ShouldContain("-p:Modules=Billing");
        complete.Gate.ShouldContain("TestResults/coverage");
    }

    [Fact]
    public void The_shards_follow_the_measured_time_from_one_up_to_the_setting_and_the_heaviest_classes_part()
    {
        sharded.Weigh("");
        sharded.Test("--shards").Output.ShouldBe("[]\n", "a class nobody measured weighs 5 seconds, and what fits one job is not split");
        sharded.Weigh("400 HostTests\n300 BillingSamplesTests\n");
        sharded.Test("--shards").Output.ShouldBe("[1,2]\n");
        sharded.Test("--modules", "Shipping", "--shards").Output.ShouldBe("[]\n");
        sharded.Weigh("9000 HostTests\n300 BillingSamplesTests\n200 ShippingSamplesTests\n");
        sharded.Test("--shards").Output.ShouldBe("[1,2,3]\n", "the setting is the most");
        sharded.WithSetting("2", () => sharded.Test("--shards")).Output.ShouldBe("[1,2]\n");
        sharded.WithSetting("1", () => sharded.Test("--shards")).Output.ShouldBe("[]\n");

        var plan = Planned(sharded.Test("--plan", "2").Output);

        plan["HostTests"].ShouldBe("1");
        plan.Where(entry => entry.Key != "HostTests").ShouldAllBe(entry => entry.Value == "2");
    }

    [Fact]
    public void A_shard_with_nothing_planned_a_wrong_shard_and_a_wrong_weight_or_setting_fail_before_a_test_runs()
    {
        sharded.Weigh("");
        var empty = sharded.Test("--modules", "Billing", "--part", "98/99");
        var wrong = sharded.Test("--part", "4/3");
        var unknown = sharded.Test("--part", "some");
        sharded.Weigh("fast HostTests\n");
        var weight = sharded.Test("--shards");
        sharded.Weigh("");
        var setting = sharded.WithSetting("2.5", () => sharded.Test("--shards"));

        foreach (var run in new[] { empty, wrong, unknown, weight, setting })
        {
            run.ExitCode.ShouldNotBe(0, run.Output);
            run.Tested.ShouldBeEmpty();
        }

        empty.Output.ShouldContain("no test class is planned for shard 98 of 99");
        wrong.Output.ShouldContain("'4/3'");
        unknown.Output.ShouldContain("'some'");
        weight.Output.ShouldContain($"{Weights}:1: 'fast HostTests'");
        setting.Output.ShouldContain($"{Setting} is '2.5'");
    }

    [Theory]
    [InlineData("xunit", "Trait", "Fact", "global::Xunit.Fact")]
    [InlineData("nunit", "Property", "Test", "global::NUnit.Framework.Test")]
    [InlineData("tunit", "Property", "Test", "global::TUnit.Core.Test")]
    public void Every_class_runs_in_exactly_one_shard_and_the_rule_names_one_a_changed_planner_drops(
        string framework,
        string trait,
        string attribute,
        string qualified)
    {
        using var project = new GeneratedProject("lean-crud", $"backend.test.framework={framework}");
        project.AddModule("billing");
        project.AddModule("shipping");
        var folder = Path.Combine(project.ProjectDirectory, "tests", "Integration.Tests");
        var generated = Directory.EnumerateFiles(folder, "*.cs").ToDictionary(path => path, File.ReadAllText);
        foreach (var path in generated.Keys)
        {
            File.Delete(path);
        }

        string[] names = ["Alpha", "Beta", "OldBeta", "Gamma", "Delta"];
        foreach (var name in names)
        {
            var module = name is "Gamma" ? "Shipping" : "Billing";
            project.Write($"tests/Integration.Tests/{name}Tests.cs", $"namespace Shop.Integration.Tests;\n\n[{trait}(\"Module\", \"{module}\")]\n{Class(name, attribute)}");
        }

        // The planner does not see a test attribute written out in full: the last shard has to find this class.
        project.Write("tests/Integration.Tests/HiddenTests.cs", $"namespace Shop.Integration.Tests;\n\n[{trait}(\"Module\", \"Billing\"), {trait}(\"Module\", \"Shipping\")]\n{Class("Hidden", qualified)}");
        project.Build();

        string[] parts = ["1/3", "2/3", "3/3"];
        string[][] selections = [[], ["--modules", "Billing"]];
        foreach (var selection in selections)
        {
            var shards = parts.Select(part => Ran(project, [.. selection, "--part", part])).ToList();

            shards.ShouldAllBe(ran => ran.Count > 0);
            shards.SelectMany(ran => ran).Order(StringComparer.Ordinal).ShouldBe(
                selection.Length == 0 ? ["Alpha", "Beta", "Delta", "Gamma", "Hidden", "OldBeta"] : ["Alpha", "Beta", "Delta", "Hidden", "OldBeta"]);
        }

        foreach (var (path, source) in generated)
        {
            File.WriteAllText(path, source);
        }

        File.Delete(Path.Combine(folder, "HiddenTests.cs"));
        var (exitCode, output) = project.Test(ArchitectureTests);
        exitCode.ShouldBe(0, output);
        var script = Path.Combine(project.ProjectDirectory, Script);
        File.WriteAllText(script, File.ReadAllText(script).Replace("print best, $2", "if ($2 != \"GammaTests\") { print best, $2 }", StringComparison.Ordinal));

        var (brokenExitCode, broken) = project.Test(ArchitectureTests);

        brokenExitCode.ShouldNotBe(0, broken);
        broken.ShouldContain("failed: 1", customMessage: broken);
        broken.ShouldContain("GammaTests is planned for 0 shards of 1", customMessage: broken);
    }

    private static Dictionary<string, string> Context(string changes, string backend, string shards) => new()
    {
        ["needs.changes.result"] = changes,
        ["needs.changes.outputs.backend"] = backend,
        ["needs.changes.outputs.web"] = changes == "success" ? "true" : "",
        ["needs.changes.outputs.e2e"] = changes == "success" ? "true" : "",
        ["needs.changes.outputs.integration-shards"] = shards,
    };

    /// <summary>What a job that needs changes comes to: skipped where its condition says so, else <paramref name="ran"/>.</summary>
    private static string Result(CiWorkflow ci, string job, Dictionary<string, string> context, string ran) =>
        CiExpression.Runs(CiWorkflow.Scalar(ci.Job(job), "if"), context, context["needs.changes.result"] == "success", cancelled: false) ? ran : "skipped";

    /// <summary>What backend does: its checks' scripts run, and the other steps are named by the ones that would.</summary>
    private static string Backend(CiWorkflow ci, Dictionary<string, string> context)
    {
        CiExpression.Runs(CiWorkflow.Scalar(ci.Job("backend"), "if"), context, succeeded: false, cancelled: true).ShouldBeTrue("backend runs whatever became of its needs");
        List<string> ran = [];
        foreach (var step in ci.Steps("backend").Where(step => CiExpression.Runs(CiWorkflow.Scalar(step, "if"), context, succeeded: true, cancelled: false)))
        {
            if (CiWorkflow.Value(step, "env")?.ToString().Contains(".result", StringComparison.Ordinal) != true)
            {
                ran.Add(CiWorkflow.Name(step));
                continue;
            }

            if (CiWorkflow.Run(step, Path.GetTempPath(), context, new Dictionary<string, string>()).ExitCode != 0)
            {
                return "fails";
            }
        }

        if (ran.Count == 0)
        {
            return "passes";
        }

        string[] whole = ["Check formatting", "dotnet build build.proj -c Release", "Test"];
        return (whole.All(ran.Contains), whole.Any(ran.Contains), ran.Contains("Coverage gate")) switch
        {
            (true, _, false) => "tests everything",
            (_, false, true) => "runs the gate",
            _ => string.Join(", ", ran),
        };
    }

    private static string Class(string name, string attribute) =>
        $"public class {name}Tests\n{{\n    [{attribute}]\n    public void {name}_probe_ran() => 1.ShouldBe(1);\n}}\n";

    private static Dictionary<string, string> Planned(string output) =>
        output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.Split(' ')).ToDictionary(parts => parts[1], parts => parts[0]);

    private static List<string> Ran(GeneratedProject project, string[] arguments)
    {
        var bin = Directory.CreateTempSubdirectory("fabric-integration-shards-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(bin, "dotnet"), IntegrationTestsOnly + "\n");
            Shell.Run(bin, "chmod", "+x", "dotnet").ExitCode.ShouldBe(0);
            var environment = new Dictionary<string, string>
            {
                ["PATH"] = $"{bin}:{Environment.GetEnvironmentVariable("PATH")}",
                ["DOTNET"] = Shell.Run(bin, "bash", "-c", "command -v dotnet").Output.Trim(),
            };
            var (exitCode, output) = Shell.Run(project.ProjectDirectory, environment, "bash", [".github/scripts/test.sh", .. arguments]);
            exitCode.ShouldBe(0, output);
            return [.. ProbeName().Matches(output).Select(match => match.Groups[1].Value).Distinct()];
        }
        finally
        {
            Directory.Delete(bin, recursive: true);
        }
    }

    [GeneratedRegex(@"passed \S*?(\w+)_probe_ran")]
    private static partial Regex ProbeName();
}
