using System.Text.Json.Nodes;

namespace Fabric.Packs.Tests;

/// <summary>
/// Which earlier results a run may keep (#987, rule 4) is read from GitHub's record of runs, which no job of a pull
/// request can write: build/ci-passed.sh lists the successful runs of ci.yml on the pull request's branch and prints
/// <c>digest, run</c> for each that was of this pull request in this repository, of a commit whose diff has this
/// head's fingerprint (recomputed from git), and that left a <c>ci-passed-&lt;digest&gt;</c> artifact. GitHub is a
/// stand-in on <c>PATH</c> (<see cref="GhStub"/>); the repository is one of the test's own.
/// </summary>
public sealed class CiPassedTests : IDisposable
{
    private const int PullRequest = 7;
    private const string Digest = "5555555555555555555555555555555555555555555555555555555555555555";
    private const string OtherDigest = "6666666666666666666666666666666666666666666666666666666666666666";
    private const string UnknownCommit = "0123456789abcdef0123456789abcdef01234567";

    private static readonly string Script = Path.Combine(Repository.Root, "build", "ci-passed.sh");

    private readonly string work = Directory.CreateTempSubdirectory("fabric-passed-").FullName;
    private readonly GhStub gh = new();
    private readonly string repository;
    private readonly string beforeMerge;
    private readonly string head;
    private readonly string otherDiff;

    public CiPassedTests()
    {
        // feature changes src/a; main moves on and is merged into feature, which leaves feature's own diff as it was.
        // other is a branch with another diff.
        repository = Directory.CreateDirectory(Path.Combine(work, "repository")).FullName;
        Git("init", "--quiet", "--initial-branch", "main");
        Write("src/a", "first\n");
        Commit();
        Git("checkout", "--quiet", "-b", "other");
        Write("src/b", "another change\n");
        Commit();
        otherDiff = Head();
        Git("checkout", "--quiet", "-b", "feature", "main");
        Write("src/a", "second\n");
        Commit();
        beforeMerge = Head();
        Git("checkout", "--quiet", "main");
        Write("docs/m", "on main\n");
        Commit();
        Git("checkout", "--quiet", "feature");
        Git("merge", "--quiet", "--no-edit", "main");
        head = Head();
    }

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
    public void A_run_of_this_pull_request_s_diff_that_left_its_digest_is_printed_with_its_page()
    {
        gh.Runs(GhStub.Run(11, beforeMerge, PullRequest));
        gh.Artifacts(11, ("test-results-fast", false), ($"ci-passed-{Digest}", false));

        var (exitCode, output, errors) = Passed();

        exitCode.ShouldBe(0, errors);
        output.ShouldBe($"{Digest} {GhStub.Url(11)}\n", errors);
    }

    [Fact]
    public void The_runs_are_asked_for_as_the_successful_pull_request_runs_of_ci_yml_on_the_head_branch()
    {
        Passed();

        gh.Calls.ShouldContain(
            call => call.StartsWith("gh api ", StringComparison.Ordinal)
                && call.Contains($"repos/{GhStub.RepositoryName}/actions/workflows/ci.yml/runs?event=pull_request&status=success&branch=feature&per_page=20", StringComparison.Ordinal),
            string.Join('\n', gh.Calls));
    }

    [Fact]
    public void Every_run_that_counts_is_printed_newest_first_and_no_other()
    {
        gh.Runs(
            GhStub.Run(16, head, PullRequest),
            GhStub.Run(15, otherDiff, PullRequest),
            GhStub.Run(14, beforeMerge, PullRequest + 1),
            GhStub.Run(13, beforeMerge, PullRequest),
            GhStub.Run(12, beforeMerge, PullRequest),
            GhStub.Run(11, beforeMerge, PullRequest));
        gh.Artifacts(16, ($"ci-passed-{OtherDigest}", false));
        gh.Artifacts(15, ($"ci-passed-{Digest}", false));
        gh.Artifacts(14, ($"ci-passed-{Digest}", false));
        gh.Artifacts(13, ("test-results-1", false));
        gh.Artifacts(12, ($"ci-passed-{Digest}", true));
        gh.Artifacts(11, ($"ci-passed-{Digest}", false));

        var (exitCode, output, errors) = Passed();

        exitCode.ShouldBe(0, errors);
        output.ShouldBe($"{OtherDigest} {GhStub.Url(16)}\n{Digest} {GhStub.Url(11)}\n", errors);
    }

    [Theory]
    [InlineData("another pull request")]
    [InlineData("no pull request")]
    [InlineData("another repository")]
    [InlineData("another fingerprint")]
    [InlineData("an unknown commit")]
    [InlineData("an expired artifact")]
    [InlineData("a digest that is too short")]
    [InlineData("a digest that is not hexadecimal")]
    [InlineData("a digest with something after it")]
    [InlineData("no artifact")]
    public void A_run_that_does_not_count_is_not_printed(string run)
    {
        JsonObject listed = run switch
        {
            "another pull request" => GhStub.Run(11, beforeMerge, PullRequest + 1),
            "no pull request" => GhStub.Run(11, beforeMerge, null),
            "another repository" => GhStub.Run(11, beforeMerge, PullRequest, "mallory/shop"),
            "another fingerprint" => GhStub.Run(11, otherDiff, PullRequest),
            "an unknown commit" => GhStub.Run(11, UnknownCommit, PullRequest),
            _ => GhStub.Run(11, beforeMerge, PullRequest),
        };
        gh.Runs(listed);
        switch (run)
        {
            case "an expired artifact":
                gh.Artifacts(11, ($"ci-passed-{Digest}", true));
                break;
            case "a digest that is too short":
                gh.Artifacts(11, ($"ci-passed-{Digest[1..]}", false));
                break;
            case "a digest that is not hexadecimal":
                gh.Artifacts(11, ($"ci-passed-g{Digest[1..]}", false));
                break;
            case "a digest with something after it":
                gh.Artifacts(11, ($"ci-passed-{Digest} https://example.invalid/run", false), ($"ci-passed-{Digest}5", false));
                break;
            case "no artifact":
                break;
            default:
                gh.Artifacts(11, ($"ci-passed-{Digest}", false));
                break;
        }

        var (exitCode, output, errors) = Passed();

        exitCode.ShouldBe(0, errors);
        output.ShouldBeEmpty($"a run with {run} keeps no result. {errors}");
    }

    [Fact]
    public void When_GitHub_does_not_answer_nothing_is_kept_and_the_plan_goes_on()
    {
        gh.Runs(GhStub.Run(11, beforeMerge, PullRequest));
        gh.Artifacts(11, ($"ci-passed-{Digest}", false));
        gh.Fail();

        var (exitCode, output, errors) = Passed();

        exitCode.ShouldBe(0, errors);
        output.ShouldBeEmpty(errors);
        errors.ShouldContain("::warning", Case.Sensitive, errors);
    }

    /// <summary>Runs the script for the pull request, its head branch, the base and the head, in the repository.</summary>
    private (int ExitCode, string Output, string Errors) Passed()
    {
        var stderr = Path.Combine(work, "stderr.txt");
        var (exitCode, output) = Shell.Run(
            repository,
            gh.Environment,
            "bash",
            "-c",
            "\"$0\" \"${@:2}\" 2> \"$1\"",
            Script,
            stderr,
            PullRequest.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "feature",
            "main",
            head);
        return (exitCode, output, File.Exists(stderr) ? File.ReadAllText(stderr) : string.Empty);
    }

    private string Head()
    {
        var (exitCode, output) = Shell.Run(repository, "git", "rev-parse", "HEAD");
        exitCode.ShouldBe(0, output);
        return output.Trim();
    }

    private void Write(string relativePath, string content)
    {
        var path = Path.Combine(repository, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private void Commit()
    {
        Git("add", "--all");
        Git("commit", "--quiet", "--message", "change");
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
