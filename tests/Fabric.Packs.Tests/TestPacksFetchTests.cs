namespace Fabric.Packs.Tests;

/// <summary>
/// The pack record a pull request selects its test classes by is main's (#987, rule 5): the artifact <c>test-packs</c>
/// of the newest run of ci.yml on a push to main that has one. build/test-packs-fetch.sh finds that run in GitHub's
/// record of runs and downloads the artifact; without one, or without an answer, it writes nothing, and the selection
/// is then everything. GitHub is a stand-in on <c>PATH</c> (<see cref="GhStub"/>).
/// </summary>
public sealed class TestPacksFetchTests : IDisposable
{
    private const string MainCommit = "89abcdef0123456789abcdef0123456789abcdef";

    private readonly string work = Directory.CreateTempSubdirectory("fabric-packs-fetch-").FullName;
    private readonly GhStub gh = new();

    private string Target => Path.Combine(work, "test-packs");

    private string Record => Path.Combine(Target, "record.tsv");

    public void Dispose()
    {
        gh.Dispose();
        Directory.Delete(work, recursive: true);
    }

    [Fact]
    public void The_newest_run_on_main_that_has_the_record_is_downloaded()
    {
        gh.Runs(GhStub.Run(21, MainCommit, null), GhStub.Run(20, MainCommit, null), GhStub.Run(19, MainCommit, null), GhStub.Run(18, MainCommit, null));
        gh.Artifacts(21, ("test-results-fast", false), ("test-packs-old", false));
        gh.Artifacts(20, ("test-packs", true));
        gh.Artifacts(19, ("test-results-fast", false), ("test-packs", false));
        gh.Artifacts(18, ("test-packs", false));

        var (exitCode, output) = Fetch();

        exitCode.ShouldBe(0, output);
        File.Exists(Record).ShouldBeTrue(output);
        File.ReadAllText(Record).ShouldBe("record of run 19\n", output);
        gh.Calls.Count(call => call.StartsWith("gh run download", StringComparison.Ordinal)).ShouldBe(1, string.Join('\n', gh.Calls));
    }

    [Fact]
    public void The_runs_are_asked_for_as_the_completed_runs_of_ci_yml_on_a_push_to_main()
    {
        Fetch();

        gh.Calls.ShouldContain(
            call => call.StartsWith("gh api ", StringComparison.Ordinal)
                && call.Contains($"repos/{GhStub.RepositoryName}/actions/workflows/ci.yml/runs?event=push&branch=main&status=completed&per_page=20", StringComparison.Ordinal),
            string.Join('\n', gh.Calls));
    }

    [Fact]
    public void Without_a_run_that_has_the_record_nothing_is_written_and_the_plan_goes_on()
    {
        gh.Runs(GhStub.Run(21, MainCommit, null), GhStub.Run(20, MainCommit, null));
        gh.Artifacts(21, ("test-results-fast", false));
        gh.Artifacts(20, ("test-packs", true));

        var (exitCode, output) = Fetch();

        exitCode.ShouldBe(0, output);
        Written().ShouldBeEmpty(output);
        output.ShouldContain("::warning", Case.Sensitive, output);
        gh.Calls.ShouldNotContain(call => call.StartsWith("gh run download", StringComparison.Ordinal), string.Join('\n', gh.Calls));
    }

    [Fact]
    public void Without_any_run_nothing_is_written_and_the_plan_goes_on()
    {
        var (exitCode, output) = Fetch();

        exitCode.ShouldBe(0, output);
        Written().ShouldBeEmpty(output);
        output.ShouldContain("::warning", Case.Sensitive, output);
    }

    [Fact]
    public void When_GitHub_does_not_answer_nothing_is_written_and_the_plan_goes_on()
    {
        gh.Runs(GhStub.Run(19, MainCommit, null));
        gh.Artifacts(19, ("test-packs", false));
        gh.Fail();

        var (exitCode, output) = Fetch();

        exitCode.ShouldBe(0, output);
        Written().ShouldBeEmpty(output);
        output.ShouldContain("::warning", Case.Sensitive, output);
    }

    private string[] Written() => Directory.Exists(Target) ? Directory.GetFileSystemEntries(Target) : [];

    private (int ExitCode, string Output) Fetch() =>
        Shell.Run(Repository.Root, gh.Environment, "bash", "build/test-packs-fetch.sh", Target);
}
