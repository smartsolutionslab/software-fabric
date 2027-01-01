using System.Text.RegularExpressions;
using YamlDotNet.RepresentationModel;

namespace Fabric.Packs.Tests;

/// <summary>
/// The tests run in shards, in parallel (ci.yml): build/test-shards.txt names the classes of each shard, one more
/// shard runs every class of Fabric.Packs.Tests the file does not name, and build/tests-all-ran.sh fails the build job
/// unless every test method of every assembly is in some shard's report. A shard can be lost; a test cannot. The other
/// test projects run before any shard, in the fast stage (#987), and on a pull request whose change can alter only
/// some classes, only those are owed (--selected): each of their methods ran in one shard, and no other method ran.
/// </summary>
public sealed class TestShardTests : IDisposable
{
    private const string TestType = "Fabric.Packs.Tests.TestShardTests";

    private static readonly string ShardFile = Path.Combine(Repository.Root, "build", "test-shards.txt");

    /// <summary>This assembly's test methods, as the runner lists them: <c>Namespace.Class.Method</c>.</summary>
    private static readonly Lazy<string[]> Methods = new(() =>
    {
        var (exitCode, output) = DotNet.Run(Repository.Root, new Dictionary<string, string>(), typeof(TestShardTests).Assembly.Location, "-list", "methods");
        exitCode.ShouldBe(0, output);
        return [.. output.Split('\n').Select(line => line.Trim()).Where(line => line.StartsWith("Fabric.", StringComparison.Ordinal))];
    });

    private readonly string reports = Directory.CreateTempSubdirectory("fabric-reports-").FullName;

    public void Dispose() => Directory.Delete(reports, recursive: true);

    [Fact]
    public void An_assembly_whose_every_test_method_is_in_some_report_passes()
    {
        var methods = Methods.Value;
        WriteReport("shard-1", methods[..(methods.Length / 2)]);
        WriteReport("shard-2", methods[(methods.Length / 2)..]);

        var (exitCode, output) = Check();

        exitCode.ShouldBe(0, output);
        output.ShouldContain($"Fabric.Packs.Tests: {methods.Length} test methods, every one ran", Case.Sensitive, output);
    }

    [Fact]
    public void The_check_prints_each_class_s_time_so_the_shards_can_be_rebalanced()
    {
        WriteReport("shard-1", [$"{TestType}.First", $"{TestType}.Second"], time: "1.25");
        WriteReport("shard-2", ["Fabric.Packs.Tests.OtherTests.Only"], time: "40.5");

        var (_, output) = Check();

        output.ShouldContain("seconds  tests  class (from the reports, slowest first)\n     40.5      1  Fabric.Packs.Tests.OtherTests\n      2.5      2  " + TestType + "\n", Case.Sensitive, output);
    }

    [Fact]
    public void A_test_method_in_no_report_fails_the_check_and_is_named()
    {
        var methods = Methods.Value;
        var lost = $"{TestType}.{nameof(A_test_method_in_no_report_fails_the_check_and_is_named)}";
        WriteReport("shard-1", [.. methods.Where(method => method != lost)]);

        var (exitCode, output) = Check();

        exitCode.ShouldBe(1, output);
        output.ShouldContain($"Fabric.Packs.Tests: these test methods ran in no shard:\n  {lost}", Case.Sensitive, output);
    }

    [Fact]
    public void A_test_method_that_ran_in_two_shards_fails_the_check_and_is_named()
    {
        var twice = $"{TestType}.{nameof(A_test_method_that_ran_in_two_shards_fails_the_check_and_is_named)}";
        WriteReport("shard-1", Methods.Value);
        WriteReport("shard-2", [twice]);

        var (exitCode, output) = Check();

        exitCode.ShouldBe(1, output);
        output.ShouldContain($"Fabric.Packs.Tests: these test methods ran in more than one shard:\n  {twice}\n", Case.Sensitive, output);
    }

    [Fact]
    public void An_assembly_without_any_report_fails_the_check()
    {
        WriteReport("shard-1", ["Fabric.Other.Tests.SomeTests.Something"], "Fabric.Other.Tests");

        var (exitCode, output) = Check();

        exitCode.ShouldBe(1, output);
        output.ShouldContain("Fabric.Packs.Tests: these test methods ran in no shard:\n", Case.Sensitive, output);
        output.ShouldContain($"\n  {TestType}.{nameof(An_assembly_without_any_report_fails_the_check)}\n", Case.Sensitive, output);
    }

    [Fact]
    public void Every_class_a_shard_names_has_tests_and_is_named_once()
    {
        var classes = Methods.Value.Select(method => method[..method.LastIndexOf('.')]).ToHashSet(StringComparer.Ordinal);
        var named = ShardClasses().SelectMany(shard => shard).ToArray();

        named.ShouldNotBeEmpty();
        named.Where(name => !classes.Contains(name)).ShouldBeEmpty("build/test-shards.txt names classes that have no tests");
        named.GroupBy(name => name).Where(group => group.Count() > 1).Select(group => group.Key).ShouldBeEmpty("build/test-shards.txt names a class twice");
    }

    [Fact]
    public void The_workflow_runs_every_shard_and_the_rest_and_the_build_job_checks_them()
    {
        var jobs = (YamlMappingNode)Workflow()["jobs"];
        var tests = (YamlMappingNode)jobs["tests"];
        var strategy = (YamlMappingNode)tests["strategy"];
        var shard = ((YamlMappingNode)strategy["matrix"])["shard"] as YamlScalarNode;

        shard.ShouldNotBeNull("the shards are the plan job's matrix, not a list in the workflow.");
        shard.Value.ShouldBe("${{ fromJSON(needs.plan.outputs.matrix) }}");
        Scalar(strategy, "max-parallel").ShouldBe("${{ fromJSON(vars.CI_TEST_MAX_PARALLEL || '10') }}", "a run leaves runners to other runs and other repositories, how many the owner sets without a pull request (#986).");
        Scalar(tests, "name").ShouldBe("test-${{ matrix.shard }}");
        Needs(jobs, "build").ShouldBe(["fast", "plan", "tests", "profiles", "profile"], ignoreOrder: true);
        File.ReadAllText(Path.Combine(Repository.Root, ".github", "workflows", "ci.yml")).ShouldContain("build/tests-all-ran.sh");

        // Without a list of changes and without test times, the plan's matrix is build/test-shards.txt's shards and the rest.
        var missing = Path.Combine(reports, "missing");
        var (exitCode, output) = Shell.Run(Repository.Root, "bash", "-c", "build/ci-plan.sh \"$0\" \"$0\" build/test-shards.txt", missing);
        exitCode.ShouldBe(0, output);
        var matrix = output.Split('\n').SingleOrDefault(line => line.StartsWith("matrix=", StringComparison.Ordinal));
        matrix.ShouldNotBeNull(output);
        System.Text.Json.JsonSerializer.Deserialize<int[]>(matrix["matrix=".Length..]).ShouldBe(Enumerable.Range(1, ShardClasses().Count + 1));
    }

    [Fact]
    public void The_workflow_s_fast_stage_builds_and_runs_the_other_test_projects_before_any_shard()
    {
        var jobs = (YamlMappingNode)Workflow()["jobs"];
        jobs.Children.ShouldContainKey(new YamlScalarNode("fast"));
        var fast = (YamlMappingNode)jobs["fast"];
        var steps = ((YamlSequenceNode)fast["steps"]).Children.Cast<YamlMappingNode>().ToList();

        fast.Children.ShouldNotContainKey(new YamlScalarNode("needs"), "the fast stage goes first.");
        fast.Children.ShouldNotContainKey(new YamlScalarNode("if"), "the fast stage runs on every push, on a draft too.");
        var build = steps.FindIndex(step => Scalar(step, "run") == "dotnet build Fabric.slnx -c Release");
        var test = steps.FindIndex(step => Scalar(step, "run") is { } run && run.TrimStart().StartsWith("build/test-shard.sh fast ", StringComparison.Ordinal));
        build.ShouldBeGreaterThan(-1, "the Release build carries the style rules.");
        test.ShouldBeGreaterThan(build);
        Scalar(steps[test], "run").ShouldBe("build/test-shard.sh fast \"$RUNNER_TEMP/test-results\"", "a filter after it would leave tests out.");
        var upload = steps.SingleOrDefault(step => Scalar(step, "uses")?.StartsWith("actions/upload-artifact@", StringComparison.Ordinal) == true);
        upload.ShouldNotBeNull("the build job checks the fast stage's reports with the shards'.");
        Scalar((YamlMappingNode)upload["with"], "name").ShouldBe("test-results-fast");
        Needs(jobs, "tests").ShouldBe(["fast", "plan"], ignoreOrder: true);
    }

    [Fact]
    public void A_shard_past_the_rest_is_refused()
    {
        var past = ShardClasses().Count + 2;

        var (exitCode, output) = Shell.Run(Repository.Root, "bash", "build/test-shard.sh", past.ToString(System.Globalization.CultureInfo.InvariantCulture));

        exitCode.ShouldBe(1, output);
        output.ShouldContain($"There is no shard {past}", Case.Sensitive, output);
    }

    [Fact]
    public void The_rest_shard_runs_only_Fabric_Packs_Tests_and_writes_its_one_report()
    {
        // The other test projects run in the fast stage (#987); this split leaves the rest shard one class to run.
        var kept = typeof(KestrelEndpointsTests).FullName!;
        var named = Classes(typeof(TestShardTests).Assembly.Location).Where(type => type != kept).ToArray();
        var split = Path.Combine(reports, "split.txt");
        File.WriteAllText(split, string.Join(' ', named) + "\n");
        var results = Path.Combine(reports, "results", "shard-2");

        var (exitCode, output) = Shell.Run(Repository.Root, "bash", "build/test-shard.sh", "2", results, split);

        exitCode.ShouldBe(0, output);
        Directory.GetFiles(results, "*.xml").Select(Path.GetFileName).ShouldBe(["Fabric.Packs.Tests-shard-2.xunit.xml"], output);
        System.Xml.Linq.XDocument.Load(Path.Combine(results, "Fabric.Packs.Tests-shard-2.xunit.xml")).Descendants("test")
            .Select(test => test.Attribute("type")!.Value).Distinct().ShouldBe([kept]);
    }

    /// <summary>
    /// One class of each assembly runs here; that the fast stage runs all of them is the next test's, and the build job
    /// checks it in every run.
    /// </summary>
    [Fact]
    public void Each_test_project_of_the_fast_stage_writes_its_own_report_and_the_check_reads_each()
    {
        // The reports used to be named after the instant they were written, so two assemblies finishing together wrote
        // one file and the check found the other's tests in no shard (#795).
        Dictionary<string, string> classes = new()
        {
            ["Fabric.Core.Tests"] = "Fabric.Core.Tests.Catalog.ConditionParserTests",
            ["Fabric.Cli.Tests"] = "Fabric.Cli.Tests.VersionOptionTests",
        };
        var results = Path.Combine(reports, "results", "fast");
        string[] filters = [.. classes.Values.SelectMany(name => new[] { "--filter-class", name })];

        var (shardExitCode, shardOutput) = Shell.Run(Repository.Root, "bash", ["build/test-shard.sh", "fast", results, .. filters]);

        shardExitCode.ShouldBe(0, shardOutput);
        shardOutput.ShouldNotContain("grep:", Case.Sensitive, "the filter is not the name of a split.");
        Directory.GetFiles(results, "*.xml").Select(Path.GetFileName)
            .ShouldBe(classes.Keys.Select(assembly => $"{assembly}-shard-fast.xunit.xml"), ignoreOrder: true, shardOutput);
        foreach (var (assembly, type) in classes)
        {
            var path = typeof(TestShardTests).Assembly.Location.Replace("Fabric.Packs.Tests", assembly, StringComparison.Ordinal);
            var selected = Path.Combine(reports, $"{assembly}.txt");
            File.WriteAllLines(selected, [type]);

            var (exitCode, output) = Shell.Run(
                Repository.Root, "bash", "build/tests-all-ran.sh", "--selected", assembly, selected, Path.Combine(reports, "results"), path);

            exitCode.ShouldBe(0, output);
            output.ShouldMatch($@"{Regex.Escape(assembly)}: [1-9]\d* of \d+ test methods were selected, every one ran in one shard", output);
        }
    }

    [Fact]
    public void The_fast_stage_runs_every_test_project_but_Fabric_Packs_Tests_whole()
    {
        var bin = Path.Combine(reports, "bin");
        var calls = Path.Combine(reports, "calls");
        Directory.CreateDirectory(bin);
        Shell.Run(Repository.Root, "bash", "-c", "printf '#!/bin/sh\necho \"$*\" >> \"$CALLS\"\n' > \"$0/dotnet\" && chmod +x \"$0/dotnet\"", bin).ExitCode.ShouldBe(0);

        var (exitCode, output) = Shell.Run(
            Repository.Root,
            new Dictionary<string, string> { ["PATH"] = $"{bin}:{Environment.GetEnvironmentVariable("PATH")}", ["CALLS"] = calls },
            "bash",
            "build/test-shard.sh",
            "fast",
            "results");

        exitCode.ShouldBe(0, output);
        var projects = Directory.GetFiles(Path.Combine(Repository.Root, "tests"), "*.Tests.csproj", SearchOption.AllDirectories)
            .Select(project => Path.GetRelativePath(Repository.Root, project))
            .Where(project => !project.Contains("Fabric.Packs.Tests", StringComparison.Ordinal))
            .ToArray();
        projects.Length.ShouldBeGreaterThanOrEqualTo(2);
        File.ReadAllLines(calls).ShouldBe(
            projects.Select(project => $"test --project {project} -c Release --no-build --results-directory results --report-xunit-xml -p:TestShard=fast"),
            ignoreOrder: true);
    }

    [Fact]
    public void Selected_classes_whose_every_method_ran_pass_and_the_count_says_how_many_were_selected()
    {
        string[] selected = [TestType, typeof(TestSplitTests).FullName!];
        var owed = MethodsOf(selected);
        WriteReport("shard-1", owed);

        var (exitCode, output) = CheckSelected(selected);

        exitCode.ShouldBe(0, output);
        output.ShouldContain(
            $"Fabric.Packs.Tests: {owed.Length} of {Methods.Value.Length} test methods were selected, every one ran in one shard ({owed.Length} test cases)",
            Case.Sensitive,
            output);
    }

    [Fact]
    public void A_selected_test_method_in_no_report_fails_the_check_and_is_named_and_no_unselected_method_is()
    {
        string[] selected = [TestType, typeof(TestSplitTests).FullName!];
        var lost = $"{TestType}.{nameof(A_selected_test_method_in_no_report_fails_the_check_and_is_named_and_no_unselected_method_is)}";
        var unselected = Methods.Value.Except(MethodsOf(selected)).First();
        WriteReport("shard-1", [.. MethodsOf(selected).Where(method => method != lost)]);

        var (exitCode, output) = CheckSelected(selected);

        exitCode.ShouldBe(1, output);
        output.ShouldContain($"Fabric.Packs.Tests: these test methods ran in no shard:\n  {lost}\n", Case.Sensitive, output);
        output.ShouldNotContain($"  {unselected}\n", Case.Sensitive, "a method that was not selected is not owed.");
    }

    [Fact]
    public void A_test_method_that_ran_without_being_selected_fails_the_check_and_is_named()
    {
        string[] selected = [TestType];
        var stray = Methods.Value.Except(MethodsOf(selected)).First();
        WriteReport("shard-1", [.. MethodsOf(selected), stray]);

        var (exitCode, output) = CheckSelected(selected);

        exitCode.ShouldBe(1, output);
        output.ShouldContain($"Fabric.Packs.Tests: these test methods ran but were not selected:\n  {stray}\n", Case.Sensitive, output);
    }

    [Fact]
    public void A_selection_of_no_class_owes_no_method_and_needs_no_report()
    {
        var (exitCode, output) = CheckSelected([]);

        exitCode.ShouldBe(0, output);
        output.ShouldContain($"Fabric.Packs.Tests: 0 of {Methods.Value.Length} test methods were selected", Case.Sensitive, output);
    }

    [Fact]
    public void The_other_assemblies_are_checked_in_full_beside_a_selection()
    {
        string[] selected = [TestType];
        WriteReport("shard-1", MethodsOf(selected));
        var core = typeof(TestShardTests).Assembly.Location.Replace("Fabric.Packs.Tests", "Fabric.Core.Tests", StringComparison.Ordinal);

        var (exitCode, output) = CheckSelected(selected, core);

        exitCode.ShouldBe(1, output);
        output.ShouldContain("Fabric.Core.Tests: these test methods ran in no shard:\n", Case.Sensitive, output);
        output.ShouldContain($"Fabric.Packs.Tests: {MethodsOf(selected).Length} of {Methods.Value.Length} test methods were selected", Case.Sensitive, output);
    }

    [Fact]
    public void Times_are_not_written_for_a_selection()
    {
        var selected = Path.Combine(reports, "selected.txt");
        File.WriteAllLines(selected, [TestType]);
        WriteReport("shard-1", MethodsOf([TestType]));
        var times = Path.Combine(reports, "times.tsv");

        var (exitCode, output) = Shell.Run(
            Repository.Root, "bash", "build/tests-all-ran.sh", "--times", times, "--selected", "Fabric.Packs.Tests", selected, reports, typeof(TestShardTests).Assembly.Location);

        exitCode.ShouldBe(2, output);
        output.ShouldContain("Only a full run's times are kept.", Case.Sensitive, output);
        File.Exists(times).ShouldBeFalse();
    }

    /// <summary>The classes with tests in a test assembly, as its runner lists them.</summary>
    private static string[] Classes(string assembly)
    {
        var (exitCode, output) = DotNet.Run(Repository.Root, new Dictionary<string, string>(), assembly, "-list", "classes", "-noColor");
        exitCode.ShouldBe(0, output);
        return [.. output.Split('\n').Select(line => line.Trim()).Where(line => line.StartsWith("Fabric.", StringComparison.Ordinal))];
    }

    /// <summary>Each shard's classes; comments and blank lines are not shards.</summary>
    private static List<string[]> ShardClasses() =>
    [
        .. File.ReadAllLines(ShardFile)
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith('#'))
            .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries)),
    ];

    private static YamlMappingNode Workflow()
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(File.ReadAllText(Path.Combine(Repository.Root, ".github", "workflows", "ci.yml"))));
        return (YamlMappingNode)stream.Documents[0].RootNode;
    }

    private static string? Scalar(YamlMappingNode node, string key) =>
        node.Children.TryGetValue(new YamlScalarNode(key), out var value) ? (value as YamlScalarNode)?.Value : null;

    /// <summary>The jobs a job needs, whether the workflow names one or lists several.</summary>
    private static string[] Needs(YamlMappingNode jobs, string job) =>
        ((YamlMappingNode)jobs[job]).Children.TryGetValue(new YamlScalarNode("needs"), out var needs)
            ? needs is YamlSequenceNode list ? [.. list.Children.Select(node => ((YamlScalarNode)node).Value!)] : [((YamlScalarNode)needs).Value!]
            : [];

    /// <summary>The test methods of these classes of this assembly.</summary>
    private static string[] MethodsOf(string[] classes) =>
        [.. Methods.Value.Where(method => classes.Contains(method[..method.LastIndexOf('.')]))];

    /// <summary>The check with only these classes of this assembly selected, and any further assemblies in full.</summary>
    private (int ExitCode, string Output) CheckSelected(string[] classes, params string[] assemblies)
    {
        var selected = Path.Combine(reports, "selected.txt");
        File.WriteAllLines(selected, classes);
        return Shell.Run(
            Repository.Root,
            "bash",
            ["build/tests-all-ran.sh", "--selected", "Fabric.Packs.Tests", selected, reports, typeof(TestShardTests).Assembly.Location, .. assemblies]);
    }

    private (int ExitCode, string Output) Check() =>
        Shell.Run(Repository.Root, "bash", "build/tests-all-ran.sh", reports, typeof(TestShardTests).Assembly.Location);

    /// <summary>A report in the shape <c>--report-xunit-xml</c> writes, in its own directory as each shard's artifact is.</summary>
    private void WriteReport(string shard, IEnumerable<string> methods, string assembly = "Fabric.Packs.Tests", string time = "0.001")
    {
        var tests = methods.Select(method =>
        {
            var split = method.LastIndexOf('.');
            return $"""<test name="{method}" result="Pass" time="{time}" type="{method[..split]}" method="{method[(split + 1)..]}" />""";
        });
        var directory = Directory.CreateDirectory(Path.Combine(reports, shard)).FullName;
        File.WriteAllText(
            Path.Combine(directory, "report.xunit.xml"),
            $"""<assemblies schema-version="3"><assembly name="/runner/tests/{assembly}/bin/Release/net10.0/{assembly}.dll" total="1"><collection name="c">{string.Concat(tests)}</collection></assembly></assemblies>""");
    }
}
