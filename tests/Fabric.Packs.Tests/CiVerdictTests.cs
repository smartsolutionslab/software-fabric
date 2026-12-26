namespace Fabric.Packs.Tests;

/// <summary>
/// The build job is the one check that says a pull request may merge (#987). build/ci-verdict.sh is its first step: from
/// the results of the plan, fast, tests, profiles and profile jobs and what was owed, it fails the job, or passes it with a
/// notice naming what was not run and why, and says whether the checks of the test reports follow (<c>check=</c>). It
/// never passes for tests or profiles that were owed and did not run: a skipped check counts as a passed one (#986).
/// </summary>
public sealed class CiVerdictTests
{
    private const string Run = "https://github.com/example/software-fabric/actions/runs/1";

    /// <summary>
    /// The verdict's last arguments when the change affects no profile: the profiles job passed, listed none, and the
    /// profile jobs stayed skipped.
    /// </summary>
    private static readonly string[] NoProfile = ["success", "[]", "skipped"];

    /// <summary>
    /// Every row of the verdict's table: the plan, fast and tests results, what the plan said of the heavy jobs, its
    /// matrix, its reason and the run a kept result is of; then the exit code, the <c>check=</c> value (empty for none)
    /// and the lines the script must print.
    /// </summary>
    public static TheoryData<string[], int, string, string[]> Rows => new()
    {
        { ["failure", "success", "success", "run", "[1,2]", "src/x changed", string.Empty], 1, string.Empty, [] },
        { ["skipped", "success", "skipped", string.Empty, string.Empty, string.Empty, string.Empty], 1, string.Empty, [] },
        {
            ["success", "failure", "skipped", "run", "[1,2]", "src/x changed", string.Empty], 1, string.Empty,
            ["::error title=fast::The fast stage did not pass (failure); see the fast job."]
        },
        {
            ["success", "cancelled", "skipped", "draft", "[1,2]", "src/x changed", string.Empty], 1, string.Empty,
            ["::error title=fast::The fast stage did not pass (cancelled); see the fast job."]
        },
        {
            ["success", "success", "skipped", "draft", "[1,2]", "src/x changed", string.Empty], 1, string.Empty,
            ["::error title=build::This pull request is a draft: mark it ready for review to run the test shards and the profile jobs."]
        },
        {
            ["success", "success", "skipped", "kept", "[1,2]", "src/x changed", Run], 0, "false",
            [$"::notice title=unchanged diff::The pull request's diff is as it was when {Run} passed; the test shards and profile jobs are not run again."]
        },
        {
            ["success", "success", "skipped", "run", "[]", "only docs/a.md changed", string.Empty], 0, "true",
            ["::notice title=tests::No test shard is owed: only docs/a.md changed"]
        },
        { ["success", "success", "success", "run", "[]", "only docs/a.md changed", string.Empty], 1, string.Empty, [] },
        { ["success", "success", "failure", "run", "[]", "only docs/a.md changed", string.Empty], 1, string.Empty, [] },
        { ["success", "success", "success", "run", "[1,2]", "src/x changed", string.Empty], 0, "true", [] },
        {
            ["success", "success", "failure", "run", "[1,2]", "src/x changed", string.Empty], 1, string.Empty,
            ["::error title=tests::A test shard did not pass (failure); see the test-* jobs."]
        },
        {
            ["success", "success", "skipped", "run", "[1,2]", "src/x changed", string.Empty], 1, string.Empty,
            ["::error title=tests::A test shard did not pass (skipped); see the test-* jobs."]
        },
        {
            ["success", "success", "cancelled", "run", "[1]", "backend.x changed", string.Empty], 1, string.Empty,
            ["::error title=tests::A test shard did not pass (cancelled); see the test-* jobs."]
        },
        { ["success", "success", "success", "later", "[1,2]", "src/x changed", string.Empty], 1, string.Empty, [] },
        { ["success", "success", "success", string.Empty, "[1,2]", "src/x changed", string.Empty], 1, string.Empty, [] },
    };

    [Theory]
    [MemberData(nameof(Rows))]
    public void The_first_row_that_fits_decides(string[] arguments, int expectedExitCode, string check, string[] messages)
    {
        var (exitCode, output) = Shell.Run(Repository.Root, "bash", ["build/ci-verdict.sh", .. arguments, .. NoProfile]);

        exitCode.ShouldBe(expectedExitCode, output);
        var lines = output.Split('\n');
        foreach (var message in messages)
        {
            lines.ShouldContain(message, output);
        }

        if (check.Length > 0)
        {
            lines.ShouldContain($"check={check}", output);
            lines.ShouldNotContain(line => line.StartsWith("::error", StringComparison.Ordinal), output);
        }
        else
        {
            lines.ShouldNotContain(line => line.StartsWith("check=true", StringComparison.Ordinal), "the reports are not checked for a run that failed.");
            lines.ShouldContain(line => line.StartsWith("::error", StringComparison.Ordinal), output);
        }
    }

    /// <summary>
    /// What the profiles job's result, its list of affected profiles and the profile jobs' result make of a run whose
    /// tests passed: the exit code and the line the script must print.
    /// </summary>
    [Theory]
    [InlineData("success", """["a","b-c.d"]""", "success", 0, "check=true")]
    [InlineData("success", "[]", "skipped", 0, "::notice title=profile CI::No profile job is owed: the change affects no profile.")]
    [InlineData("success", """["a"]""", "skipped", 1, "::error title=profile CI::An affected profile did not pass (skipped); see the profile-* jobs.")]
    [InlineData("success", """["a"]""", "failure", 1, "::error title=profile CI::An affected profile did not pass (failure); see the profile-* jobs.")]
    [InlineData("success", """["a"]""", "cancelled", 1, "::error title=profile CI::An affected profile did not pass (cancelled); see the profile-* jobs.")]
    [InlineData("success", """["a"]""", "", 1, "::error title=profile CI::An affected profile did not pass (no result); see the profile-* jobs.")]
    [InlineData("success", "[]", "success", 1, "::error title=profile CI::No profile was owed, yet the profile job did not stay skipped (success).")]
    [InlineData("failure", "", "skipped", 1, "::error title=profile CI::The profiles job did not pass (failure), so nothing says which profiles this change affects; see the profiles job.")]
    [InlineData("cancelled", """["a"]""", "success", 1, "::error title=profile CI::The profiles job did not pass (cancelled), so nothing says which profiles this change affects; see the profiles job.")]
    [InlineData("skipped", "[]", "skipped", 1, "::error title=profile CI::The profiles job did not pass (skipped), so nothing says which profiles this change affects; see the profiles job.")]
    [InlineData("success", "", "skipped", 1, "::error title=profile CI::The profiles job did not say which profiles this change affects ('').")]
    [InlineData("success", "unknown", "success", 1, "::error title=profile CI::The profiles job did not say which profiles this change affects ('unknown').")]
    [InlineData("success", """["a",]""", "success", 1, "::error title=profile CI::The profiles job did not say which profiles this change affects ('[\"a\",]').")]
    public void Every_affected_profile_must_have_passed(string profiles, string affected, string profile, int expectedExitCode, string message)
    {
        var (exitCode, output) = Shell.Run(Repository.Root, "bash", "build/ci-verdict.sh", "success", "success", "success", "run", "[1,2]", string.Empty, string.Empty, profiles, affected, profile);

        exitCode.ShouldBe(expectedExitCode, output);
        output.Split('\n').ShouldContain(message, output);
        output.Split('\n').Contains("check=true").ShouldBe(expectedExitCode == 0, output);
    }

    /// <summary>A kept result, and a run without a shard, is no way past a list of profiles that was never made.</summary>
    [Theory]
    [InlineData("kept", "[1,2]")]
    [InlineData("run", "[]")]
    public void Without_a_list_of_affected_profiles_nothing_passes(string heavy, string matrix)
    {
        var (exitCode, output) = Shell.Run(Repository.Root, "bash", "build/ci-verdict.sh", "success", "success", "skipped", heavy, matrix, string.Empty, Run, "failure", string.Empty, "skipped");

        exitCode.ShouldBe(1, output);
        output.ShouldContain("::error title=profile CI::The profiles job did not pass (failure)", Case.Sensitive, output);
    }

    /// <summary>A workflow that leaves the profiles out of the call is refused, not passed.</summary>
    [Fact]
    public void The_verdict_is_not_given_without_the_profiles_results()
    {
        var (exitCode, output) = Shell.Run(Repository.Root, "bash", "build/ci-verdict.sh", "success", "success", "success", "run", "[1,2]", string.Empty, string.Empty);

        exitCode.ShouldBe(2, output);
        output.ShouldNotContain("check=true", Case.Sensitive, output);
    }

    [Fact]
    public void A_plan_that_did_not_succeed_is_named_before_anything_else()
    {
        var (exitCode, output) = Shell.Run(Repository.Root, "bash", ["build/ci-verdict.sh", "failure", "failure", "skipped", "draft", "[]", string.Empty, string.Empty, .. NoProfile]);

        exitCode.ShouldBe(1, output);
        output.ShouldContain("::error title=plan::", Case.Sensitive, output);
        output.ShouldNotContain("::error title=fast::", Case.Sensitive, output);
        output.ShouldNotContain("title=draft", Case.Sensitive, output);
    }

    [Fact]
    public void A_failed_fast_stage_is_named_on_a_draft_too()
    {
        var (exitCode, output) = Shell.Run(Repository.Root, "bash", ["build/ci-verdict.sh", "success", "failure", "skipped", "draft", "[1,2]", "src/x changed", string.Empty, .. NoProfile]);

        exitCode.ShouldBe(1, output);
        output.ShouldContain("::error title=fast::The fast stage did not pass (failure); see the fast job.", Case.Sensitive, output);
        output.ShouldNotContain("title=draft", Case.Sensitive, output);
    }

    [Fact]
    public void A_draft_fails_with_a_notice_naming_the_stages_that_did_not_run()
    {
        var (exitCode, output) = Shell.Run(Repository.Root, "bash", ["build/ci-verdict.sh", "success", "success", "skipped", "draft", "[1,2]", "src/x changed", string.Empty, .. NoProfile]);

        exitCode.ShouldBe(1, output);
        var notice = output.Split('\n').SingleOrDefault(line => line.StartsWith("::notice title=draft::", StringComparison.Ordinal));
        notice.ShouldNotBeNull(output);
        notice.ShouldContain("test shards", Case.Sensitive, output);
        notice.ShouldContain("profile jobs", Case.Sensitive, output);
        output.IndexOf("::notice title=draft::", StringComparison.Ordinal).ShouldBeLessThan(output.IndexOf("::error title=build::", StringComparison.Ordinal), output);
    }

    [Fact]
    public void A_kept_result_passes_without_an_error_and_without_checking_reports()
    {
        var (exitCode, output) = Shell.Run(Repository.Root, "bash", ["build/ci-verdict.sh", "success", "success", "skipped", "kept", "[1,2]", "src/x changed", Run, .. NoProfile]);

        exitCode.ShouldBe(0, output);
        output.ShouldNotContain("::error", Case.Sensitive, output);
        output.ShouldNotContain("check=true", Case.Sensitive, output);
    }
}
