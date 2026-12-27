using YamlDotNet.RepresentationModel;

namespace Fabric.Packs.Tests;

/// <summary>
/// The generated CI's <c>changes</c> job and what the other jobs make of it (#980). A skipped job counts as passed for
/// a required check, so <c>backend</c> always runs and says what was left out on purpose: it fails unless
/// <c>changes</c> succeeded and gave every flag. The steps' own scripts run here on a pull request's checkout, with
/// GitHub's API a stand-in on <c>PATH</c>, and the conditions are read as GitHub reads them.
/// </summary>
public sealed class ChangesJobTests(ScopedProjects projects) : IClassFixture<ScopedProjects>
{
    private const string Profile = "saas-standard-react";
    private const string OnlyBackend = "needs.changes.outputs.backend == 'true'";
    private const string OneJob = "needs.changes.outputs.integration-shards == '[]'";
    private const string Sharded = "needs.changes.outputs.integration-shards != '[]'";
    private const string Module = "src/Modules/Billing/Billing.Domain/Invoice.cs";

    private static readonly string[] Outputs = ["scope", "backend", "web", "e2e", "modules", "integration-classes", "e2e-specs", "doc-tests"];

    /// <summary>Every profile, and the options that write CI steps no profile chooses.</summary>
    public static TheoryData<string, string> Choices
    {
        get
        {
            var data = new TheoryData<string, string>();
            foreach (var profile in Repository.Catalog.Profiles.Keys)
            {
                data.Add(profile, "");
            }

            foreach (var choice in (string[])
                [
                    "backend.test.framework=nunit", "backend.test.framework=tunit", "backend.test.integration=testcontainers",
                    "frontend.workspace=nx", "frontend.workspace=turborepo", "frontend.test.extras=screenshot-tests",
                ])
            {
                data.Add(Profile, choice);
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Choices))]
    public void Every_job_but_changes_needs_it_and_backend_runs_no_step_a_change_does_not_need(string profile, string choice)
    {
        var ci = CiWorkflow.Of(profile, Overrides(choice));

        // The Aspire integration tests may run in shards (#985); IntegrationShardTests has what backend makes of those jobs.
        string[] testJobs = choice == "backend.test.integration=testcontainers" ? [] : ["unit", "integration"];
        ci.Jobs.ShouldBe(["changes", .. testJobs, "backend", "frontend", "e2e"]);
        ci.Needs("changes").ShouldBeEmpty();
        foreach (var job in ci.Jobs.Skip(1).Where(job => job != "backend"))
        {
            ci.Needs(job).ShouldBe(["changes"], job);
        }

        ci.Needs("backend").ShouldBe(["changes", .. testJobs]);

        CiWorkflow.Scalar(ci.Job("frontend"), "if").ShouldBe("needs.changes.outputs.web == 'true'");
        CiWorkflow.Scalar(ci.Job("e2e"), "if").ShouldBe("needs.changes.outputs.e2e == 'true'");
        var guard = ci.Steps("backend")[0];
        CiWorkflow.Scalar(guard, "if").ShouldBeNull("the step that reads the result of changes may not be skipped");
        CiWorkflow.Value(guard, "continue-on-error").ShouldBeNull();
        CiWorkflow.Value(ci.Job("backend"), "continue-on-error").ShouldBeNull();
        foreach (var step in ci.Steps("backend").Skip(1))
        {
            var condition = CiWorkflow.Scalar(step, "if").ShouldNotBeNull(CiWorkflow.Name(step));
            string[] allowed = testJobs.Length == 0 ? [OnlyBackend] : [OnlyBackend, $"{OnlyBackend} && {OneJob}", $"{OnlyBackend} && {Sharded}"];
            allowed.ShouldContain(condition, CiWorkflow.Name(step));
        }
    }

    /// <summary>A push, the night, a run by hand and a pull request; never a label, which would cancel the running CI.</summary>
    [Fact]
    public void It_also_runs_every_night_and_by_hand_and_no_label_starts_it()
    {
        var on = CiWorkflow.Of(Profile).On;

        on.Children.Keys.Select(key => key.ToString()).ShouldBe(["push", "pull_request", "schedule", "workflow_dispatch"]);
        CiWorkflow.Value(on, "pull_request")!.ToString().ShouldBeEmpty();
        CiWorkflow.Scalar(((YamlSequenceNode)CiWorkflow.Value(on, "schedule")!).Children.ShouldHaveSingleItem(), "cron")!
            .ShouldMatch(@"^[1-9]\d? \d+ \* \* \*$");
    }

    [Fact]
    public void The_changes_job_hands_on_every_line_of_the_script_and_reads_the_pull_request_s_labels_itself()
    {
        var ci = CiWorkflow.Of(Profile);
        var changes = ci.Job("changes");

        var outputs = (YamlMappingNode)CiWorkflow.Value(changes, "outputs")!;
        outputs.Children.Select(output => $"{output.Key}: {output.Value}").ShouldBe(
            [
                .. Outputs.Select(key => $"{key}: ${{{{ steps.affected.outputs.{key} }}}}"),
                "test-selection: ${{ steps.integration.outputs.test-selection }}",
                "integration-shards: ${{ steps.integration.outputs.integration-shards }}",
            ]);
        var permissions = (YamlMappingNode)CiWorkflow.Value(changes, "permissions")!;
        permissions.Children.Select(entry => $"{entry.Key}: {entry.Value}").ShouldBe(["contents: read", "pull-requests: read"]);
        CiWorkflow.Value(changes, "if").ShouldBeNull();
        var checkout = (YamlMappingNode)CiWorkflow.Value(ci.Steps("changes")[0], "with")!;
        checkout.Children.Select(entry => $"{entry.Key}: {entry.Value}").ShouldBe(["fetch-depth: 2", "persist-credentials: false"]);
        Step(ci, "affected").ToString().ShouldNotContain("token", Case.Insensitive);
    }

    /// <summary>
    /// What became of <c>changes</c>, the flags it gave, and what the other jobs then do. <c>skipped</c> passes a required
    /// check, so it may stand only beside a backend that passed for the right reason, or one that failed: also in a run
    /// cancelled after changes succeeded, where nothing here shows what GitHub would report for a backend it skipped.
    /// </summary>
    [Theory]
    [InlineData("success", "true", "true", "true", "tests", "runs", "runs")]
    [InlineData("success", "true", "false", "true", "tests", "skipped", "runs")]
    [InlineData("success", "false", "true", "true", "passes", "runs", "runs")]
    [InlineData("success", "false", "false", "false", "passes", "skipped", "skipped")]
    [InlineData("failure", "", "", "", "fails", "skipped", "skipped")]
    [InlineData("failure", "false", "false", "false", "fails", "skipped", "skipped")]
    [InlineData("cancelled", "", "", "", "fails", "skipped", "skipped")]
    [InlineData("cancelled", "false", "false", "false", "fails", "skipped", "skipped")]
    [InlineData("skipped", "", "", "", "fails", "skipped", "skipped")]
    [InlineData("success", "", "true", "true", "fails", "runs", "runs")]
    [InlineData("success", "false", "", "false", "fails", "skipped", "skipped")]
    [InlineData("success", "false", "false", "", "fails", "skipped", "skipped")]
    [InlineData("success", "false", "no", "false", "fails", "skipped", "skipped")]
    [InlineData("success", "***", "true", "true", "fails", "runs", "runs")]
    public void Backend_fails_unless_the_scope_was_computed_and_a_job_is_skipped_only_for_a_flag_that_is_false(
        string changes, string backend, string web, string e2e, string backendDoes, string frontendDoes, string e2eDoes)
    {
        foreach (var runCancelled in (bool[])[false, true])
        {
            var ci = CiWorkflow.Of(Profile);
            var context = new Dictionary<string, string>
            {
                ["needs.changes.result"] = changes,
                ["needs.changes.outputs.backend"] = backend,
                ["needs.changes.outputs.web"] = web,
                ["needs.changes.outputs.e2e"] = e2e,
                ["needs.changes.outputs.integration-shards"] = changes == "success" ? "[]" : "",
                ["needs.unit.result"] = "skipped",
                ["needs.integration.result"] = "skipped",
            };

            Does(ci, "backend", context, runCancelled).ShouldBe(backendDoes);
            Does(ci, "frontend", context, runCancelled).ShouldBe(runCancelled ? "skipped" : frontendDoes);
            Does(ci, "e2e", context, runCancelled).ShouldBe(runCancelled ? "skipped" : e2eDoes);
        }
    }

    /// <summary>
    /// Only main's script was reviewed, and CI does not run again when a pull request is given another base: one stacked
    /// on another branch would keep, on main, the checks it passed there.
    /// </summary>
    [Theory]
    [InlineData("main", "main", "partial")]
    [InlineData("trunk", "trunk", "partial")]
    [InlineData("agent/12", "main", "full")]
    [InlineData("main", "", "full")]
    [InlineData("", "main", "full")]
    [InlineData("", "", "full")]
    public void Only_a_pull_request_against_the_default_branch_is_scoped(string baseBranch, string defaultBranch, string scope)
    {
        using var project = projects.Of(Profile).PullRequest(project => project.Change(Module));

        var (exitCode, log, outputs) = Changes(project, "pull_request", "", baseBranch, defaultBranch);

        exitCode.ShouldBe(0, log);
        outputs["scope"].ShouldBe(scope, log);
    }

    [Theory]
    [InlineData("pull_request", "", "partial")]
    [InlineData("pull_request", "bug,ci:fuller,xci:full", "partial")]
    [InlineData("pull_request", "bug,ci:full", "full")]
    [InlineData("push", "", "full")]
    [InlineData("schedule", "", "full")]
    [InlineData("workflow_dispatch", "", "full")]
    [InlineData("merge_group", "", "full")]
    public void Only_a_pull_request_without_the_label_is_scoped(string trigger, string labels, string scope)
    {
        using var project = projects.Of(Profile).PullRequest(project => project.Change(Module));

        var (exitCode, log, outputs) = Changes(project, trigger, labels);

        exitCode.ShouldBe(0, log);
        outputs["scope"].ShouldBe(scope, log);
        outputs.Keys.ShouldBe(Outputs, log);
        outputs["web"].ShouldBe(scope == "full" ? "true" : "false", log);
    }

    [Fact]
    public void Labels_that_cannot_be_read_fail_the_job_instead_of_scoping_the_run()
    {
        using var project = projects.Of(Profile).PullRequest(project => project.Change(Module));

        var (exitCode, log, outputs) = Changes(project, "pull_request", labels: null);

        exitCode.ShouldNotBe(0, log);
        outputs.ShouldBeEmpty(log);
    }

    [Fact]
    public void The_base_branch_s_script_decides_so_a_pull_request_cannot_narrow_its_own_run()
    {
        using var project = projects.Of(Profile).PullRequest(project => project.Write(ScopedProject.Script, "echo scope=none\necho backend=false\n"));

        var (exitCode, log, outputs) = Changes(project, "pull_request", "");

        exitCode.ShouldBe(0, log);
        outputs["scope"].ShouldBe("full", log);
        outputs["backend"].ShouldBe("true", log);
    }

    /// <summary>What a computed scope rests on may be missing; the run is full then, never less.</summary>
    [Theory]
    [InlineData("the base has no script")]
    [InlineData("the base's script fails")]
    [InlineData("the base's script fails after it printed a scope")]
    [InlineData("HEAD is no merge")]
    [InlineData("the base was not fetched")]
    public void A_scope_that_cannot_be_computed_is_a_full_run(string what)
    {
        const string PrintsNothingToRun = "printf 'scope=none\\nbackend=false\\nweb=false\\ne2e=false\\n'\n";
        using var project = projects.Of(Profile);
        var working = File.ReadAllText(Path.Combine(project.Root, ScopedProject.Script));
        project.PullRequest(
            change =>
            {
                change.Change("docs/guide.md");
                change.Write(ScopedProject.Script, working);
            },
            onMain: main =>
            {
                switch (what)
                {
                    case "the base has no script":
                        main.Git("rm", "--quiet", ScopedProject.Script);
                        break;
                    case "the base's script fails":
                        main.Write(ScopedProject.Script, "exit 1\n");
                        break;
                    case "the base's script fails after it printed a scope":
                        main.Write(ScopedProject.Script, PrintsNothingToRun + "exit 1\n");
                        break;
                }
            });
        if (what == "HEAD is no merge")
        {
            project.Git("checkout", "--quiet", "change");
            project.Change("docs/second.md");
            project.Git("add", "--all");
            project.Git("commit", "--quiet", "--message", "second");
        }

        if (what == "the base was not fetched")
        {
            File.WriteAllText(Path.Combine(project.Root, ".git", "shallow"), project.Git("rev-parse", "HEAD"));
        }

        var (exitCode, log, outputs) = Changes(project, "pull_request", "");

        exitCode.ShouldBe(0, log);
        outputs["scope"].ShouldBe("full", log);
        outputs.Keys.ShouldBe(Outputs, log);
    }

    [Fact]
    public void Without_any_script_to_ask_the_job_fails()
    {
        using var project = projects.Of(Profile).PullRequest(project => project.Git("rm", "--quiet", ScopedProject.Script));

        var (exitCode, log, _) = Changes(project, "push", "");

        exitCode.ShouldNotBe(0, log);
    }

    private static string[] Overrides(string choice) => choice.Length == 0 ? [] : [choice];

    /// <summary>What GitHub makes of a job: skipped, runs, or for backend, which always runs, how it ends and whether it tests.</summary>
    private static string Does(CiWorkflow ci, string job, Dictionary<string, string> context, bool runCancelled)
    {
        var succeeded = context["needs.changes.result"] == "success";
        if (!CiExpression.Runs(CiWorkflow.Scalar(ci.Job(job), "if"), context, succeeded, runCancelled))
        {
            return "skipped";
        }

        if (job != "backend")
        {
            return "runs";
        }

        var steps = ci.Steps(job);
        var (exitCode, _) = CiWorkflow.Run(steps[0], Path.GetTempPath(), context, new Dictionary<string, string>());
        if (exitCode != 0)
        {
            return "fails";
        }

        // With one job for all tests, every step but the ones for the shards' reports.
        var expected = steps.Skip(1).Count(step => !CiWorkflow.Scalar(step, "if")!.EndsWith(Sharded, StringComparison.Ordinal));
        var running = steps.Skip(1).Count(step => CiExpression.Runs(CiWorkflow.Scalar(step, "if"), context, succeeded: true, cancelled: false));
        return running == 0 ? "passes" : running == expected ? "tests" : $"runs {running} of {expected} steps";
    }

    private static YamlMappingNode Step(CiWorkflow ci, string id) =>
        ci.Steps("changes").Where(step => CiWorkflow.Scalar(step, "id") == id).ShouldHaveSingleItem();

    /// <summary>
    /// Runs the scripts of the changes job's steps in the checkout, in order, for a trigger and the labels GitHub's API
    /// answers with (null: it answers with an error), and reads the job's outputs.
    /// </summary>
    private static (int ExitCode, string Log, IReadOnlyDictionary<string, string> Outputs) Changes(ScopedProject project, string trigger, string? labels, string baseBranch = "main", string defaultBranch = "main")
    {
        var ci = new CiWorkflow(File.ReadAllText(Path.Combine(project.Root, CiWorkflow.File)));
        var temp = Directory.CreateTempSubdirectory("fabric-changes-");
        try
        {
            var bin = temp.CreateSubdirectory("bin").FullName;
            var gh = Path.Combine(bin, "gh");
            var pullRequest = new { labels = (labels ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(name => new { name }) };
            File.WriteAllText(gh, labels is null
                ? "#!/usr/bin/env bash\necho 'gh: HTTP 503' >&2\nexit 1\n"
                : $"""
                #!/usr/bin/env bash
                [ "$1" = api ] && [ "$2" = repos/acme/shop/pulls/7 ] && [ "$3" = --jq ] || exit 2
                jq -r "$4" <<'JSON'
                {System.Text.Json.JsonSerializer.Serialize(pullRequest)}
                JSON

                """);
            Shell.Run(bin, "chmod", "+x", gh).ExitCode.ShouldBe(0);
            var context = new Dictionary<string, string>
            {
                ["github.event_name"] = trigger,
                ["github.repository"] = "acme/shop",
                ["github.token"] = "token",
                ["github.base_ref"] = trigger == "pull_request" ? baseBranch : "",
                ["github.event.repository.default_branch"] = defaultBranch,
                ["github.event.pull_request.number"] = trigger == "pull_request" ? "7" : "",
            };

            var log = "";
            foreach (var step in ci.Steps("changes").Where(step => CiWorkflow.Scalar(step, "run") is not null))
            {
                if (!CiExpression.Runs(CiWorkflow.Scalar(step, "if"), context, succeeded: true, cancelled: false))
                {
                    continue;
                }

                var id = CiWorkflow.Scalar(step, "id")!;
                var output = Path.Combine(temp.FullName, $"{id}.output");
                File.WriteAllText(output, "");
                var environment = new Dictionary<string, string>
                {
                    ["PATH"] = $"{bin}:{System.Environment.GetEnvironmentVariable("PATH")}",
                    ["RUNNER_TEMP"] = temp.FullName,
                    ["GITHUB_OUTPUT"] = output,
                };
                var (exitCode, text) = CiWorkflow.Run(step, project.Root, context, environment);
                log += $"--- {id}: exit {exitCode}\n{text}";
                if (exitCode != 0)
                {
                    return (exitCode, log, new Dictionary<string, string>());
                }

                foreach (var line in File.ReadAllLines(output))
                {
                    context[$"steps.{id}.outputs.{line.Split('=', 2)[0]}"] = line.Split('=', 2)[1];
                }
            }

            const string Prefix = "steps.affected.outputs.";
            return (0, log, context.Where(entry => entry.Key.StartsWith(Prefix, StringComparison.Ordinal))
                .ToDictionary(entry => entry.Key[Prefix.Length..], entry => entry.Value));
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }
}
