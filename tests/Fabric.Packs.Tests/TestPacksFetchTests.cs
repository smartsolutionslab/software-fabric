using System.Text.Json.Nodes;

namespace Fabric.Packs.Tests;

/// <summary>
/// The pack record a pull request selects its test classes by is main's (#987, rule 5): the artifact <c>test-packs</c>
/// of a run of ci.yml on a push to main. build/test-packs-fetch.sh takes the newest run of a commit in the history of
/// the pull request's base that has one (#1033), and writes beside the record the paths changed from that commit to the
/// base. The commit is the one GitHub's record of runs names, never one the artifact names. Without such a run, or
/// without an answer, it writes nothing, and a changed pack then selects everything. GitHub is a stand-in on
/// <c>PATH</c> (<see cref="GhStub"/>); the repository is one of the test's own.
/// </summary>
public sealed class TestPacksFetchTests : IDisposable
{
    private const string UnknownCommit = "0123456789abcdef0123456789abcdef01234567";

    private static readonly string Script = Path.Combine(Repository.Root, "build", "test-packs-fetch.sh");
    private static readonly string InputsScript = Path.Combine(Repository.Root, "build", "test-inputs.sh");

    private readonly string work = Directory.CreateTempSubdirectory("fabric-packs-fetch-").FullName;
    private readonly GhStub gh = new();
    private readonly string repository;
    private readonly string first;
    private readonly string second;
    private readonly string third;
    private readonly string other;

    public TestPacksFetchTests()
    {
        // main is first, second, third, each of another fingerprint (build/test-inputs.sh); other branches off first.
        repository = Directory.CreateDirectory(Path.Combine(work, "repository")).FullName;
        Git("init", "--quiet", "--initial-branch", "main");
        Write("src/a", "first\n");
        first = Commit();
        Git("checkout", "--quiet", "-b", "other");
        Write("src/other", "on a branch\n");
        other = Commit();
        Git("checkout", "--quiet", "main");
        Write("src/a", "second\n");
        Write("docs/m.md", "on main\n");
        second = Commit();
        Write("tests/t", "third\n");
        third = Commit();
    }

    private string Target => Path.Combine(work, "test-packs");

    private string Record => Path.Combine(Target, "record.tsv");

    private string Since => Path.Combine(Target, "since.txt");

    public void Dispose()
    {
        gh.Dispose();

        // Git's object files are read-only.
        foreach (var file in Directory.EnumerateFiles(work, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(work, recursive: true);
    }

    [Fact]
    public void The_newest_run_of_a_commit_in_the_base_s_history_that_has_the_record_is_used()
    {
        gh.Runs(GhStub.Run(21, UnknownCommit, null), GhStub.Run(20, third, null), GhStub.Run(19, second, null), GhStub.Run(18, first, null));
        gh.Artifacts(21, ("test-packs", false));
        gh.Artifacts(20, ("test-results-fast", false), ("test-packs-old", false));
        gh.Artifacts(19, ("test-packs", true));
        gh.Artifacts(18, ("test-results-fast", false), ("test-packs", false));
        var record = GiveRecord(18, first);

        var (exitCode, output) = Fetch("main");

        exitCode.ShouldBe(0, output);
        Written().ShouldBe(["record.tsv", "since.txt"], output);
        File.ReadAllText(Record).ShouldBe(record, output);
        File.ReadAllLines(Since).ShouldBe(["docs/m.md", "src/a", "tests/t"], ignoreOrder: true, output);
        Downloads().ShouldBe(["18"], output);
    }

    [Fact]
    public void Of_two_runs_with_a_record_the_newer_is_used()
    {
        gh.Runs(GhStub.Run(19, second, null), GhStub.Run(18, first, null));
        var record = GiveRecord(19, second);
        GiveRecord(18, first);

        var (exitCode, output) = Fetch(third);

        exitCode.ShouldBe(0, output);
        Written().ShouldBe(["record.tsv", "since.txt"], output);
        File.ReadAllText(Record).ShouldBe(record, output);
        File.ReadAllLines(Since).ShouldBe(["tests/t"], output);
        Downloads().ShouldBe(["19"], output);
    }

    [Fact]
    public void The_log_names_the_run_its_commit_and_how_far_the_base_is_from_it()
    {
        gh.Runs(GhStub.Run(18, first, null));
        GiveRecord(18, first);

        var (exitCode, output) = Fetch("main");

        exitCode.ShouldBe(0, output);
        output.ShouldContain(
            $"The pack record is that of run 18 on main, of commit {first}, 2 commit(s) before the base {third}; 3 path(s) changed between them.",
            Case.Sensitive);
    }

    [Theory]
    [InlineData("a commit newer than the base")]
    [InlineData("a commit on another branch")]
    [InlineData("a commit that is not in the clone")]
    [InlineData("a branch's name for a commit")]
    [InlineData("an expression for a commit")]
    [InlineData("a shortened commit")]
    [InlineData("a commit in capitals")]
    [InlineData("a run that is not a number")]
    public void A_run_that_is_not_of_a_commit_in_the_base_s_history_is_not_used_and_its_artifacts_are_not_listed(string run)
    {
        // The base is the second commit; every run has a record that is its commit's.
        var listed = run switch
        {
            "a commit newer than the base" => GhStub.Run(21, third, null),
            "a commit on another branch" => GhStub.Run(21, other, null),
            "a commit that is not in the clone" => GhStub.Run(21, UnknownCommit, null),
            "a branch's name for a commit" => GhStub.Run(21, "main~1", null),
            "an expression for a commit" => GhStub.Run(21, $"{first}^{{commit}}", null),
            "a shortened commit" => GhStub.Run(21, first[..12], null),
            "a commit in capitals" => GhStub.Run(21, first.ToUpperInvariant(), null),
            _ => NamedRun("21x", first),
        };
        gh.Runs(listed);
        GiveRecord(21, run switch
        {
            "a commit newer than the base" => third,
            "a commit on another branch" => other,
            "a branch's name for a commit" => second,
            _ => first,
        });

        var (exitCode, output) = Fetch(second);

        exitCode.ShouldBe(0, output);
        Written().ShouldBeEmpty(output);
        output.ShouldContain("::warning title=pack record::", Case.Sensitive);
        gh.Calls.ShouldNotContain(call => call.Contains("/artifacts", StringComparison.Ordinal), string.Join('\n', gh.Calls));
        Downloads().ShouldBeEmpty(output);
    }

    [Fact]
    public void A_run_of_a_commit_newer_than_the_base_is_passed_over_for_one_in_its_history()
    {
        gh.Runs(GhStub.Run(20, third, null), GhStub.Run(18, first, null));
        GiveRecord(20, third);
        var record = GiveRecord(18, first);

        var (exitCode, output) = Fetch(second);

        exitCode.ShouldBe(0, output);
        Written().ShouldBe(["record.tsv", "since.txt"], output);
        File.ReadAllText(Record).ShouldBe(record, output);
        File.ReadAllLines(Since).ShouldBe(["docs/m.md", "src/a"], ignoreOrder: true, output);
        Downloads().ShouldBe(["18"], output);
    }

    [Theory]
    [InlineData("the base's state")]
    [InlineData("no state")]
    [InlineData("its state after another line")]
    public void A_record_that_is_not_of_its_run_s_commit_is_not_used_nor_is_an_older_one(string says)
    {
        // The artifact may claim the base's own state; the commit is still the one GitHub says the run was of.
        gh.Runs(GhStub.Run(19, second, null), GhStub.Run(18, first, null));
        gh.Artifacts(19, ("test-packs", false));
        GiveRecord(18, first);
        switch (says)
        {
            case "the base's state":
                gh.Record(19, RecordOf(third));
                break;
            case "its state after another line":
                gh.Record(19, $"a line\n{RecordOf(second)}");
                break;
            default:
                break;
        }

        var (exitCode, output) = Fetch(third);

        exitCode.ShouldBe(0, output);
        Written().ShouldBeEmpty(output);
        Warning(output).ShouldContain("19", Case.Sensitive, "the warning names the run.");
        Warning(output).ShouldContain(second, Case.Sensitive, "the warning names the commit.");
        Downloads().ShouldBe(["19"], output);
    }

    [Fact]
    public void An_artifact_without_a_record_is_not_used_nor_is_an_older_one()
    {
        gh.Runs(GhStub.Run(19, second, null), GhStub.Run(18, first, null));
        gh.Artifacts(19, ("test-packs", false));
        gh.WithoutRecord(19);
        GiveRecord(18, first);

        var (exitCode, output) = Fetch(third);

        exitCode.ShouldBe(0, output);
        Written().ShouldBeEmpty(output);
        Warning(output).ShouldContain("19", Case.Sensitive, "the warning names the run.");
        Downloads().ShouldBe(["19"], output);
    }

    [Fact]
    public void A_record_of_the_base_itself_has_no_path_changed_since()
    {
        gh.Runs(GhStub.Run(20, third, null));
        var record = GiveRecord(20, third);

        var (exitCode, output) = Fetch(third);

        exitCode.ShouldBe(0, output);
        Written().ShouldBe(["record.tsv", "since.txt"], output);
        File.ReadAllText(Record).ShouldBe(record, output);
        File.ReadAllText(Since).ShouldBeEmpty(output);
    }

    [Fact]
    public void A_file_moved_since_the_record_is_listed_where_it_was_and_where_it_is()
    {
        Git("mv", "docs/m.md", "docs/moved.md");
        var fourth = Commit();
        gh.Runs(GhStub.Run(20, third, null));
        GiveRecord(20, third);

        var (exitCode, output) = Fetch(fourth);

        exitCode.ShouldBe(0, output);
        Written().ShouldBe(["record.tsv", "since.txt"], output);
        File.ReadAllLines(Since).ShouldBe(["docs/m.md", "docs/moved.md"], ignoreOrder: true, output);
    }

    [Fact]
    public void The_runs_are_asked_for_as_the_completed_runs_of_ci_yml_on_a_push_to_main()
    {
        var (_, output) = Fetch("main");

        gh.Calls.ShouldContain(
            call => call.StartsWith("gh api ", StringComparison.Ordinal)
                && call.Contains($"repos/{GhStub.RepositoryName}/actions/workflows/ci.yml/runs?event=push&branch=main&status=completed&per_page=20", StringComparison.Ordinal),
            $"{output}{string.Join('\n', gh.Calls)}");
    }

    [Theory]
    [InlineData("no run")]
    [InlineData("no unexpired record")]
    [InlineData("no answer")]
    [InlineData("an answer that is no list of runs")]
    [InlineData("a download that fails")]
    public void Without_a_record_to_be_had_nothing_is_written_and_the_plan_goes_on(string github)
    {
        if (github != "no run")
        {
            gh.Runs(GhStub.Run(20, third, null), GhStub.Run(19, second, null));
            GiveRecord(20, third);
        }

        switch (github)
        {
            case "no unexpired record":
                gh.Artifacts(20, ("test-results-fast", false));
                gh.Artifacts(19, ("test-packs", true));
                break;
            case "no answer":
                gh.Fail();
                break;
            case "an answer that is no list of runs":
                gh.UnreadableRuns();
                break;
            case "a download that fails":
                gh.FailDownloads();
                break;
            default:
                break;
        }

        var (exitCode, output) = Fetch("main");

        exitCode.ShouldBe(0, output);
        Written().ShouldBeEmpty(output);
        output.ShouldContain("::warning title=pack record::", Case.Sensitive);
        Downloads().Length.ShouldBe(github == "a download that fails" ? 1 : 0, output);
    }

    [Fact]
    public void Without_a_base_the_call_is_refused()
    {
        var (exitCode, output) = Fetch();

        exitCode.ShouldBe(2, output);
        gh.Calls.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("no-such-branch")]
    [InlineData(UnknownCommit)]
    [InlineData("main^{tree}")]
    public void A_base_that_is_not_a_commit_is_refused(string commit)
    {
        var (exitCode, output) = Fetch(commit);

        exitCode.ShouldBe(2, output);
        gh.Calls.ShouldBeEmpty();
        Written().ShouldBeEmpty(output);
    }

    /// <summary>A run as GitHub lists it, but with an id that is not a number.</summary>
    private static JsonObject NamedRun(string id, string headSha)
    {
        var run = GhStub.Run(0, headSha, null);
        run["id"] = id;
        return run;
    }

    private static string Warning(string output) =>
        output.Split('\n').SingleOrDefault(line => line.StartsWith("::warning title=pack record::", StringComparison.Ordinal)).ShouldNotBeNull(output);

    private string[] Written() => Directory.Exists(Target) ? [.. Directory.GetFileSystemEntries(Target).Select(entry => Path.GetFileName(entry)).Order(StringComparer.Ordinal)] : [];

    /// <summary>The runs whose artifact was downloaded, in order.</summary>
    private string[] Downloads() =>
        [.. gh.Calls.Where(call => call.StartsWith("gh run download ", StringComparison.Ordinal)).Select(call => call.Split(' ').First(word => word.All(char.IsAsciiDigit)))];

    /// <summary>Gives the run an unexpired record that says it is of the commit, and returns the record.</summary>
    private string GiveRecord(long run, string commit)
    {
        var record = RecordOf(commit);
        gh.Artifacts(run, ("test-packs", false));
        gh.Record(run, record);
        return record;
    }

    /// <summary>A record as main's full run of the commit writes it: its first line is the commit's fingerprint.</summary>
    private string RecordOf(string commit)
    {
        var (exitCode, inputs) = Shell.Run(repository, "bash", InputsScript, commit);
        exitCode.ShouldBe(0, inputs);
        return $"# inputs {inputs.Trim()}\nFabric.Packs.Tests.ATests\tbackend.x\n";
    }

    private (int ExitCode, string Output) Fetch(params string[] arguments) =>
        Shell.Run(repository, gh.Environment, "bash", [Script, Target, .. arguments]);

    private void Write(string relativePath, string content)
    {
        var path = Path.Combine(repository, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    /// <summary>Commits everything and returns the commit.</summary>
    private string Commit()
    {
        Git("add", "--all");
        Git("commit", "--quiet", "--message", "change");
        var (exitCode, output) = Shell.Run(repository, "git", "rev-parse", "HEAD");
        exitCode.ShouldBe(0, output);
        return output.Trim();
    }

    private void Git(params string[] arguments)
    {
        var (exitCode, output) = Shell.Run(
            repository,
            "git",
            ["-c", "user.name=test", "-c", "user.email=test@example.invalid", "-c", "commit.gpgsign=false", .. arguments]);
        exitCode.ShouldBe(0, output);
    }
}
