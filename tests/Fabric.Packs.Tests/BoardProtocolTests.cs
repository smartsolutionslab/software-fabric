using System.Globalization;
using System.Text.Json.Nodes;

namespace Fabric.Packs.Tests;

/// <summary>The board protocol's scripts, run against a stand-in for gh that holds a repository's state (ADR-0004).</summary>
public sealed class BoardProtocolTests(BoardProject board) : IClassFixture<BoardProject>, IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 10, 31, 12, 0, 0, TimeSpan.Zero);

    private readonly string state = Directory.CreateTempSubdirectory("fabric-board-").FullName;

    private readonly string origin = CreateOrigin(board.Project.ProjectDirectory);

    private string ProjectDirectory => board.Project.ProjectDirectory;

    /// <summary>A bare repository holding the project's main branch, as the project's origin.</summary>
    private static string CreateOrigin(string project)
    {
        var origin = Path.Combine(Directory.CreateTempSubdirectory("fabric-origin-").FullName, "origin.git");
        BoardProject.Git(project, "init", "--quiet", "--bare", "--initial-branch=main", origin);
        Shell.Run(project, "git", "remote", "remove", "origin");
        BoardProject.Git(project, "remote", "add", "origin", origin);
        BoardProject.Git(project, "push", "--quiet", "origin", "main");
        return origin;
    }

    public void Dispose()
    {
        Directory.Delete(state, recursive: true);
        Directory.Delete(Path.GetDirectoryName(origin)!, recursive: true);
    }

    private static JsonObject Issue(int number, string title, string[] labels, string[]? assignees = null, string state = "open", string? body = null) => new()
    {
        ["number"] = number,
        ["title"] = title,
        ["state"] = state,
        ["body"] = body,
        ["labels"] = new JsonArray([.. labels.Select(label => (JsonNode)new JsonObject { ["name"] = label })]),
        ["assignees"] = new JsonArray([.. (assignees ?? []).Select(login => (JsonNode)new JsonObject { ["login"] = login })]),
    };

    private static readonly string[] ReadyBackend = ["agent:ready", "lane:backend"];

    private void Issues(params JsonObject[] issues) =>
        File.WriteAllText(Path.Combine(state, "issues.json"), new JsonArray([.. issues]).ToJsonString());

    /// <summary>The issues of another repository, which the stand-in answers for that repository only.</summary>
    private void IssuesOf(string repository, params JsonObject[] issues)
    {
        var directory = Path.Combine(state, "repos", repository);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "issues.json"), new JsonArray([.. issues]).ToJsonString());
    }

    private string Origin(params string[] arguments) => BoardProject.Git(state, ["--git-dir", origin, .. arguments]);

    /// <summary>A commit by another agent on top of the branch (or of main, for a new branch), as of a given time.</summary>
    private void Branch(string name, string subject, DateTimeOffset at, string executor = "codex-cloud/other")
    {
        var parent = HasBranch(name) ? $"refs/heads/{name}" : "refs/heads/main";
        var date = at.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
        var environment = new Dictionary<string, string>(BoardProject.GitIdentity) { ["GIT_AUTHOR_DATE"] = date, ["GIT_COMMITTER_DATE"] = date };
        var commit = BoardProject.Git(state, environment, "--git-dir", origin, "commit-tree", $"{parent}^{{tree}}", "-p", parent, "-m", $"{subject}\n\nAgent-Executor: {executor}");
        Origin("update-ref", $"refs/heads/{name}", commit);
    }

    private string Head(string branch, string format = "%s") => Origin("log", "-1", $"--format={format}", $"refs/heads/{branch}");

    private string Executor(string branch) => Head(branch, "%(trailers:key=Agent-Executor,valueonly)");

    private void OpenPullRequest(string head) =>
        File.WriteAllText(Path.Combine(state, "prs.json"), new JsonArray(new JsonObject { ["number"] = 1, ["head"] = new JsonObject { ["ref"] = head } }).ToJsonString());

    private void Owners(string yaml) => board.Project.Write("docs/owners.yml", yaml);

    private bool HasBranch(string name) =>
        Shell.Run(state, "git", "--git-dir", origin, "rev-parse", "--verify", "--quiet", $"refs/heads/{name}").ExitCode == 0;

    private string? Field(int issue, string field)
    {
        var path = Path.Combine(state, "board", $"{issue}.{field}");
        return File.Exists(path) ? File.ReadAllText(path) : null;
    }

    private string Comments(int issue)
    {
        var path = Path.Combine(state, "comments", $"{issue}.json");
        return File.Exists(path) ? File.ReadAllText(path) : "";
    }

    private JsonObject IssueState(int number) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(state, "issues.json")))!.AsArray().Single(issue => (int)issue!["number"]! == number)!.AsObject();

    private static string[] Labels(JsonObject issue) => [.. issue["labels"]!.AsArray().Select(label => (string)label!["name"]!)];

    private static string[] Assignees(JsonObject issue) => [.. issue["assignees"]!.AsArray().Select(login => (string)login!["login"]!)];

    private (int ExitCode, string Output) Run(string script, params string[] arguments) =>
        RunIn(ProjectDirectory, script, arguments);

    private (int ExitCode, string Output) RunIn(string directory, string script, params string[] arguments) =>
        Bash(directory, [Path.Combine(ProjectDirectory, ".github/scripts/board", script), .. arguments]);

    /// <summary>Runs bash with lib.sh sourced, as the scripts do, in the project's checkout.</summary>
    private (int ExitCode, string Output) RunLib(string commands) =>
        Bash(ProjectDirectory, ["-c", $"source {Path.Combine(ProjectDirectory, ".github/scripts/board/lib.sh")}; set +e; {commands}"]);

    /// <summary>Environment a test adds to every script it runs, such as a setting board.env would hold.</summary>
    private readonly Dictionary<string, string> extraEnvironment = [];

    private (int ExitCode, string Output) Bash(string directory, string[] arguments)
    {
        var fake = Path.Combine(AppContext.BaseDirectory, "Board");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(Path.Combine(fake, "gh"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        if (!File.Exists(Path.Combine(state, "issues.json")))
        {
            Issues();
        }

        var environment = new Dictionary<string, string>(BoardProject.GitIdentity)
        {
            ["PATH"] = fake + ":" + Environment.GetEnvironmentVariable("PATH"),
            ["GH_FAKE_STATE"] = state,
            ["GITHUB_REPOSITORY"] = "acme/shop",
            ["BOARD_PROJECT_OWNER"] = "acme",
            ["BOARD_PROJECT_NUMBER"] = "1",
            ["BOARD_NOW"] = Now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
        };
        foreach (var (name, value) in extraEnvironment)
        {
            environment[name] = value;
        }

        return Shell.Run(directory, environment, "bash", arguments);
    }

    [Fact]
    public void The_next_issue_skill_covers_a_run_without_subagents_and_a_failed_claim()
    {
        var skill = File.ReadAllText(Path.Combine(ProjectDirectory, ".claude", "skills", "next-issue", "SKILL.md"));
        var template = File.ReadAllText(Path.Combine(ProjectDirectory, ".github", "pull_request_template.md"));

        skill.ShouldContain("Exit 1");
        skill.ShouldContain("Without subagents");
        skill.ShouldContain("## Spec and plan");
        template.ShouldContain("## Spec and plan");
    }

    [Fact]
    public void An_agent_claims_the_lowest_numbered_eligible_issue_of_its_lane()
    {
        Issues(
            Issue(1, "Closed", ReadyBackend, state: "closed"),
            Issue(2, "Not ready", ["lane:backend"]),
            Issue(3, "Blocked", [.. ReadyBackend, "agent:blocked"]),
            Issue(4, "Frontend", ["agent:ready", "lane:frontend"]),
            Issue(5, "A developer's", ReadyBackend, ["alice"]),
            Issue(7, "Pay an invoice!", ReadyBackend),
            Issue(9, "Refund an invoice", ReadyBackend));

        var (exitCode, output) = Run("next.sh", "backend", "claude-cloud/lane-backend");

        exitCode.ShouldBe(0, output);
        output.Trim().ShouldBe("7 agent/7");
        Head("agent/7").ShouldBe("chore(board): claim #7");
        Executor("agent/7").ShouldBe("claude-cloud/lane-backend");
        Origin("rev-parse", "refs/heads/agent/7~1").ShouldBe(Origin("rev-parse", "refs/heads/main"));
        Field(7, "STATUS").ShouldBe("Claimed");
        Field(7, "EXECUTOR").ShouldBe("claude-cloud/lane-backend");
        Comments(7).ShouldContain("Claimed by `claude-cloud/lane-backend` on branch `agent/7`");
        Labels(IssueState(7)).ShouldContain("agent:claimed");
    }

    [Fact]
    public void An_issue_whose_branch_another_agent_created_is_skipped()
    {
        Issues(Issue(7, "Pay an invoice", ReadyBackend), Issue(9, "Refund an invoice", ReadyBackend));
        Branch("agent/7", "chore(board): claim #7", Now.AddMinutes(-10));

        var (exitCode, output) = Run("next.sh", "backend", "codex-cloud/lane-backend");

        exitCode.ShouldBe(0, output);
        output.Trim().ShouldBe("9 agent/9");
        Field(7, "STATUS").ShouldBeNull();
    }

    [Fact]
    public void An_issue_labelled_claimed_is_skipped_without_touching_its_branch()
    {
        Issues(Issue(7, "Pay an invoice", [.. ReadyBackend, "agent:claimed"]), Issue(9, "Refund an invoice", ReadyBackend));

        var (exitCode, output) = Run("next.sh", "backend", "claude-cloud/lane-backend");

        exitCode.ShouldBe(0, output);
        output.Trim().ShouldBe("9 agent/9");
        HasBranch("agent/7").ShouldBeFalse();
    }

    [Fact]
    public void A_claim_whose_bookkeeping_fails_is_an_error_that_names_the_held_branch()
    {
        Issues(Issue(7, "Pay an invoice", ReadyBackend));
        File.WriteAllText(Path.Combine(state, "reject-labels"), "");

        var (exitCode, output) = Run("next.sh", "backend", "claude-cloud/lane-backend");

        exitCode.ShouldBe(1, output);
        output.ShouldContain("agent/7");
        output.ShouldNotStartWith("7 agent/");
        HasBranch("agent/7").ShouldBeTrue();
    }

    [Theory]
    [InlineData("board_branch_for() { return 1; }", "board_park 7 Released")]
    [InlineData("board_executor_of() { return 1; }", "board_park 7 Released")]
    [InlineData("board_item() { return 1; }", "board_field 7 Status Todo")]
    [InlineData("board_issue() { return 1; }", "board_unclaim 7")]
    public void A_board_step_tested_in_a_condition_still_fails_when_a_lookup_inside_it_fails(string failingLookup, string step)
    {
        Issues(Issue(7, "Pay an invoice", [.. ReadyBackend, "agent:claimed"]));
        Branch("agent/7", "chore(board): claim #7", Now.AddMinutes(-10));

        var (_, output) = RunLib($"""
            {failingLookup}
            if {step}; then echo outcome=success; else echo outcome=failure; fi
            """);

        output.ShouldContain("outcome=failure", Case.Sensitive, output);
        Head("agent/7").ShouldBe("chore(board): claim #7");
    }

    [Fact]
    public void Of_two_identical_claims_at_once_only_one_holds_the_branch()
    {
        var (_, output) = RunLib("""
            base="$(board_fetch main)"
            board_mark agent/7 "$base" "chore(board): claim #7"; echo "first=$?"
            board_mark agent/7 "$base" "chore(board): claim #7"; echo "second=$?"
            """);

        output.ShouldContain("first=0", Case.Sensitive, output);
        output.ShouldContain("second=2", Case.Sensitive, output);
    }

    [Fact]
    public void Parking_against_a_head_that_has_moved_on_leaves_the_branch_alone()
    {
        Branch("agent/7", "chore(board): claim #7", Now.AddHours(-6));
        var stale = Origin("rev-parse", "refs/heads/agent/7");
        Branch("agent/7", "Renewed just now", Now);

        var (_, output) = RunLib($"""
            board_git fetch --quiet origin refs/heads/agent/7
            board_park 7 "lapsed" {stale}; echo "park=$?"
            """);

        output.ShouldContain("park=2", Case.Sensitive, output);
        Head("agent/7").ShouldBe("Renewed just now");
    }

    [Fact]
    public void The_return_workflow_may_check_out_a_private_repository()
    {
        var workflow = File.ReadAllText(Path.Combine(ProjectDirectory, ".github", "workflows", "board-return.yml"));

        workflow.ShouldContain("contents: read");
    }

    [Theory]
    [InlineData("Pay an invoice")]
    [InlineData("Pay an invoice (renamed while it was being claimed)")]
    public void The_lock_is_named_by_the_issue_alone_so_a_title_edit_cannot_make_a_second_one(string title)
    {
        Issues(Issue(7, title, ReadyBackend));

        var (exitCode, output) = Run("next.sh", "backend", "claude-cloud/lane-backend");

        exitCode.ShouldBe(0, output);
        output.Trim().ShouldBe("7 agent/7");
        Origin("for-each-ref", "--format=%(refname)", "refs/heads/agent/").Trim().ShouldBe("refs/heads/agent/7");
    }

    [Fact]
    public void A_lane_with_nothing_eligible_exits_3()
    {
        Issues(Issue(4, "Frontend", ["agent:ready", "lane:frontend"]));

        var (exitCode, output) = Run("next.sh", "backend", "claude-cloud/lane-backend");

        exitCode.ShouldBe(3, output);
        output.ShouldContain("No eligible issue in lane backend.");
    }

    [Fact]
    public void A_named_eligible_issue_is_claimed_even_with_a_lower_numbered_one_eligible()
    {
        Issues(Issue(7, "Pay an invoice", ReadyBackend), Issue(9, "Refund an invoice", ReadyBackend));

        var (exitCode, output) = Run("next.sh", "backend", "claude-cloud/lane-backend", "9");

        exitCode.ShouldBe(0, output);
        output.Trim().ShouldBe("9 agent/9");
        Head("agent/9").ShouldBe("chore(board): claim #9");
        Executor("agent/9").ShouldBe("claude-cloud/lane-backend");
        Field(9, "STATUS").ShouldBe("Claimed");
        Labels(IssueState(9)).ShouldContain("agent:claimed");
        HasBranch("agent/7").ShouldBeFalse();
        Labels(IssueState(7)).ShouldNotContain("agent:claimed");
    }

    [Theory]
    [InlineData("agent:ready,lane:backend", "", "closed", "Not claiming #9: it is closed.")]
    [InlineData("lane:backend", "", "open", "Not claiming #9: it is not labelled agent:ready.")]
    [InlineData("agent:ready,lane:frontend", "", "open", "Not claiming #9: it is not in lane backend.")]
    [InlineData("agent:ready,lane:backend", "alice", "open", "Not claiming #9: it is assigned to alice.")]
    [InlineData("agent:ready,lane:backend,agent:blocked", "", "open", "Not claiming #9: it is labelled agent:blocked.")]
    [InlineData("agent:ready,lane:backend,needs:decision", "", "open", "Not claiming #9: it is escalated (needs:decision).")]
    [InlineData("agent:ready,lane:backend,agent:claimed", "", "open", "Not claiming #9: it is already claimed (agent:claimed).")]
    public void A_named_ineligible_issue_is_refused_with_its_reason_and_nothing_else_is_claimed(string labels, string assignee, string issueState, string reason)
    {
        Issues(Issue(7, "Pay an invoice", ReadyBackend), Issue(9, "Refund an invoice", labels.Split(','), assignee.Length == 0 ? null : [assignee], issueState));

        var (exitCode, output) = Run("next.sh", "backend", "claude-cloud/lane-backend", "9");

        exitCode.ShouldBe(1, output);
        output.Trim().ShouldBe(reason);
        Origin("for-each-ref", "refs/heads/agent/").ShouldBeEmpty();
        Labels(IssueState(7)).ShouldNotContain("agent:claimed");
    }

    [Fact]
    public void A_named_issue_whose_branch_another_agent_holds_is_refused()
    {
        Issues(Issue(7, "Pay an invoice", ReadyBackend), Issue(9, "Refund an invoice", ReadyBackend));
        Branch("agent/9", "chore(board): claim #9", Now.AddMinutes(-10));

        var (exitCode, output) = Run("next.sh", "backend", "claude-cloud/lane-backend", "9");

        exitCode.ShouldBe(1, output);
        output.Trim().ShouldBe("Not claiming #9: another agent holds agent/9, or it stopped being eligible meanwhile.");
        Executor("agent/9").ShouldBe("codex-cloud/other");
        HasBranch("agent/7").ShouldBeFalse();
    }

    [Theory]
    [InlineData("9x")]
    [InlineData("../pulls")]
    public void A_named_issue_that_is_not_a_number_is_refused(string named)
    {
        Issues(Issue(7, "Pay an invoice", ReadyBackend));

        var (exitCode, output) = Run("next.sh", "backend", "claude-cloud/lane-backend", named);

        exitCode.ShouldBe(1, output);
        output.Trim().ShouldBe($"Not claiming {named}: it is not an issue number.");
        Origin("for-each-ref", "refs/heads/agent/").ShouldBeEmpty();
    }

    [Fact]
    public void A_named_issue_that_cannot_be_read_is_refused_and_nothing_is_claimed()
    {
        Issues(Issue(9, "Refund an invoice", ReadyBackend));
        File.WriteAllText(Path.Combine(state, "fail-issue-read"), "1");

        var (exitCode, output) = Run("next.sh", "backend", "claude-cloud/lane-backend", "9");

        exitCode.ShouldBe(1, output);
        output.ShouldContain("Not claiming #9: it could not be read (above).");
        Origin("for-each-ref", "refs/heads/agent/").ShouldBeEmpty();
    }

    [Fact]
    public void An_issue_waits_while_an_issue_it_depends_on_is_open_and_is_claimed_once_they_are_closed()
    {
        Issues(
            Issue(3, "Model invoices", ["lane:backend"]),
            Issue(5, "Add customers", ReadyBackend, state: "closed"),
            Issue(7, "Pay an invoice", ReadyBackend, body: "Pays it.\n\n## Depends on\n\n- #3\n- #5\n\n## Done when\n\n- It is paid.\n"),
            Issue(9, "Refund an invoice", ReadyBackend));

        var (exitCode, output) = Run("next.sh", "backend", "claude-cloud/lane-backend");

        exitCode.ShouldBe(0, output);
        output.ShouldContain("9 agent/9");
        HasBranch("agent/7").ShouldBeFalse();
        Labels(IssueState(7)).ShouldNotContain("agent:claimed");

        Bash(state, ["-c", ChangeIssue(3, ".state = \"closed\"")]);
        var (secondExitCode, secondOutput) = Run("next.sh", "backend", "codex-cloud/lane-backend");

        secondExitCode.ShouldBe(0, secondOutput);
        secondOutput.Trim().ShouldBe("7 agent/7");
    }

    [Fact]
    public void An_issue_whose_dependency_in_another_repository_is_open_waits_for_it()
    {
        IssuesOf("acme/billing", Issue(4, "Charge a card", ["lane:backend"]));
        Issues(Issue(7, "Pay an invoice", ReadyBackend, body: "## Depends on\n\n- acme/billing#4\n"));

        var (exitCode, output) = Run("next.sh", "backend", "claude-cloud/lane-backend");

        exitCode.ShouldBe(3, output);
        HasBranch("agent/7").ShouldBeFalse();
    }

    [Fact]
    public void An_issue_whose_dependencies_are_all_closed_is_claimed_and_references_outside_the_section_do_not_count()
    {
        IssuesOf("acme/billing", Issue(4, "Charge a card", ["lane:backend"], state: "closed"));
        Issues(
            Issue(3, "Model invoices", ["lane:backend"]),
            Issue(5, "Add customers", ReadyBackend, state: "closed"),
            Issue(7, "Pay an invoice", ReadyBackend, body: "Follows #3.\n\n## Depends on\n\n- #5\n- acme/billing#4 (cards)\n\n## Done when\n\n- #3 still reads well.\n"));

        var (exitCode, output) = Run("next.sh", "backend", "claude-cloud/lane-backend");

        exitCode.ShouldBe(0, output);
        output.Trim().ShouldBe("7 agent/7");
    }

    [Fact]
    public void A_named_issue_with_open_dependencies_is_refused_naming_them()
    {
        IssuesOf("acme/billing", Issue(4, "Charge a card", ["lane:backend"]), Issue(5, "Store a card", ["lane:backend"], state: "closed"));
        Issues(
            Issue(3, "Model invoices", ["lane:backend"]),
            Issue(6, "Add customers", ReadyBackend, state: "closed"),
            Issue(9, "Refund an invoice", ReadyBackend, body: "## Depends on\n\n- #3\n- #6\n- acme/billing#4\n- acme/billing#5\n"));

        var (exitCode, output) = Run("next.sh", "backend", "claude-cloud/lane-backend", "9");

        exitCode.ShouldBe(1, output);
        output.Trim().ShouldBe("Not claiming #9: its dependencies are not closed: #3, acme/billing#4.");
        Origin("for-each-ref", "refs/heads/agent/").ShouldBeEmpty();
        Labels(IssueState(9)).ShouldNotContain("agent:claimed");
    }

    [Fact]
    public void A_dependency_that_cannot_be_read_holds_the_issue_and_is_named()
    {
        Issues(Issue(9, "Refund an invoice", ReadyBackend, body: "## Depends on\n\n- acme/gone#1\n"));

        var (listExitCode, listOutput) = Run("next.sh", "backend", "claude-cloud/lane-backend");
        var (exitCode, output) = Run("next.sh", "backend", "claude-cloud/lane-backend", "9");

        listExitCode.ShouldBe(3, listOutput);
        exitCode.ShouldBe(1, output);
        output.ShouldContain("Not claiming #9: its dependencies are not closed: acme/gone#1 (could not be read).");
        Origin("for-each-ref", "refs/heads/agent/").ShouldBeEmpty();
    }

    [Fact]
    public void An_issue_that_waits_on_something_outside_the_repository_is_skipped_naming_it_and_claimed_once_the_section_is_empty()
    {
        Issues(
            Issue(7, "Take Npgsql 11", ReadyBackend, body: "Moves off the release candidate.\n\n## Waits on\n\n- Npgsql.EntityFrameworkCore.PostgreSQL 11.0.0 on NuGet.\n- Profile CI green with it.\n\n## Done when\n\n- No prerelease package.\n"),
            Issue(9, "Refund an invoice", ReadyBackend));

        var (exitCode, output) = Run("next.sh", "backend", "claude-cloud/lane-backend");

        exitCode.ShouldBe(0, output);
        output.ShouldContain("Skipping #7: it waits on: Npgsql.EntityFrameworkCore.PostgreSQL 11.0.0 on NuGet.");
        output.ShouldContain("9 agent/9");
        HasBranch("agent/7").ShouldBeFalse();
        Labels(IssueState(7)).ShouldNotContain("agent:claimed");

        Bash(state, ["-c", ChangeIssue(7, ".body = \"Moves off the release candidate.\\n\\n## Waits on\\n\\n## Done when\\n\\n- No prerelease package.\\n\"")]);
        var (secondExitCode, secondOutput) = Run("next.sh", "backend", "codex-cloud/lane-backend");

        secondExitCode.ShouldBe(0, secondOutput);
        secondOutput.Trim().ShouldBe("7 agent/7");
    }

    [Fact]
    public void A_named_issue_that_waits_on_something_outside_the_repository_is_refused_naming_it()
    {
        Issues(Issue(7, "Take Npgsql 11", ReadyBackend, body: "## Waits on\n\nNpgsql.EntityFrameworkCore.PostgreSQL 11.0.0 on NuGet.\n"));

        var (exitCode, output) = Run("next.sh", "backend", "claude-cloud/lane-backend", "7");

        exitCode.ShouldBe(1, output);
        output.Trim().ShouldBe("Not claiming #7: it waits on: Npgsql.EntityFrameworkCore.PostgreSQL 11.0.0 on NuGet.");
        Origin("for-each-ref", "refs/heads/agent/").ShouldBeEmpty();
        Labels(IssueState(7)).ShouldNotContain("agent:claimed");
    }

    [Fact]
    public void Waits_on_in_prose_or_under_another_heading_does_not_hold_an_issue()
    {
        Issues(Issue(7, "Take Npgsql 11", ReadyBackend, body: "This no longer waits on Npgsql.\n\n## Done when\n\n- Waits on nothing.\n"));

        var (exitCode, output) = Run("next.sh", "backend", "claude-cloud/lane-backend");

        exitCode.ShouldBe(0, output);
        output.Trim().ShouldBe("7 agent/7");
    }

    [Theory]
    [InlineData("### Waits on")]
    [InlineData("## Waits on:")]
    [InlineData("  ## Waits on")]
    [InlineData("## Waits on ##")]
    [InlineData("##  Waits  on")]
    [InlineData("## waits on")]
    [InlineData("# Waits on")]
    public void A_waits_on_heading_written_another_way_still_holds_the_issue(string heading)
    {
        Issues(Issue(7, "Take Npgsql 11", ReadyBackend, body: $"{heading}\r\n\r\nNpgsql 11.0.0 on NuGet.\r\n"));

        var (exitCode, output) = Run("next.sh", "backend", "claude-cloud/lane-backend", "7");

        exitCode.ShouldBe(1, output);
        output.Trim().ShouldBe("Not claiming #7: it waits on: Npgsql 11.0.0 on NuGet.");
    }

    [Theory]
    [InlineData("Nothing.")]
    [InlineData("None")]
    [InlineData("<!-- what this issue waits on, if anything -->")]
    public void A_waits_on_section_that_says_nothing_does_not_hold_the_issue(string text)
    {
        Issues(Issue(7, "Take Npgsql 11", ReadyBackend, body: $"## Waits on\n\n{text}\n\n## Done when\n\n- Done.\n"));

        var (exitCode, output) = Run("next.sh", "backend", "claude-cloud/lane-backend");

        exitCode.ShouldBe(0, output);
        output.Trim().ShouldBe("7 agent/7");
    }

    [Fact]
    public void A_first_line_of_control_characters_alone_does_not_hide_the_reason_after_it()
    {
        Issues(Issue(7, "Take Npgsql 11", ReadyBackend, body: "## Waits on\n\n\u001b\u0007\nNpgsql 11.0.0 on NuGet.\n"));

        var (exitCode, output) = Run("next.sh", "backend", "claude-cloud/lane-backend", "7");

        exitCode.ShouldBe(1, output);
        output.Trim().ShouldBe("Not claiming #7: it waits on: Npgsql 11.0.0 on NuGet.");
    }

    [Theory]
    [InlineData("<!-- äääääääääääääääääääää -->\n## Waits on\n\nNpgsql 11.0.0 on NuGet.\n")]
    [InlineData("## Waits on\n\n<!-- ✓✓✓✓✓✓ -->Npgsql 11.0.0 on NuGet.\n")]
    public void A_comment_with_text_beyond_ascii_does_not_hide_what_follows_it(string body)
    {
        Issues(Issue(7, "Take Npgsql 11", ReadyBackend, body: body));

        var (exitCode, output) = Run("next.sh", "backend", "claude-cloud/lane-backend", "7");

        exitCode.ShouldBe(1, output);
        output.Trim().ShouldBe("Not claiming #7: it waits on: Npgsql 11.0.0 on NuGet.");
    }

    [Fact]
    public void A_body_full_of_unclosed_comments_is_read_in_a_few_seconds_and_still_holds_the_issue()
    {
        // Comments are stripped in linear time: a regex rescanning to the end of the body from every unclosed "<!--" took
        // about ten seconds per issue at GitHub's maximum body size.
        Issues(Issue(7, "Take Npgsql 11", ReadyBackend, body: "## Waits on\n\nNpgsql 11.0.0 on NuGet.\n" + string.Concat(Enumerable.Repeat("<!--", 16000))));
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        var (exitCode, output) = Run("next.sh", "backend", "claude-cloud/lane-backend", "7");

        stopwatch.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(5));
        exitCode.ShouldBe(1, output);
        output.Trim().ShouldBe("Not claiming #7: it waits on: Npgsql 11.0.0 on NuGet.");
    }

    [Fact]
    public void What_an_issue_waits_on_is_printed_without_control_characters_and_at_most_200_characters_long()
    {
        var text = "Npgsql\u001b[31m 11\u0007.0.0 " + new string('x', 300);
        Issues(Issue(7, "Take Npgsql 11", ReadyBackend, body: $"## Waits on\n\n{text}\n"));

        var (exitCode, output) = Run("next.sh", "backend", "claude-cloud/lane-backend", "7");

        exitCode.ShouldBe(1, output);
        var reason = output.Trim()["Not claiming #7: it waits on: ".Length..];
        reason.ShouldStartWith("Npgsql[31m 11.0.0 xxx");
        reason.Length.ShouldBe(200);
        reason.ShouldNotContain('\u001b');
        reason.ShouldNotContain('\u0007');
    }

    [Theory]
    [InlineData("needs:decision")]
    [InlineData("needs:human")]
    public void An_issue_escalated_to_nobody_is_not_claimed_again(string escalation)
    {
        Issues(Issue(7, "Pay an invoice", [.. ReadyBackend, escalation]));

        var (exitCode, output) = Run("next.sh", "backend", "claude-cloud/lane-backend");

        exitCode.ShouldBe(3, output);
    }

    [Fact]
    public void An_eligible_issue_behind_a_full_page_of_claimed_ones_is_still_found()
    {
        Issues([
            Issue(1, "Pay an invoice", ReadyBackend),
            .. Enumerable.Range(2, 100).Select(number => Issue(number, $"Taken {number}", [.. ReadyBackend, "agent:claimed"])),
        ]);

        var (exitCode, output) = Run("next.sh", "backend", "claude-cloud/lane-backend");

        exitCode.ShouldBe(0, output);
        output.ShouldStartWith("1 agent/1");
    }

    public static TheoryData<string> ChangesThatEndEligibility => new()
    {
        { ".assignees = [{login: \"alice\"}]" },
        { ".state = \"closed\"" },
        { ".labels += [{name: \"needs:decision\"}]" },
        { ".body = \"## Waits on\\n\\nNpgsql 11.0.0 on NuGet.\\n\"" },
        { ".body = \"## Depends on\\n\\n- #3\\n\"" },
    };

    /// <summary>A jq update applied to issue 7 in the fake GitHub, as a shell command.</summary>
    private string ChangeIssue7(string update) => ChangeIssue(7, update);

    /// <summary>A jq update applied to one issue in the fake GitHub, as a shell command.</summary>
    private string ChangeIssue(int number, string update) =>
        $"jq 'map(if .number == {number} then {update} else . end)' '{state}/issues.json' > '{state}/issues.tmp' && mv '{state}/issues.tmp' '{state}/issues.json'";

    /// <summary>Runs a command from the origin's pre-receive hook, once: while the next push takes its branch.</summary>
    private void WhileTheNextPushLands(string command)
    {
        var hook = Path.Combine(origin, "hooks", "pre-receive");
        File.WriteAllText(hook, $"#!/bin/sh\n{command}\nrm \"$0\"\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(hook, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Theory]
    [MemberData(nameof(ChangesThatEndEligibility))]
    public void An_issue_that_stops_being_eligible_after_the_list_is_not_claimed(string change)
    {
        Issues(Issue(3, "Model invoices", ["lane:backend"]), Issue(7, "Pay an invoice", ReadyBackend));
        File.WriteAllText(Path.Combine(state, "after-list"), ChangeIssue7(change));

        var (exitCode, output) = Run("next.sh", "backend", "claude-cloud/lane-backend");

        exitCode.ShouldBe(3, output);
        Origin("for-each-ref", "refs/heads/agent/").ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(ChangesThatEndEligibility))]
    public void An_issue_that_stops_being_eligible_during_the_claim_is_given_back(string change)
    {
        Issues(Issue(3, "Model invoices", ["lane:backend"]), Issue(7, "Pay an invoice", ReadyBackend));
        WhileTheNextPushLands(ChangeIssue7(change));

        var (exitCode, output) = Run("next.sh", "backend", "claude-cloud/lane-backend");

        exitCode.ShouldBe(3, output);
        Head("agent/7").ShouldBe("chore(board): release #7");
        Labels(IssueState(7)).ShouldNotContain("agent:claimed");
    }

    [Theory]
    [MemberData(nameof(ChangesThatEndEligibility))]
    public void A_named_issue_that_stops_being_eligible_after_its_first_read_is_not_claimed(string change)
    {
        Issues(Issue(3, "Model invoices", ["lane:backend"]), Issue(7, "Pay an invoice", ReadyBackend));
        RightAfterTheGhCallWhere($"[ -e '{state}/issue-reads' ]", ChangeIssue7(change));

        var (exitCode, output) = Run("next.sh", "backend", "claude-cloud/lane-backend", "7");

        exitCode.ShouldBe(1, output);
        output.ShouldContain("Not claiming #7: another agent holds agent/7, or it stopped being eligible meanwhile.");
        Origin("for-each-ref", "refs/heads/agent/").ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(ChangesThatEndEligibility))]
    public void A_named_issue_that_stops_being_eligible_during_the_claim_is_given_back(string change)
    {
        Issues(Issue(3, "Model invoices", ["lane:backend"]), Issue(7, "Pay an invoice", ReadyBackend));
        WhileTheNextPushLands(ChangeIssue7(change));

        var (exitCode, output) = Run("next.sh", "backend", "claude-cloud/lane-backend", "7");

        exitCode.ShouldBe(1, output);
        Head("agent/7").ShouldBe("chore(board): release #7");
        Labels(IssueState(7)).ShouldNotContain("agent:claimed");
    }

    [Fact]
    public void An_issue_whose_dependency_is_reopened_during_the_claim_is_given_back()
    {
        Issues(
            Issue(3, "Model invoices", ["lane:backend"], state: "closed"),
            Issue(7, "Pay an invoice", ReadyBackend, body: "## Depends on\n\n- #3\n"));
        WhileTheNextPushLands(ChangeIssue(3, ".state = \"open\""));

        var (exitCode, output) = Run("next.sh", "backend", "claude-cloud/lane-backend");

        exitCode.ShouldBe(3, output);
        Head("agent/7").ShouldBe("chore(board): release #7");
        Labels(IssueState(7)).ShouldNotContain("agent:claimed");
    }

    /// <summary>The reads of single issues: #3 for the listing, then #7 and #3 before the claim, then both again after it.</summary>
    [Theory]
    [InlineData(3, null)]
    [InlineData(5, "chore(board): release #7")]
    public void A_dependency_that_cannot_be_read_again_around_the_claim_holds_the_issue_and_is_named(
        int failingRead,
        string? head)
    {
        Issues(
            Issue(3, "Model invoices", ["lane:backend"], state: "closed"),
            Issue(7, "Pay an invoice", ReadyBackend, body: "## Depends on\n\n- #3\n"));
        File.WriteAllText(Path.Combine(state, "fail-issue-read"), failingRead.ToString(CultureInfo.InvariantCulture));

        var (exitCode, output) = Run("next.sh", "backend", "claude-cloud/lane-backend");

        exitCode.ShouldBe(3, output);
        output.ShouldContain("Not claiming #7: its dependencies are not closed: #3 (could not be read).");
        (HasBranch("agent/7") ? Head("agent/7") : null).ShouldBe(head);
        Labels(IssueState(7)).ShouldNotContain("agent:claimed");
    }

    [Fact]
    public void An_issue_that_cannot_be_read_again_after_the_claim_is_an_error_not_an_empty_lane()
    {
        Issues(Issue(7, "Pay an invoice", ReadyBackend));
        File.WriteAllText(Path.Combine(state, "fail-issue-read"), "2");

        var (exitCode, output) = Run("next.sh", "backend", "claude-cloud/lane-backend");

        exitCode.ShouldBe(1, output);
        output.ShouldContain("Service Unavailable");
        output.ShouldNotContain("No eligible issue");
        Head("agent/7").ShouldBe("chore(board): claim #7");
    }

    [Fact]
    public void A_claim_the_remote_refuses_is_an_error_not_an_empty_lane()
    {
        Issues(Issue(7, "Pay an invoice", ReadyBackend));
        var hook = Path.Combine(origin, "hooks", "pre-receive");
        File.WriteAllText(hook, "#!/bin/sh\necho 'Write access is not permitted through this proxy.' >&2\nexit 1\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(hook, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var (exitCode, output) = Run("next.sh", "backend", "claude-cloud/lane-backend");

        exitCode.ShouldBe(1, output);
        output.ShouldContain("Write access is not permitted through this proxy.");
        output.ShouldContain("Claiming #7 failed");
        output.ShouldNotContain("No eligible issue");
        Field(7, "STATUS").ShouldBeNull();
    }

    [Fact]
    public void A_claim_that_loses_the_race_to_create_the_branch_moves_on_to_the_next_issue()
    {
        Issues(Issue(7, "Pay an invoice", ReadyBackend), Issue(9, "Refund an invoice", ReadyBackend));
        var hook = Path.Combine(origin, "hooks", "pre-receive");
        File.WriteAllText(hook, "#!/bin/sh\nunset GIT_QUARANTINE_PATH\ngit update-ref refs/heads/agent/7 refs/heads/main\nrm \"$0\"\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(hook, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var (exitCode, output) = Run("next.sh", "backend", "claude-cloud/lane-backend");

        exitCode.ShouldBe(0, output);
        output.Trim().ShouldBe("9 agent/9");
        Head("agent/7").ShouldNotBe("chore(board): claim #7");
        Field(7, "STATUS").ShouldBeNull();
    }

    [Fact]
    public void A_branch_github_reports_as_created_meanwhile_is_a_lost_race()
    {
        var (_, output) = RunLib("""
            board_git() {
              if [ "$1" = push ]; then
                printf 'To github.com:acme/shop.git\n!\tb77fe8c6:refs/heads/agent/7\t[remote rejected] (cannot lock ref %s: reference already exists)\nDone\n' "'refs/heads/agent/7'"
                return 1
              fi
              git -C "$board_root" "$@"
            }
            base="$(board_fetch main)"
            board_mark agent/7 "$base" "chore(board): claim #7"; echo "outcome=$?"
            """);

        output.ShouldContain("outcome=2", Case.Sensitive, output);
    }

    [Fact]
    public void Dry_run_an_agent_claims_an_issue_releases_it_and_the_next_agent_resumes_its_branch()
    {
        Issues(Issue(7, "Pay an invoice", ReadyBackend));

        Run("next.sh", "backend", "claude-cloud/one").Output.Trim().ShouldBe("7 agent/7");
        Field(7, "STATUS").ShouldBe("Claimed");

        var (releaseExitCode, releaseOutput) = Run("release.sh", "7", "It belongs to the frontend lane.");
        releaseExitCode.ShouldBe(0, releaseOutput);
        Head("agent/7").ShouldBe("chore(board): release #7");
        Executor("agent/7").ShouldBe("claude-cloud/one");
        Field(7, "STATUS").ShouldBe("Todo");
        Field(7, "EXECUTOR").ShouldBe("");
        Comments(7).ShouldContain("Released: It belongs to the frontend lane.");
        Labels(IssueState(7)).ShouldNotContain("agent:claimed");

        Run("next.sh", "backend", "claude-cloud/two").Output.Trim().ShouldBe("7 agent/7");
        Head("agent/7").ShouldBe("chore(board): claim #7");
        Executor("agent/7").ShouldBe("claude-cloud/two");
        Origin("rev-list", "--count", "main..refs/heads/agent/7").ShouldBe("3");
        Field(7, "EXECUTOR").ShouldBe("claude-cloud/two");
        Labels(IssueState(7)).ShouldContain("agent:claimed");
    }

    /// <summary>Runs next.sh for another agent from the origin's post-receive hook, once: right after a push lands.</summary>
    private string ClaimRightAfterTheNextPush(string executor) =>
        RightAfterTheNextPush($"bash '{Path.Combine(ProjectDirectory, ".github/scripts/board/next.sh")}' backend {executor}");

    /// <summary>Runs a command from the origin's post-receive hook, once, and returns the file that receives its output.</summary>
    private string RightAfterTheNextPush(string command)
    {
        var output = Path.Combine(state, "concurrent-claim");
        var hook = Path.Combine(origin, "hooks", "post-receive");
        File.WriteAllText(hook, $"""
            #!/bin/sh
            rm "$0"
            unset GIT_DIR GIT_QUARANTINE_PATH
            {command} > '{output}' 2>&1
            echo "exit=$?" >> '{output}'

            """);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(hook, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        return output;
    }

    [Fact]
    public void A_claim_right_after_a_release_lands_takes_the_released_issue_and_keeps_its_label_and_fields()
    {
        Issues(Issue(7, "Pay an invoice", [.. ReadyBackend, "agent:claimed"]), Issue(9, "Refund an invoice", ReadyBackend));
        Branch("agent/7", "chore(board): claim #7", Now.AddMinutes(-10), "claude-cloud/one");
        var concurrent = ClaimRightAfterTheNextPush("claude-cloud/two");

        var (exitCode, output) = Run("release.sh", "7", "Claimed by mistake.");

        exitCode.ShouldBe(0, output);
        var claim = File.ReadAllText(concurrent);
        claim.ShouldStartWith("7 agent/7", Case.Sensitive, claim);
        Executor("agent/7").ShouldBe("claude-cloud/two");
        Labels(IssueState(7)).ShouldContain("agent:claimed");
        Field(7, "STATUS").ShouldBe("Claimed");
        Field(7, "EXECUTOR").ShouldBe("claude-cloud/two");
        HasBranch("agent/9").ShouldBeFalse();
    }

    [Fact]
    public void A_claim_that_listed_before_the_release_and_lands_right_after_it_keeps_its_label_and_fields()
    {
        Issues(Issue(7, "Pay an invoice", [.. ReadyBackend, "agent:claimed"]));
        Branch("agent/7", "chore(board): claim #7", Now.AddMinutes(-10), "claude-cloud/one");
        // next.sh's claim of #7 past its list, which it read before #7 was first claimed.
        var lib = Path.Combine(ProjectDirectory, ".github/scripts/board/lib.sh");
        var concurrent = RightAfterTheNextPush($"""
            bash -c 'source {lib}
              base="$(board_fetch agent/7)" && board_mark agent/7 "$base" "chore(board): claim #7

            Agent-Executor: claude-cloud/two" && board_add_label 7 agent:claimed && board_status 7 Claimed && board_executor 7 claude-cloud/two'
            """);

        var (exitCode, output) = Run("release.sh", "7", "Claimed by mistake.");

        exitCode.ShouldBe(0, output);
        File.ReadAllText(concurrent).ShouldBe("exit=0\n", File.ReadAllText(concurrent));
        Executor("agent/7").ShouldBe("claude-cloud/two");
        Labels(IssueState(7)).ShouldContain("agent:claimed");
        Field(7, "STATUS").ShouldBe("Claimed");
        Field(7, "EXECUTOR").ShouldBe("claude-cloud/two");
    }

    /// <summary>Runs a command once, right after the first gh call that returns while a condition holds.</summary>
    private string RightAfterTheGhCallWhere(string condition, string command)
    {
        var output = Path.Combine(state, "concurrent-claim");
        File.WriteAllText(Path.Combine(state, "after-call"), $"""
            {condition} || exit 0
            rm "$0"
            {command} > '{output}' 2>&1
            echo "exit=$?" >> '{output}'

            """);
        return output;
    }

    private string Claim7(string executor) =>
        $"bash '{Path.Combine(ProjectDirectory, ".github/scripts/board/next.sh")}' backend {executor}";

    [Fact]
    public void A_release_retried_on_a_parked_branch_leaves_a_claim_landing_once_its_label_is_off_alone()
    {
        // A janitor run or an earlier release parked the branch and stopped before agent:claimed came off.
        Issues(Issue(7, "Pay an invoice", [.. ReadyBackend, "agent:claimed"]));
        Branch("agent/7", "chore(board): claim #7", Now.AddMinutes(-20), "claude-cloud/one");
        Branch("agent/7", "chore(board): release #7", Now.AddMinutes(-10), "claude-cloud/one");
        var concurrent = RightAfterTheGhCallWhere(
            $"! jq -e '.[] | select(.number == 7) | any(.labels[]; .name == \"agent:claimed\")' '{Path.Combine(state, "issues.json")}' > /dev/null",
            Claim7("claude-cloud/two"));

        var (exitCode, output) = Run("release.sh", "7", "Claimed by mistake.");

        exitCode.ShouldBe(0, output);
        var claim = File.ReadAllText(concurrent);
        claim.ShouldStartWith("7 agent/7", Case.Sensitive, claim);
        Head("agent/7").ShouldBe("chore(board): claim #7");
        Executor("agent/7").ShouldBe("claude-cloud/two");
        Labels(IssueState(7)).ShouldContain("agent:claimed");
        Field(7, "STATUS").ShouldBe("Claimed");
        Field(7, "EXECUTOR").ShouldBe("claude-cloud/two");
    }

    [Fact]
    public void A_claim_landing_after_a_release_has_parked_the_branch_and_read_it_back_keeps_its_fields()
    {
        Issues(Issue(7, "Pay an invoice", [.. ReadyBackend, "agent:claimed"]));
        Branch("agent/7", "chore(board): claim #7", Now.AddMinutes(-10), "claude-cloud/one");
        var concurrent = RightAfterTheGhCallWhere(
            $"git --git-dir '{origin}' log -1 --format=%s refs/heads/agent/7 | grep -q '^chore(board): release #7'",
            Claim7("claude-cloud/two"));

        var (exitCode, output) = Run("release.sh", "7", "Claimed by mistake.");

        exitCode.ShouldBe(0, output);
        var claim = File.ReadAllText(concurrent);
        claim.ShouldStartWith("7 agent/7", Case.Sensitive, claim);
        Executor("agent/7").ShouldBe("claude-cloud/two");
        Labels(IssueState(7)).ShouldContain("agent:claimed");
        Field(7, "STATUS").ShouldBe("Claimed");
        Field(7, "EXECUTOR").ShouldBe("claude-cloud/two");
        Comments(7).ShouldContain("Released: Claimed by mistake.");
    }

    /// <summary>Another agent parks #7's branch at the head release.sh is about to read back, as a lapse or another release does.</summary>
    private string Park7 =>
        $"bash -c 'source {Path.Combine(ProjectDirectory, ".github/scripts/board/lib.sh")}; board_park 7 \"The claim lapsed.\" && board_unclaim 7 && board_status 7 Todo && board_executor 7 \"\"'";

    [Fact]
    public void A_release_whose_branch_is_parked_and_claimed_by_others_once_it_has_read_it_leaves_the_new_claim_its_label_and_fields()
    {
        Issues(Issue(7, "Pay an invoice", [.. ReadyBackend, "agent:claimed"]));
        Branch("agent/7", "chore(board): claim #7", Now.AddMinutes(-10), "claude-cloud/one");
        var concurrent = RightAfterTheGhCallWhere("true", $"{Park7} && {Claim7("claude-cloud/two")}");

        var (exitCode, output) = Run("release.sh", "7", "Claimed by mistake.");

        exitCode.ShouldBe(1, output);
        var claim = File.ReadAllText(concurrent);
        claim.ShouldStartWith("7 agent/7", Case.Sensitive, claim);
        Head("agent/7").ShouldBe("chore(board): claim #7");
        Executor("agent/7").ShouldBe("claude-cloud/two");
        Labels(IssueState(7)).ShouldContain("agent:claimed");
        Field(7, "STATUS").ShouldBe("Claimed");
        Field(7, "EXECUTOR").ShouldBe("claude-cloud/two");
        output.ShouldContain("moved", Case.Sensitive, output);
    }

    [Fact]
    public void A_release_whose_branch_another_agent_parks_once_it_has_read_it_leaves_the_issue_in_todo()
    {
        Issues(Issue(7, "Pay an invoice", [.. ReadyBackend, "agent:claimed"]));
        Branch("agent/7", "chore(board): claim #7", Now.AddMinutes(-10), "claude-cloud/one");
        var concurrent = RightAfterTheGhCallWhere("true", Park7);

        var (exitCode, output) = Run("release.sh", "7", "Claimed by mistake.");

        exitCode.ShouldBe(1, output);
        File.ReadAllText(concurrent).ShouldBe("exit=0\n", File.ReadAllText(concurrent));
        Head("agent/7").ShouldBe("chore(board): release #7");
        Labels(IssueState(7)).ShouldNotContain("agent:claimed");
        Field(7, "STATUS").ShouldBe("Todo");
        Field(7, "EXECUTOR").ShouldBe("");
        output.ShouldContain("moved", Case.Sensitive, output);
    }

    [Fact]
    public void A_release_the_remote_refuses_leaves_the_issue_claimed()
    {
        Issues(Issue(7, "Pay an invoice", [.. ReadyBackend, "agent:claimed"]));
        Branch("agent/7", "chore(board): claim #7", Now.AddMinutes(-10));
        Directory.CreateDirectory(Path.Combine(state, "board"));
        File.WriteAllText(Path.Combine(state, "board", "7.STATUS"), "Claimed");
        File.WriteAllText(Path.Combine(state, "board", "7.EXECUTOR"), "codex-cloud/other");
        var hook = Path.Combine(origin, "hooks", "pre-receive");
        File.WriteAllText(hook, "#!/bin/sh\necho 'Write access is not permitted through this proxy.' >&2\nexit 1\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(hook, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var (exitCode, output) = Run("release.sh", "7", "Claimed by mistake.");

        exitCode.ShouldBe(1, output);
        output.ShouldContain("still claimed");
        Head("agent/7").ShouldBe("chore(board): claim #7");
        Labels(IssueState(7)).ShouldContain("agent:claimed");
        Field(7, "STATUS").ShouldBe("Claimed");
        Field(7, "EXECUTOR").ShouldBe("codex-cloud/other");
        Comments(7).ShouldNotContain("Released");
    }

    [Fact]
    public void Two_agents_claiming_in_one_lane_at_once_take_distinct_issues()
    {
        Issues(Issue(7, "Pay an invoice", ReadyBackend), Issue(9, "Refund an invoice", ReadyBackend));
        var concurrent = ClaimRightAfterTheNextPush("claude-cloud/two");

        var (exitCode, output) = Run("next.sh", "backend", "claude-cloud/one");

        exitCode.ShouldBe(0, output);
        output.Trim().ShouldBe("7 agent/7");
        File.ReadAllText(concurrent).ShouldStartWith("9 agent/9", Case.Sensitive, File.ReadAllText(concurrent));
        Executor("agent/7").ShouldBe("claude-cloud/one");
        Executor("agent/9").ShouldBe("claude-cloud/two");
    }

    [Fact]
    public void The_janitor_parks_lapsed_claims_and_leaves_live_ones()
    {
        Issues(
            Issue(3, "Has a pull request", ReadyBackend),
            Issue(4, "Claimed recently", ReadyBackend),
            Issue(5, "Parked", ReadyBackend),
            Issue(7, "Lapsed", [.. ReadyBackend, "agent:claimed"]),
            Issue(9, "Pushed recently", ReadyBackend));
        Branch("agent/3", "chore(board): claim #3", Now.AddHours(-5));
        OpenPullRequest("agent/3");
        Branch("agent/4", "chore(board): claim #4", Now.AddHours(-1));
        Branch("agent/5", "chore(board): claim #5", Now.AddHours(-9));
        Branch("agent/5", "chore(board): release #5", Now.AddHours(-8));
        Branch("agent/7", "chore(board): claim #7", Now.AddHours(-6));
        Branch("agent/7", "Pay an invoice", Now.AddHours(-5));
        Branch("agent/9", "Refund an invoice", Now.AddMinutes(-30));

        var (exitCode, output) = Run("janitor.sh");

        exitCode.ShouldBe(0, output);
        output.Trim().ShouldBe("Returned #7 to Todo.");
        Head("agent/7").ShouldBe("chore(board): release #7");
        Executor("agent/7").ShouldBe("codex-cloud/other");
        Field(7, "STATUS").ShouldBe("Todo");
        Comments(7).ShouldContain("lapsed");
        Labels(IssueState(7)).ShouldNotContain("agent:claimed");
        Head("agent/3").ShouldBe("chore(board): claim #3");
        Head("agent/4").ShouldBe("chore(board): claim #4");
        Head("agent/5").ShouldBe("chore(board): release #5");
        Head("agent/9").ShouldBe("Refund an invoice");
    }

    [Fact]
    public void The_janitor_leaves_a_branch_alone_when_it_cannot_ask_for_its_pull_requests()
    {
        Issues(Issue(7, "Lapsed", [.. ReadyBackend, "agent:claimed"]));
        Branch("agent/7", "chore(board): claim #7", Now.AddHours(-6));
        File.WriteAllText(Path.Combine(state, "fail-pulls"), "");

        var (_, output) = Run("janitor.sh");

        output.ShouldNotContain("Returned #7");
        Head("agent/7").ShouldBe("chore(board): claim #7");
        Labels(IssueState(7)).ShouldContain("agent:claimed");
    }

    [Fact]
    public void The_janitor_finishes_a_release_that_parked_the_branch_but_left_the_claim_label()
    {
        Issues(Issue(7, "Pay an invoice", [.. ReadyBackend, "agent:claimed"]));
        Branch("agent/7", "chore(board): claim #7", Now.AddHours(-3));
        Branch("agent/7", "chore(board): release #7", Now.AddHours(-2));

        var (exitCode, output) = Run("janitor.sh");

        exitCode.ShouldBe(0, output);
        Labels(IssueState(7)).ShouldNotContain("agent:claimed");
        var (claimed, claim) = Run("next.sh", "backend", "claude-cloud/lane-backend");
        claimed.ShouldBe(0, claim);
        claim.ShouldStartWith("7 agent/7");
    }

    [Theory]
    [InlineData(null, "Claimed", "Todo", "")]
    [InlineData("needs:decision", "Blocked", "Blocked", "codex-cloud/other")]
    public void A_give_back_the_janitor_finishes_also_resets_the_board_unless_the_issue_is_escalated(
        string? escalation,
        string status,
        string expectedStatus,
        string expectedExecutor)
    {
        Issues(Issue(7, "Pay an invoice", [.. ReadyBackend, "agent:claimed", .. escalation is null ? Array.Empty<string>() : [escalation]]));
        Branch("agent/7", "chore(board): claim #7", Now.AddHours(-3));
        Branch("agent/7", "chore(board): release #7", Now.AddHours(-2));
        Directory.CreateDirectory(Path.Combine(state, "board"));
        File.WriteAllText(Path.Combine(state, "board", "7.STATUS"), status);
        File.WriteAllText(Path.Combine(state, "board", "7.EXECUTOR"), "codex-cloud/other");

        var (exitCode, output) = Run("janitor.sh");

        exitCode.ShouldBe(0, output);
        Field(7, "STATUS").ShouldBe(expectedStatus);
        Field(7, "EXECUTOR").ShouldBe(expectedExecutor);
    }

    // Labels and board fields have no compare-and-swap, so a stale write can mark a parked issue claimed again after its
    // claim ended (#402): the janitor repairs it, as it would a give-back that stopped half-way.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_janitor_returns_a_parked_issue_still_shown_as_claimed_to_todo(bool labelled)
    {
        Issues(Issue(7, "Pay an invoice", [.. ReadyBackend, .. labelled ? ["agent:claimed"] : Array.Empty<string>()]));
        Branch("agent/7", "chore(board): claim #7", Now.AddHours(-3));
        Branch("agent/7", "chore(board): release #7", Now.AddHours(-2));
        Directory.CreateDirectory(Path.Combine(state, "board"));
        File.WriteAllText(Path.Combine(state, "board", "7.STATUS"), "Claimed");
        File.WriteAllText(Path.Combine(state, "board", "7.EXECUTOR"), "codex-cloud/other");

        var (exitCode, output) = Run("janitor.sh");

        exitCode.ShouldBe(0, output);
        Labels(IssueState(7)).ShouldNotContain("agent:claimed");
        Field(7, "STATUS").ShouldBe("Todo");
        Field(7, "EXECUTOR").ShouldBe("");
        Head("agent/7").ShouldBe("chore(board): release #7");
    }

    // A claim whose Status write lands after an escalation parked the branch leaves an escalated issue shown as Claimed.
    [Theory]
    [InlineData("needs:decision", false)]
    [InlineData("agent:blocked", false)]
    [InlineData("needs:decision", true)]
    public void The_janitor_shows_a_parked_escalated_issue_still_shown_as_claimed_as_blocked(string escalation, bool labelled)
    {
        Issues(Issue(7, "Pay an invoice", [.. ReadyBackend, escalation, .. labelled ? ["agent:claimed"] : Array.Empty<string>()]));
        Branch("agent/7", "chore(board): claim #7", Now.AddHours(-3));
        Branch("agent/7", "chore(board): release #7", Now.AddHours(-2));
        Directory.CreateDirectory(Path.Combine(state, "board"));
        File.WriteAllText(Path.Combine(state, "board", "7.STATUS"), "Claimed");
        File.WriteAllText(Path.Combine(state, "board", "7.EXECUTOR"), "codex-cloud/other");

        var (exitCode, output) = Run("janitor.sh");

        exitCode.ShouldBe(0, output);
        Labels(IssueState(7)).ShouldNotContain("agent:claimed");
        Labels(IssueState(7)).ShouldContain(escalation);
        Field(7, "STATUS").ShouldBe("Blocked");
        Field(7, "EXECUTOR").ShouldBe("codex-cloud/other");
        Head("agent/7").ShouldBe("chore(board): release #7");
    }

    [Fact]
    public void The_janitor_leaves_a_live_claim_shown_as_claimed_alone()
    {
        Issues(Issue(7, "Pay an invoice", [.. ReadyBackend, "agent:claimed"]));
        Branch("agent/7", "chore(board): release #7", Now.AddHours(-2));
        Branch("agent/7", "chore(board): claim #7", Now.AddMinutes(-30));
        Directory.CreateDirectory(Path.Combine(state, "board"));
        File.WriteAllText(Path.Combine(state, "board", "7.STATUS"), "Claimed");
        File.WriteAllText(Path.Combine(state, "board", "7.EXECUTOR"), "codex-cloud/other");

        var (exitCode, output) = Run("janitor.sh");

        exitCode.ShouldBe(0, output);
        output.ShouldBeEmpty();
        Labels(IssueState(7)).ShouldContain("agent:claimed");
        Field(7, "STATUS").ShouldBe("Claimed");
        Field(7, "EXECUTOR").ShouldBe("codex-cloud/other");
        Head("agent/7").ShouldBe("chore(board): claim #7");
    }

    [Fact]
    public void The_janitor_repairing_a_stale_claimed_status_keeps_a_claim_that_lands_meanwhile()
    {
        Issues(Issue(7, "Pay an invoice", ReadyBackend));
        Branch("agent/7", "chore(board): claim #7", Now.AddHours(-3));
        Branch("agent/7", "chore(board): release #7", Now.AddHours(-2));
        Directory.CreateDirectory(Path.Combine(state, "board"));
        File.WriteAllText(Path.Combine(state, "board", "7.STATUS"), "Claimed");
        // Another agent claims the parked branch right after the janitor has read the board.
        var concurrent = RightAfterTheGhCallWhere(
            $"grep -q '^gh project item-list' '{Path.Combine(state, "log")}'",
            Claim7("claude-cloud/two"));

        var (exitCode, output) = Run("janitor.sh");

        exitCode.ShouldBe(0, output);
        File.ReadAllText(concurrent).ShouldBe("7 agent/7\nexit=0\n", File.ReadAllText(concurrent));
        Head("agent/7").ShouldBe("chore(board): claim #7");
        Executor("agent/7").ShouldBe("claude-cloud/two");
        Labels(IssueState(7)).ShouldContain("agent:claimed");
        Field(7, "STATUS").ShouldBe("Claimed");
        Field(7, "EXECUTOR").ShouldBe("claude-cloud/two");
    }

    [Fact]
    public void A_claim_made_under_the_old_branch_name_still_holds_the_issue()
    {
        Issues(Issue(7, "Pay an invoice", ReadyBackend));
        Branch("agent/7" + "-pay-an-invoice", "chore(board): claim #7", Now.AddMinutes(-10));

        var (exitCode, output) = Run("next.sh", "backend", "claude-cloud/lane-backend");

        exitCode.ShouldBe(3, output);
        HasBranch("agent/7").ShouldBeFalse();
    }

    [Fact]
    public void The_janitor_returns_a_lapsed_claim_made_under_the_old_branch_name()
    {
        Issues(Issue(7, "Pay an invoice", [.. ReadyBackend, "agent:claimed"]));
        Branch("agent/7" + "-pay-an-invoice", "chore(board): claim #7", Now.AddHours(-30));

        var (exitCode, output) = Run("janitor.sh");

        exitCode.ShouldBe(0, output);
        output.ShouldContain("Returned #7 to Todo.");
        Head("agent/7" + "-pay-an-invoice").ShouldBe("chore(board): release #7");
        HasBranch("agent/7").ShouldBeFalse();
    }

    [Fact]
    public void The_janitor_leaves_an_agent_branch_without_an_issue_number_alone()
    {
        Issues(Issue(7, "Pay an invoice", [.. ReadyBackend, "agent:claimed"]));
        Branch("agent/notes", "Work in progress", Now.AddHours(-30));

        var (exitCode, output) = Run("janitor.sh");

        exitCode.ShouldBe(0, output);
        Head("agent/notes").ShouldBe("Work in progress");
    }

    [Fact]
    public void A_lapse_the_janitor_returns_keeps_a_claim_that_lands_meanwhile()
    {
        Issues(Issue(7, "Pay an invoice", [.. ReadyBackend, "agent:claimed"]));
        Branch("agent/7", "chore(board): claim #7", Now.AddHours(-6));
        // Another agent claims the parked branch the moment the janitor's release lands.
        var hook = Path.Combine(origin, "hooks", "post-receive");
        File.WriteAllText(hook, $$"""
            #!/bin/sh
            rm "$0"
            git --git-dir='{{origin}}' update-ref refs/heads/agent/7 "$(git --git-dir='{{origin}}' commit-tree 'refs/heads/agent/7^{tree}' -p refs/heads/agent/7 -m 'chore(board): claim #7')"
            """);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(hook, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var (exitCode, output) = Run("janitor.sh");

        exitCode.ShouldBe(0, output);
        Head("agent/7").ShouldBe("chore(board): claim #7");
        Labels(IssueState(7)).ShouldContain("agent:claimed");
        Field(7, "STATUS").ShouldNotBe("Todo");
    }

    [Fact]
    public void The_janitor_leaves_the_branch_of_a_closed_issue_alone()
    {
        Issues(Issue(7, "Paid", [.. ReadyBackend, "agent:claimed"], state: "closed"));
        Branch("agent/7", "Pay an invoice", Now.AddHours(-30));

        var (exitCode, output) = Run("janitor.sh");

        exitCode.ShouldBe(0, output);
        output.ShouldNotContain("Returned #7");
        Head("agent/7").ShouldBe("Pay an invoice");
    }

    [Fact]
    public void Escalation_goes_to_the_lane_owner_with_the_fewest_open_assignments_below_the_limit()
    {
        Owners("wip-limit: 2\nlanes:\n  backend: { owners: [alice, bob, carol] }\n  frontend: { owners: [dave] }\n");
        Issues(
            Issue(1, "Alice's first", ["lane:backend"], ["alice"]),
            Issue(2, "Alice's second", ["lane:backend"], ["alice"]),
            Issue(3, "Bob's", ["lane:backend"], ["bob"]),
            Issue(4, "Carol's", ["lane:backend"], ["carol"]),
            Issue(5, "Carol's other", ["lane:frontend"], ["carol"]),
            Issue(7, "Pay an invoice", [.. ReadyBackend, "agent:claimed"]));
        Branch("agent/7", "chore(board): claim #7", Now.AddMinutes(-10));

        var (exitCode, output) = Run("escalate.sh", "7", "needs:decision", "Refund to the card or as credit?");

        exitCode.ShouldBe(0, output);
        var issue = IssueState(7);
        Assignees(issue).ShouldBe(["bob"]);
        Labels(issue).ShouldContain("needs:decision");
        Field(7, "STATUS").ShouldBe("Blocked");
        Head("agent/7").ShouldBe("chore(board): release #7");
        Labels(issue).ShouldNotContain("agent:claimed");
        Comments(7).ShouldContain("@bob, this needs you (needs:decision)");
        Comments(7).ShouldContain("Refund to the card or as credit?");
    }

    [Fact]
    public void An_escalation_holds_the_issue_before_it_lets_go_of_the_claim()
    {
        Owners("wip-limit: 1\nlanes:\n  backend: { owners: [alice] }\n");
        Issues(Issue(7, "Pay an invoice", [.. ReadyBackend, "agent:claimed"]));
        Branch("agent/7", "chore(board): claim #7", Now.AddMinutes(-10));

        var (exitCode, output) = Run("escalate.sh", "7", "needs:decision", "Refund to the card or as credit?");

        exitCode.ShouldBe(0, output);
        var log = File.ReadAllLines(Path.Combine(state, "log"));
        var held = Array.FindIndex(log, line => line.Contains("issues/7/labels -f labels[]=needs:decision", StringComparison.Ordinal));
        var released = Array.FindIndex(log, line => line.Contains("issues/7/labels/agent%3Aclaimed", StringComparison.Ordinal));
        held.ShouldBeGreaterThanOrEqualTo(0, string.Join('\n', log));
        released.ShouldBeGreaterThan(held, string.Join('\n', log));
    }

    [Fact]
    public void An_escalation_holds_the_issue_before_it_parks_the_branch()
    {
        Owners("wip-limit: 1\nlanes:\n  backend: { owners: [alice] }\n");
        Issues(Issue(7, "Pay an invoice", [.. ReadyBackend, "agent:claimed"]));
        Branch("agent/7", "chore(board): claim #7", Now.AddMinutes(-10));
        var hook = Path.Combine(origin, "hooks", "pre-receive");
        File.WriteAllText(hook, $"#!/bin/sh\necho push >> '{state}/log'\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(hook, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var (exitCode, output) = Run("escalate.sh", "7", "needs:decision", "Refund to the card or as credit?");

        exitCode.ShouldBe(0, output);
        var log = File.ReadAllLines(Path.Combine(state, "log"));
        var held = Array.FindIndex(log, line => line.Contains("issues/7/labels -f labels[]=needs:decision", StringComparison.Ordinal));
        var parked = Array.IndexOf(log, "push");
        held.ShouldBeGreaterThanOrEqualTo(0, string.Join('\n', log));
        parked.ShouldBeGreaterThan(held, string.Join('\n', log));
    }

    [Fact]
    public void An_escalation_whose_branch_cannot_be_parked_takes_its_label_back()
    {
        Owners("wip-limit: 1\nlanes:\n  backend: { owners: [alice] }\n");
        Issues(Issue(7, "Pay an invoice", [.. ReadyBackend, "agent:claimed"]));
        Branch("agent/7", "chore(board): claim #7", Now.AddMinutes(-10));
        var hook = Path.Combine(origin, "hooks", "pre-receive");
        File.WriteAllText(hook, "#!/bin/sh\necho 'Write access is not permitted through this proxy.' >&2\nexit 1\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(hook, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var (exitCode, output) = Run("escalate.sh", "7", "needs:decision", "Refund to the card or as credit?");

        exitCode.ShouldBe(1, output);
        Labels(IssueState(7)).ShouldNotContain("needs:decision");
        Labels(IssueState(7)).ShouldContain("agent:claimed");
    }

    [Fact]
    public void An_owners_file_that_cannot_be_read_fails_the_escalation_instead_of_finding_no_capacity()
    {
        Owners("wip-limit: 2\nlanes: [backend]\n");
        Issues(Issue(7, "Pay an invoice", [.. ReadyBackend, "agent:claimed"]));
        Branch("agent/7", "chore(board): claim #7", Now.AddMinutes(-10));

        var (exitCode, output) = Run("escalate.sh", "7", "needs:decision", "Refund to the card or as credit?");

        exitCode.ShouldNotBe(0, output);
        Comments(7).ShouldNotContain("has capacity");
        Labels(IssueState(7)).ShouldNotContain("needs:decision");
        Head("agent/7").ShouldBe("chore(board): claim #7");
    }

    [Fact]
    public void Escalation_without_an_owner_with_capacity_leaves_the_issue_unassigned_and_says_so()
    {
        Owners("wip-limit: 1\nlanes:\n  backend: { owners: [alice] }\n");
        Issues(Issue(1, "Alice's", ["lane:backend"], ["alice"]), Issue(7, "Pay an invoice", ReadyBackend));

        var (exitCode, output) = Run("escalate.sh", "7", "agent:blocked", "error CS0103: The name 'Refund' does not exist");

        exitCode.ShouldBe(0, output);
        var issue = IssueState(7);
        Assignees(issue).ShouldBeEmpty();
        Labels(issue).ShouldContain("agent:blocked");
        Comments(7).ShouldContain("no owner of lane 'backend' in docs/owners.yml has capacity");
        Comments(7).ShouldContain("error CS0103");
    }

    [Fact]
    public void An_escalated_issue_returns_to_todo_when_its_developer_unassigns_themselves()
    {
        Issues(Issue(7, "Pay an invoice", ["lane:backend", "needs:decision"]));

        var (exitCode, output) = Run("return-to-todo.sh", "7");

        exitCode.ShouldBe(0, output);
        var issue = IssueState(7);
        Labels(issue).ShouldBe(["lane:backend", "agent:ready"], ignoreOrder: true);
        Field(7, "STATUS").ShouldBe("Todo");
    }

    [Fact]
    public void An_issue_that_still_has_an_assignee_stays_with_them()
    {
        Issues(Issue(7, "Pay an invoice", ["lane:backend", "needs:decision"], ["bob"]));

        var (exitCode, output) = Run("return-to-todo.sh", "7");

        exitCode.ShouldBe(0, output);
        Labels(IssueState(7)).ShouldContain("needs:decision");
        Field(7, "STATUS").ShouldBeNull();
    }

    private const string MixedFindings = """
        {"findings": [
          {"severity": "blocking", "file": "src/Invoice.cs", "line": 12, "message": "Paying twice charges twice."},
          {"severity": "optional", "file": "src/InvoiceId.cs", "line": null, "message": "Name the property Value."}
        ]}
        """;

    private string Findings(string output)
    {
        var path = Path.Combine(state, "findings.json");
        File.WriteAllText(path, output);
        return path;
    }

    private JsonArray Reviews()
    {
        var path = Path.Combine(state, "reviews.json");
        return File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path))!.AsArray() : [];
    }

    [Fact]
    public void A_blocking_finding_is_posted_on_its_line_and_fails_the_review()
    {
        var (exitCode, output) = Run("report-review.sh", "5", Findings(MixedFindings), "codex");

        exitCode.ShouldBe(1, output);
        output.ShouldContain("1 blocking");
        var review = Reviews().ShouldHaveSingleItem()!;
        var body = (string)review["body"]!;
        body.ShouldContain("codex");
        body.ShouldContain("1 blocking, 1 optional");
        body.ShouldContain("Name the property Value.");
        var comment = review["comments"]!.AsArray().ShouldHaveSingleItem()!;
        ((string)comment["path"]!).ShouldBe("src/Invoice.cs");
        ((int)comment["line"]!).ShouldBe(12);
        ((string)comment["body"]!).ShouldContain("Paying twice charges twice.");
    }

    [Fact]
    public void Optional_findings_are_posted_and_the_review_passes()
    {
        var (exitCode, output) = Run(
            "report-review.sh",
            "5",
            Findings("""{"findings": [{"severity": "optional", "file": "src/Invoice.cs", "line": 3, "message": "Shorter name?"}]}"""),
            "claude");

        exitCode.ShouldBe(0, output);
        ((string)Reviews().ShouldHaveSingleItem()!["body"]!).ShouldContain("0 blocking, 1 optional");
    }

    [Fact]
    public void A_review_without_findings_passes_and_says_so()
    {
        var (exitCode, output) = Run("report-review.sh", "5", Findings("""{"findings": []}"""), "codex");

        exitCode.ShouldBe(0, output);
        ((string)Reviews().ShouldHaveSingleItem()!["body"]!).ShouldEndWith("No findings.");
    }

    [Fact]
    public void A_reviewer_that_reports_no_findings_list_fails_the_review()
    {
        var (exitCode, output) = Run("report-review.sh", "5", Findings("I could not run the build."), "codex");

        exitCode.ShouldBe(1, output);
        output.ShouldContain("did not report its findings");
        Reviews().ShouldBeEmpty();
    }

    [Theory]
    [InlineData("""{"findings": [{"severity": "blocker", "file": "a.cs", "line": 1, "message": "Wrong."}]}""")]
    [InlineData("""{"findings": [{"severity": "blocking", "file": "a.cs", "line": 1}]}""")]
    [InlineData("""{"findings": [{"severity": "optional", "file": "a.cs", "line": "1", "message": "Wrong."}]}""")]
    [InlineData("""{"findings": ["Wrong."]}""")]
    public void A_finding_outside_the_schema_fails_the_review(string answer)
    {
        var (exitCode, output) = Run("report-review.sh", "5", Findings(answer), "codex");

        exitCode.ShouldBe(1, output);
        output.ShouldContain("did not report its findings");
        Reviews().ShouldBeEmpty();
    }

    /// <summary>
    /// Copilot's CLI cannot hold the model to the schema, and models write prose before their answer: the findings are
    /// the last top-level object in the answer that has the schema's shape, wherever it stands. A code fence is prose.
    /// </summary>
    [Theory]
    [InlineData("I read the diff. One thing blocks:\n\n" + MixedFindings)]
    [InlineData("Here are the findings:\n```json\n" + MixedFindings + "\n```\n")]
    [InlineData("""Mind the `{` in Invoice.cs, and "quotes". """ + MixedFindings + "\nThat is all.")]
    [InlineData("""{"findings": [{"severity": "major"}]} """ + MixedFindings)]
    [InlineData(MixedFindings + """ {"findings": "none"}""")]
    public void The_findings_are_the_last_object_in_the_answer_that_has_the_schema_s_shape(string answer)
    {
        var (exitCode, output) = Run("report-review.sh", "5", Findings(answer), "codex");

        exitCode.ShouldBe(1, output);
        var review = Reviews().ShouldHaveSingleItem()!;
        ((string)review["body"]!).ShouldContain("1 blocking, 1 optional");
        ((string)review["comments"]!.AsArray().ShouldHaveSingleItem()!["body"]!).ShouldContain("Paying twice charges twice.");
    }

    [Fact]
    public void Of_two_objects_in_the_findings_shape_the_last_one_counts()
    {
        var answer = MixedFindings + "\nOn second thought, that was wrong:\n" + """{"findings": []}""";

        var (exitCode, output) = Run("report-review.sh", "5", Findings(answer), "codex");

        exitCode.ShouldBe(0, output);
        ((string)Reviews().ShouldHaveSingleItem()!["body"]!).ShouldEndWith("No findings.");
    }

    /// <summary>Only a top-level object is an answer; one quoted inside another object is not.</summary>
    [Theory]
    [InlineData("""So far: {"draft": {"findings": []}, "done": false}""")]
    [InlineData("""The answer would look like {"findings": [ but I could not finish.""")]
    [InlineData("```json\n{\"findings\": [{\"severity\": \"blocker\", \"file\": \"a.cs\", \"line\": 1, \"message\": \"Wrong.\"}]}\n```")]
    public void An_answer_without_a_top_level_object_in_the_findings_shape_fails_the_review(string answer)
    {
        var (exitCode, output) = Run("report-review.sh", "5", Findings(answer), "codex");

        exitCode.ShouldBe(1, output);
        output.ShouldContain("did not report its findings");
        Reviews().ShouldBeEmpty();
    }

    [Fact]
    public void When_github_refuses_a_line_comment_every_finding_goes_into_the_review_body()
    {
        File.WriteAllText(Path.Combine(state, "reject-inline"), "");

        var (exitCode, output) = Run("report-review.sh", "5", Findings(MixedFindings), "codex");

        exitCode.ShouldBe(1, output);
        var review = Reviews().ShouldHaveSingleItem()!;
        (review["comments"]?.AsArray() ?? []).ShouldBeEmpty();
        ((string)review["body"]!).ShouldContain("`src/Invoice.cs:12`");
        ((string)review["body"]!).ShouldContain("Paying twice charges twice.");
    }

    private static string Repository(params string[] commitMessages)
    {
        var directory = Directory.CreateTempSubdirectory("fabric-git-").FullName;
        var identity = new Dictionary<string, string>
        {
            ["GIT_AUTHOR_NAME"] = "Agent",
            ["GIT_AUTHOR_EMAIL"] = "agent@example.com",
            ["GIT_COMMITTER_NAME"] = "Agent",
            ["GIT_COMMITTER_EMAIL"] = "agent@example.com",
        };
        Shell.Run(directory, "git", "init", "--quiet", "--initial-branch=main").ExitCode.ShouldBe(0);
        Shell.Run(directory, identity, "git", "commit", "--quiet", "--allow-empty", "-m", "base").ExitCode.ShouldBe(0);
        Shell.Run(directory, "git", "tag", "base").ExitCode.ShouldBe(0);
        foreach (var message in commitMessages)
        {
            Shell.Run(directory, identity, "git", "commit", "--quiet", "--allow-empty", "-m", message).ExitCode.ShouldBe(0);
        }

        return directory;
    }

    [Theory]
    [InlineData("claude", "codex", "Agent-Executor: claude-cloud/lane-backend", "Agent-Executor: claude-local/laptop")]
    [InlineData("codex", "claude", "Agent-Executor: codex-cloud/lane-backend")]
    [InlineData("a developer", "claude")]
    [InlineData("a developer with Claude Code", "codex", "Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>")]
    public void The_reviewer_is_from_the_other_model_family(string author, string reviewer, params string[] trailers)
    {
        var repository = Repository([.. trailers.Select(trailer => $"Change\n\n{trailer}"), "Plain change"]);

        var (exitCode, output) = RunIn(repository, "reviewer.sh", "base", "HEAD");

        exitCode.ShouldBe(0, $"{author}: {output}");
        output.Trim().ShouldBe(reviewer);
        Directory.Delete(repository, recursive: true);
    }

    [Fact]
    public void The_review_workflow_fails_when_no_family_can_review()
    {
        var workflow = File.ReadAllLines(Path.Combine(ProjectDirectory, ".github", "workflows", "cross-model-review.yml"));
        var choose = Array.FindIndex(workflow, line => line.Contains("id: choose", StringComparison.Ordinal));
        var run = Array.FindIndex(workflow, choose, line => line.Trim().StartsWith("run:", StringComparison.Ordinal));
        var script = workflow[run].Trim() == "run: |"
            ? string.Join('\n', workflow
                .Skip(run + 1)
                .TakeWhile(line => !line.TrimStart().StartsWith("env:", StringComparison.Ordinal))
                .Select(line => line.Trim()))
            : workflow[run].Trim()["run: ".Length..];
        script.ShouldContain("reviewer.sh");
        var repository = Repository("One\n\nAgent-Executor: claude-cloud/a", "Two\n\nAgent-Executor: codex-cloud/b");
        var output = Path.Combine(state, "github-output");

        var (exitCode, log) = Shell.Run(
            repository,
            new Dictionary<string, string>
            {
                ["GITHUB_OUTPUT"] = output,
                ["GITHUB_REPOSITORY"] = "acme/shop",
                ["BASE"] = "base",
                ["HEAD"] = "HEAD",
                ["GATE"] = Path.Combine(ProjectDirectory, ".github"),
                ["PATH"] = Path.Combine(AppContext.BaseDirectory, "Board") + ":" + Environment.GetEnvironmentVariable("PATH"),
            },
            "bash",
            "-e",
            "-c",
            script.Replace(".github/scripts/board/", Path.Combine(ProjectDirectory, ".github/scripts/board/") , StringComparison.Ordinal));

        exitCode.ShouldNotBe(0, $"{script}\n{log}");
        log.ShouldContain("more than one model family");
        Directory.Delete(repository, recursive: true);
    }

    [Theory]
    [InlineData("gpt")]
    [InlineData("Codex")]
    public void A_default_reviewer_that_is_no_family_fails_instead_of_skipping_the_review(string defaultReviewer)
    {
        var repository = Repository("Plain change");
        extraEnvironment["BOARD_DEFAULT_REVIEWER"] = defaultReviewer;

        var (exitCode, output) = RunIn(repository, "reviewer.sh", "base", "HEAD");

        exitCode.ShouldBe(1, output);
        output.ShouldContain("claude or codex");
        Directory.Delete(repository, recursive: true);
    }

    [Fact]
    public void The_review_gate_runs_its_own_scripts_and_schema_from_the_base_branch()
    {
        var workflow = File.ReadAllText(Path.Combine(ProjectDirectory, ".github", "workflows", "cross-model-review.yml"));

        // The gate's checkout is the target job's: on a pull request event, the event's base SHA.
        workflow.ShouldContain("ref: ${{ needs.target.outputs.gate }}");
        workflow.ShouldContain("EVENT_BASE: ${{ github.event.pull_request.base.sha }}");
        workflow.ShouldContain("echo \"gate=$EVENT_BASE\"");
        workflow.ShouldNotContain("bash .github/scripts/board/");
        workflow.ShouldNotContain("output-schema-file: .github/");
    }

    [Fact]
    public void Commits_from_both_families_have_no_independent_reviewer()
    {
        var repository = Repository("One\n\nAgent-Executor: claude-cloud/a", "Two\n\nAgent-Executor: codex-cloud/b");

        var (exitCode, output) = RunIn(repository, "reviewer.sh", "base", "HEAD");

        exitCode.ShouldBe(1, output);
        output.ShouldContain("more than one model family");
        Directory.Delete(repository, recursive: true);
    }

    [Theory]
    [InlineData("agent/7", 1)]
    [InlineData("feature/pay", 0)]
    public void Every_commit_on_an_agent_branch_names_its_executor(string branch, int expectedExitCode)
    {
        var repository = Repository("One\n\nAgent-Executor: claude-cloud/a", "Two, forgot the trailer");

        var (exitCode, output) = RunIn(repository, "check-trailers.sh", branch, "base", "HEAD");

        exitCode.ShouldBe(expectedExitCode, output);
        if (expectedExitCode == 1)
        {
            output.ShouldContain("Two, forgot the trailer");
            output.ShouldNotContain(" One");
        }

        Directory.Delete(repository, recursive: true);
    }

    /// <summary>
    /// The workflow's own step, run as GitHub would: main moved after the pull request opened, the agent merged it,
    /// and the event still carries the old base SHA. Main's commits are not the branch's to sign.
    /// </summary>
    [Theory]
    [InlineData("Merge main\n\nAgent-Executor: claude-cloud/a", 0)]
    [InlineData("Merge main, forgot the trailer", 1)]
    public void The_trailer_workflow_checks_the_branch_against_the_base_branch_tip_not_a_stale_base_sha(string mergeMessage, int expectedExitCode)
    {
        var repository = Repository();
        var git = (string[] arguments) =>
        {
            var (code, output) = Shell.Run(repository, BoardProject.GitIdentity, "git", arguments);
            code.ShouldBe(0, output);
            return output.Trim();
        };
        git(["checkout", "--quiet", "-b", "agent/7"]);
        git(["commit", "--quiet", "--allow-empty", "-m", "One\n\nAgent-Executor: claude-cloud/a"]);
        git(["checkout", "--quiet", "main"]);
        git(["commit", "--quiet", "--allow-empty", "-m", "Merge pull request #5 from acme/agent/5"]);
        git(["update-ref", "refs/remotes/origin/main", "main"]);
        git(["checkout", "--quiet", "agent/7"]);
        git(["merge", "--quiet", "--no-ff", "-m", mergeMessage, "main"]);
        var payload = new Dictionary<string, string>
        {
            ["github.head_ref"] = "agent/7",
            ["github.base_ref"] = "main",
            ["github.event.pull_request.base.ref"] = "main",
            ["github.event.pull_request.base.sha"] = git(["rev-parse", "base"]),
            ["github.event.pull_request.head.sha"] = git(["rev-parse", "HEAD"]),
        };
        var (run, environment) = WorkflowStep("agent-executor.yml", "check-trailers.sh", payload);

        var (exitCode, log) = Shell.Run(
            repository,
            environment,
            "bash",
            "-e",
            "-c",
            run.Replace(".github/scripts/board/", Path.Combine(ProjectDirectory, ".github/scripts/board/"), StringComparison.Ordinal));

        exitCode.ShouldBe(expectedExitCode, $"{run}\n{log}");
        log.ShouldNotContain("Merge pull request #5");
        if (expectedExitCode == 1)
        {
            log.ShouldContain("Merge main, forgot the trailer");
        }

        Directory.Delete(repository, recursive: true);
    }

    /// <summary>A workflow step's one-line <c>run</c> and its <c>env</c>, with each expression taken from the event.</summary>
    private (string Run, Dictionary<string, string> Environment) WorkflowStep(string workflow, string marker, Dictionary<string, string> payload)
    {
        var lines = File.ReadAllLines(Path.Combine(ProjectDirectory, ".github", "workflows", workflow));
        var run = Array.FindIndex(lines, line => line.TrimStart().StartsWith("run:", StringComparison.Ordinal) && line.Contains(marker, StringComparison.Ordinal));
        run.ShouldBeGreaterThanOrEqualTo(0, $"{workflow} has no step running {marker}");
        var env = Array.FindIndex(lines, run, line => line.Trim() == "env:");
        var indent = lines[env].Length - lines[env].TrimStart().Length;
        var environment = lines
            .Skip(env + 1)
            .TakeWhile(line => line.Length - line.TrimStart().Length > indent && line.Trim().Length > 0)
            .Select(line => line.Trim().Split(':', 2))
            .ToDictionary(
                pair => pair[0],
                pair => System.Text.RegularExpressions.Regex.Replace(
                    pair[1].Trim(),
                    @"\$\{\{\s*([^}]+?)\s*\}\}",
                    match => payload.TryGetValue(match.Groups[1].Value, out var value)
                        ? value
                        : throw new InvalidOperationException($"The test's event has no '{match.Groups[1].Value}'.")));
        environment["PATH"] = Environment.GetEnvironmentVariable("PATH")!;
        return (lines[run].Trim()["run: ".Length..], environment);
    }

    [Fact]
    public void An_agent_branch_whose_commits_all_name_their_executor_passes()
    {
        var repository = Repository("One\n\nAgent-Executor: claude-cloud/a", "Two\n\nAgent-Executor: claude-cloud/a");

        var (exitCode, output) = RunIn(repository, "check-trailers.sh", "agent/7", "base", "HEAD");

        exitCode.ShouldBe(0, output);
        Directory.Delete(repository, recursive: true);
    }

    [Theory]
    [InlineData("Two, not a conventional commit")]
    [InlineData("feature: an unknown type")]
    [InlineData("feat(nowhere): a scope the project does not have")]
    [InlineData("fix: ")]
    [InlineData("feat(board): a header that goes on and on, well past the hundred and twenty characters a commit header may have in this project")]
    public void A_commit_in_the_pull_request_that_is_not_a_conventional_commit_fails_the_check_by_name(string message)
    {
        var repository = Repository("feat(board): one\n\nAgent-Executor: claude-cloud/a", message);
        var commit = Shell.Run(repository, "git", "rev-parse", "--short", "HEAD").Output.Trim();

        var (exitCode, output) = RunIn(repository, "check-commits.sh", "base", "HEAD");

        exitCode.ShouldBe(1, output);
        output.ShouldContain($"{commit} {message.TrimEnd()}");
        output.ShouldNotContain("feat(board): one");
        Directory.Delete(repository, recursive: true);
    }

    [Fact]
    public void A_pull_request_whose_commits_are_all_conventional_commits_passes()
    {
        var repository = Repository("feat(board): one\n\nAgent-Executor: claude-cloud/a", "fix: two, without a scope", "refactor(web)!: three, breaking");

        var (exitCode, output) = RunIn(repository, "check-commits.sh", "base", "HEAD");

        exitCode.ShouldBe(0, output);
        Directory.Delete(repository, recursive: true);
    }

    [Fact]
    public void Commits_before_the_pull_request_and_merge_commits_in_it_are_not_checked()
    {
        var repository = Repository("Not conventional, but already on main");
        Shell.Run(repository, "git", "tag", "--force", "base").ExitCode.ShouldBe(0);
        var feature = Shell.Run(repository, BoardProject.GitIdentity, "git", "commit-tree", "HEAD^{tree}", "-p", "HEAD", "-m", "feat: one").Output.Trim();
        var merge = Shell.Run(repository, BoardProject.GitIdentity, "git", "commit-tree", "HEAD^{tree}", "-p", feature, "-p", "HEAD", "-m", "Merge branch 'main' into agent/7").Output.Trim();
        Shell.Run(repository, "git", "update-ref", "HEAD", merge).ExitCode.ShouldBe(0);

        var (exitCode, output) = RunIn(repository, "check-commits.sh", "base", "HEAD");

        exitCode.ShouldBe(0, output);
        Directory.Delete(repository, recursive: true);
    }

    /// <summary>
    /// The workflow's own step, run as GitHub would: a commit that is not a Conventional Commit landed on main directly
    /// after the pull request opened, the branch merged main, and the event still carries the old base SHA. Main's
    /// commits are not the pull request's to check; the branch's own still are.
    /// </summary>
    [Theory]
    [InlineData("feat(board): one", 0)]
    [InlineData("One, not a conventional commit", 1)]
    public void The_commit_message_workflow_checks_the_branch_against_the_base_branch_tip_not_a_stale_base_sha(string branchMessage, int expectedExitCode)
    {
        var repository = Repository();
        var git = (string[] arguments) =>
        {
            var (code, output) = Shell.Run(repository, BoardProject.GitIdentity, "git", arguments);
            code.ShouldBe(0, output);
            return output.Trim();
        };
        git(["checkout", "--quiet", "-b", "agent/7"]);
        git(["commit", "--quiet", "--allow-empty", "-m", branchMessage]);
        git(["checkout", "--quiet", "main"]);
        git(["commit", "--quiet", "--allow-empty", "-m", "Hotfix landed on main directly"]);
        git(["update-ref", "refs/remotes/origin/main", "main"]);
        git(["checkout", "--quiet", "agent/7"]);
        git(["merge", "--quiet", "--no-ff", "-m", "Merge branch 'main' into agent/7", "main"]);
        var payload = new Dictionary<string, string>
        {
            ["github.base_ref"] = "main",
            ["github.event.pull_request.base.ref"] = "main",
            ["github.event.pull_request.base.sha"] = git(["rev-parse", "base"]),
            ["github.event.pull_request.head.sha"] = git(["rev-parse", "HEAD"]),
        };
        var (run, environment) = WorkflowStep("commit-messages.yml", "check-commits.sh", payload);

        var (exitCode, log) = Shell.Run(
            repository,
            environment,
            "bash",
            "-e",
            "-c",
            run.Replace(".github/scripts/board/", Path.Combine(ProjectDirectory, ".github/scripts/board/"), StringComparison.Ordinal));

        exitCode.ShouldBe(expectedExitCode, $"{run}\n{log}");
        log.ShouldNotContain("Hotfix landed on main directly");
        if (expectedExitCode == 1)
        {
            log.ShouldContain(branchMessage);
        }

        Directory.Delete(repository, recursive: true);
    }

    [Fact]
    public void A_module_in_fabric_yaml_is_a_scope_without_a_list_kept_by_hand()
    {
        using var project = new GeneratedProject("saas-standard-react");
        var check = Path.Combine(project.ProjectDirectory, ".github/scripts/board/check-commits.sh");
        var repository = Repository("feat(billing): invoices");

        var (exitCodeBefore, outputBefore) = Shell.Run(repository, "bash", check, "base", "HEAD");
        project.AddModule("billing");
        var (exitCodeAfter, outputAfter) = Shell.Run(repository, "bash", check, "base", "HEAD");

        exitCodeBefore.ShouldBe(1, outputBefore);
        exitCodeAfter.ShouldBe(0, outputAfter);
        Directory.Delete(repository, recursive: true);
    }
}
