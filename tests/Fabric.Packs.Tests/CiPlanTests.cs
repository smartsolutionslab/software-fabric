using System.Text.Json;

namespace Fabric.Packs.Tests;

/// <summary>
/// The plan job decides what a run owes (#987): build/ci-plan.sh takes the pull request's changed paths, its diff's
/// fingerprint and the affected profiles, and prints for <c>$GITHUB_OUTPUT</c> the selection of test classes
/// (build/test-select.sh), their split into shards (build/test-split.sh), the matrix of shard numbers, and whether the
/// test shards and profile jobs run, are not run because the pull request is a draft, or keep the result of an earlier
/// run of the same diff that owed the same.
/// </summary>
public sealed class CiPlanTests : IDisposable
{
    private const string Packs = "Fabric.Packs.Tests";
    private const string Fingerprint = "3333333333333333333333333333333333333333333333333333333333333333";
    private const string OtherFingerprint = "4444444444444444444444444444444444444444444444444444444444444444";
    private const string Affected = """["lean-crud"]""";
    private const string KeptRun = "https://github.com/example/software-fabric/actions/runs/7";

    private readonly string work = Directory.CreateTempSubdirectory("fabric-plan-").FullName;
    private readonly string tree;
    private readonly string fallback;
    private readonly string noHistory;
    private readonly string noRecord;

    public CiPlanTests()
    {
        // The classes are named after real ones: build/test-split.sh names only classes whose source exists.
        tree = Path.Combine(work, "tree");
        Write("tree/packs/backend/x/pack.yaml", "option: backend.x");
        Write($"tree/tests/{Packs}/AgGridTests.cs", "public sealed class AgGridTests", "{", "    [Fact]", "    public void It_runs() => Run();", "}");
        Write($"tree/tests/{Packs}/AgUiTests.cs", "public sealed class AgUiTests", "{", "    [Fact]", "    public void It_runs() => AgGridTests.Run();", "}");
        Write($"tree/tests/{Packs}/AnthropicTests.cs", "public sealed class AnthropicTests", "{", "    [Fact]", "    public void It_runs() => Run();", "}");
        fallback = Write("shards.txt", "# a comment", $"{Packs}.AgGridTests {Packs}.AgUiTests", $"{Packs}.AnthropicTests");
        noHistory = Path.Combine(work, "no-history.tsv");
        noRecord = Path.Combine(work, "no-record.tsv");
    }

    public void Dispose() => Directory.Delete(work, recursive: true);

    [Fact]
    public void Without_flags_everything_runs_and_no_result_can_be_kept()
    {
        var plan = Plan(noHistory);

        plan["selection"].ShouldBe("everything");
        plan["heavy"].ShouldBe("run");
        plan["digest"].ShouldBeEmpty();
        plan["selected"].ShouldBeEmpty();
        plan["reason"].ShouldNotBeEmpty();
        plan["reason"].ShouldNotContain('\n');
        Shards(plan).ShouldBe([$"{Packs}.AgGridTests {Packs}.AgUiTests", $"{Packs}.AnthropicTests"]);
        Matrix(plan).ShouldBe([1, 2, 3], "the shard after the split's last line runs the rest.");
        plan.GetValueOrDefault("kept-run", string.Empty).ShouldBeEmpty();
    }

    [Fact]
    public void A_draft_runs_no_heavy_job()
    {
        var plan = Plan(noHistory, "--changed", Changed("src/x"), "--fingerprint", Fingerprint, "--affected", Affected, "--draft");

        plan["heavy"].ShouldBe("draft");
        plan["selection"].ShouldBe("everything");
    }

    [Fact]
    public void A_change_to_documentation_alone_owes_no_shard()
    {
        var plan = Plan(noHistory, "--changed", Changed("docs/a.md", "README.md"), "--fingerprint", Fingerprint, "--affected", "[]");

        plan["selection"].ShouldBe("nothing");
        plan["matrix"].ShouldBe("[]");
        plan["shards"].ShouldBeEmpty();
        plan["selected"].ShouldBeEmpty();
        plan["heavy"].ShouldBe("run");
        plan["digest"].ShouldMatch("^[0-9a-f]{64}$");
    }

    [Fact]
    public void A_diff_that_passed_owing_the_same_keeps_that_run_s_result()
    {
        string[] call = ["--changed", Changed("src/x"), "--fingerprint", Fingerprint, "--affected", Affected];
        var first = Plan(noHistory, call);
        first["heavy"].ShouldBe("run");
        first["digest"].ShouldMatch("^[0-9a-f]{64}$");
        var passed = Write("ci-passed/passed", $"{first["digest"]} {KeptRun}");

        var second = Plan(noHistory, [.. call, "--passed", passed]);

        second["digest"].ShouldBe(first["digest"]);
        second["heavy"].ShouldBe("kept");
        second["kept-run"].ShouldBe(KeptRun);
        second["selection"].ShouldBe("everything");
    }

    [Fact]
    public void Of_several_runs_that_passed_the_first_that_owed_the_same_is_the_one_kept()
    {
        // The lines are build/ci-passed.sh's: digest and run, newest run first.
        string[] call = ["--changed", Changed("src/x"), "--fingerprint", Fingerprint, "--affected", Affected];
        var digest = Plan(noHistory, call)["digest"];
        var other = Plan(noHistory, "--changed", Changed("src/x"), "--fingerprint", OtherFingerprint, "--affected", Affected)["digest"];
        var passed = Write("ci-passed/passed", $"{other} {KeptRun}1", $"{digest} {KeptRun}2", $"{digest} {KeptRun}3");

        var plan = Plan(noHistory, [.. call, "--passed", passed]);

        other.ShouldNotBe(digest);
        plan["heavy"].ShouldBe("kept");
        plan["kept-run"].ShouldBe($"{KeptRun}2");
    }

    [Fact]
    public void A_line_that_is_not_this_digest_and_its_run_keeps_nothing()
    {
        string[] call = ["--changed", Changed("src/x"), "--fingerprint", Fingerprint, "--affected", Affected];
        var digest = Plan(noHistory, call)["digest"];

        var twoLines = Plan(noHistory, [.. call, "--passed", Write("ci-passed/two-lines", digest, KeptRun)]);
        var prefixed = Plan(noHistory, [.. call, "--passed", Write("ci-passed/prefixed", $"x{digest} {KeptRun}", $"{digest}0 {KeptRun}")]);

        twoLines["heavy"].ShouldBe("run", "a line is a digest and the run it is of.");
        prefixed["heavy"].ShouldBe("run", "a digest is matched whole.");
    }

    [Fact]
    public void A_draft_keeps_no_result()
    {
        string[] call = ["--changed", Changed("src/x"), "--fingerprint", Fingerprint, "--affected", Affected];
        var passed = Write("ci-passed/passed", $"{Plan(noHistory, call)["digest"]} {KeptRun}");

        var plan = Plan(noHistory, [.. call, "--passed", passed, "--draft"]);

        plan["heavy"].ShouldBe("draft");
    }

    [Theory]
    [InlineData("affected")]
    [InlineData("selection")]
    [InlineData("fingerprint")]
    public void A_diff_that_passed_owing_something_else_runs_again(string difference)
    {
        var passed = Write("ci-passed/passed", $"{Plan(noHistory, "--changed", Changed("src/x"), "--fingerprint", Fingerprint, "--affected", Affected)["digest"]} {KeptRun}");

        var plan = Plan(
            noHistory,
            "--changed",
            difference == "selection" ? Changed("docs/a.md") : Changed("src/x"),
            "--fingerprint",
            difference == "fingerprint" ? OtherFingerprint : Fingerprint,
            "--affected",
            difference == "affected" ? """["lean-crud","saas-standard-react"]""" : Affected,
            "--passed",
            passed);

        plan["heavy"].ShouldBe("run", $"the {difference} differs from the run that passed.");
        plan["digest"].ShouldNotBe(File.ReadAllLines(passed)[0].Split(' ')[0]);
        plan.GetValueOrDefault("kept-run", string.Empty).ShouldBeEmpty();
    }

    [Fact]
    public void Without_a_record_of_a_run_that_passed_the_heavy_jobs_run()
    {
        var plan = Plan(noHistory, "--changed", Changed("src/x"), "--fingerprint", Fingerprint, "--affected", Affected, "--passed", Path.Combine(work, "ci-passed", "passed"));

        plan["heavy"].ShouldBe("run");
    }

    [Fact]
    public void Selected_classes_are_split_into_as_many_shards_as_they_need()
    {
        var history = Write(
            "history.tsv",
            $"{Packs}\t{Packs}.AgGridTests\tserial\t300.0\t0.00\t1",
            $"{Packs}\t{Packs}.AgUiTests\tserial\t300.0\t0.00\t1",
            $"{Packs}\t{Packs}.AnthropicTests\tserial\t300.0\t0.00\t1");

        var plan = Plan(history, "--changed", Changed($"tests/{Packs}/AgGridTests.cs", "docs/a.md"), "--fingerprint", Fingerprint, "--affected", "[]");

        plan["selection"].ShouldBe("selected");
        plan["selected"].Split('\n').ShouldBe([$"{Packs}.AgGridTests", $"{Packs}.AgUiTests"]);
        var shards = Shards(plan);
        shards.Length.ShouldBe(1);
        shards[0].Split(' ').ShouldBe([$"{Packs}.AgGridTests", $"{Packs}.AgUiTests"], ignoreOrder: true);
        plan["matrix"].ShouldBe("[1]", "a selective run has no shard for the rest.");
        plan["heavy"].ShouldBe("run");
        plan["reason"].ShouldNotContain('\n');
    }

    [Fact]
    public void A_selection_without_test_times_runs_everything()
    {
        var plan = Plan(noHistory, "--changed", Changed($"tests/{Packs}/AgGridTests.cs"), "--fingerprint", Fingerprint, "--affected", "[]");

        plan["selection"].ShouldBe("everything");
        plan["reason"].ShouldContain("no test times are cached", Case.Insensitive);
        plan["selected"].ShouldBeEmpty();
        Shards(plan).ShouldBe([$"{Packs}.AgGridTests {Packs}.AgUiTests", $"{Packs}.AnthropicTests"]);
        Matrix(plan).ShouldBe([1, 2, 3]);
    }

    [Fact]
    public void The_digest_is_of_the_selection_as_it_runs()
    {
        // The same diff and profiles, selected with a history and everything without one: not the same owed tests.
        var history = Write("history.tsv", $"{Packs}\t{Packs}.AgGridTests\tserial\t300.0\t0.00\t1", $"{Packs}\t{Packs}.AgUiTests\tserial\t300.0\t0.00\t1");
        string[] call = ["--changed", Changed($"tests/{Packs}/AgGridTests.cs"), "--fingerprint", Fingerprint, "--affected", "[]"];

        var selected = Plan(history, call);
        var everything = Plan(noHistory, call);

        selected["selection"].ShouldBe("selected");
        everything["selection"].ShouldBe("everything");
        selected["digest"].ShouldNotBe(everything["digest"]);
    }

    [Fact]
    public void A_changed_pack_with_a_record_that_holds_runs_the_classes_that_used_it()
    {
        var plan = PlanWith(History(), PackRecord(), "--changed", Changed("packs/backend/x/t"), "--since", Write("since.txt"));

        plan["selection"].ShouldBe("selected", plan["reason"]);
        plan["selected"].ShouldBe($"{Packs}.AgGridTests");
        Shards(plan).ShouldBe([$"{Packs}.AgGridTests"]);
        plan["matrix"].ShouldBe("[1]");
    }

    [Fact]
    public void A_changed_pack_with_a_record_that_does_not_hold_for_the_base_runs_everything()
    {
        var plan = PlanWith(History(), PackRecord(), "--changed", Changed("packs/backend/x/t"), "--since", Write("since.txt", "docs/a.md", "src/x"));

        plan["selection"].ShouldBe("everything");
        plan["reason"].ShouldContain("does not hold for the base: src/x changed on main");
        plan["selected"].ShouldBeEmpty();
    }

    /// <summary>The shards of a plan: the split's lines that are not comments.</summary>
    private static string[] Shards(Dictionary<string, string> plan) =>
        [.. plan["shards"].Split('\n').Where(line => line.Length > 0 && !line.StartsWith('#'))];

    private static int[] Matrix(Dictionary<string, string> plan) => JsonSerializer.Deserialize<int[]>(plan["matrix"])!;

    /// <summary>
    /// What a step appends to <c>$GITHUB_OUTPUT</c>, by name: <c>name=value</c> lines, and multi-line values between
    /// <c>name&lt;&lt;delimiter</c> and the delimiter.
    /// </summary>
    private static Dictionary<string, string> Outputs(string output)
    {
        Dictionary<string, string> outputs = new(StringComparer.Ordinal);
        var lines = output.Split('\n');
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index];
            var heredoc = line.IndexOf("<<", StringComparison.Ordinal);
            var assignment = line.IndexOf('=', StringComparison.Ordinal);
            if (heredoc > 0 && (assignment < 0 || heredoc < assignment))
            {
                var delimiter = line[(heredoc + 2)..];
                List<string> value = [];
                for (index++; index < lines.Length && lines[index] != delimiter; index++)
                {
                    value.Add(lines[index]);
                }

                outputs[line[..heredoc]] = string.Join('\n', value);
            }
            else if (assignment > 0)
            {
                outputs[line[..assignment]] = line[(assignment + 1)..];
            }
        }

        return outputs;
    }

    /// <summary>Runs the script on the tree, with no pack record, and returns its outputs; its messages go to stderr.</summary>
    private Dictionary<string, string> Plan(string history, params string[] options) => PlanWith(history, noRecord, options);

    /// <summary>Runs the script on the tree with a pack record and returns its outputs; its messages go to stderr.</summary>
    private Dictionary<string, string> PlanWith(string history, string record, params string[] options)
    {
        var stderr = Path.Combine(work, "stderr.txt");
        var (exitCode, output) = Shell.Run(
            Repository.Root,
            "bash",
            ["-c", "build/ci-plan.sh \"$@\" 2> \"$0\"", stderr, "--repository", tree, .. options, history, record, fallback]);
        var errors = File.Exists(stderr) ? File.ReadAllText(stderr) : string.Empty;
        exitCode.ShouldBe(0, $"{output}{errors}");
        var outputs = Outputs(output);
        foreach (var name in (string[])["selection", "reason", "selected", "shards", "matrix", "digest", "heavy"])
        {
            outputs.ShouldContainKey(name, $"{output}{errors}");
        }

        return outputs;
    }

    /// <summary>Test times for every class of the tree, without which no selection is split.</summary>
    private string History() => Write(
        "history.tsv",
        $"{Packs}\t{Packs}.AgGridTests\tserial\t300.0\t0.00\t1",
        $"{Packs}\t{Packs}.AgUiTests\tserial\t300.0\t0.00\t1",
        $"{Packs}\t{Packs}.AnthropicTests\tserial\t300.0\t0.00\t1");

    /// <summary>A pack record in which only AgGridTests used backend.x.</summary>
    private string PackRecord() => Write(
        "record.tsv",
        "# inputs 1111111111111111111111111111111111111111111111111111111111111111",
        $"{Packs}.AgGridTests\tbackend.x",
        $"{Packs}.AgUiTests\tbackend.y",
        $"{Packs}.AnthropicTests\t");

    private string Changed(params string[] paths) => Write("changed", paths);

    private string Write(string name, params string[] lines)
    {
        var path = Path.Combine(work, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllLines(path, lines);
        return path;
    }
}
