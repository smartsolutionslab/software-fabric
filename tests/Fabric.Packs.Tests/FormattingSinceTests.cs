namespace Fabric.Packs.Tests;

/// <summary>
/// What the generated CI checks on a pull request (#981): the whitespace of the C# files it changed, with
/// <c>format.sh --since</c>, and everything where the change decides the format of files it does not touch.
/// </summary>
public sealed class FormattingSinceTests
{
    private const string Domain = "src/Modules/Billing/Billing.Domain";

    private const string Script = ".github/scripts/format.sh";

    [Fact]
    public void A_whitespace_violation_in_a_changed_file_fails_and_an_unchanged_one_is_not_read()
    {
        using var project = CommittedProject();
        project.Write($"{Domain}/Changed file.cs", Unformatted("Changed"));
        project.Write("tests/Modules/Billing.Tests/ChangedTests.cs", Unformatted("ChangedTests"));
        project.Commit("a change");

        var (exitCode, output) = CheckSince(project, "HEAD^1");

        exitCode.ShouldNotBe(0, output);
        output.ShouldContain("Changed file.cs(", Case.Sensitive, output);
        output.ShouldContain("ChangedTests.cs(", Case.Sensitive, output);
        output.ShouldNotContain("Unchanged.cs", Case.Sensitive, output);
    }

    [Fact]
    public void Formatted_deleted_and_generated_files_and_a_change_without_code_pass()
    {
        using var project = CommittedProject();
        project.Write($"{Domain}/Deleted.cs", Unformatted("Deleted"));
        project.Commit("a file to delete");
        File.Delete(Path.Combine(project.ProjectDirectory, Domain, "Deleted.cs"));
        project.Write($"{Domain}/Formatted.cs", Formatted("Formatted"));
        project.Write("src/Modules/Billing/Billing.Infrastructure/Migrations/20990101000000_Unformatted.cs", Unformatted("Migration"));
        project.Commit("a change");

        var (exitCode, output) = CheckSince(project, "HEAD^1");

        exitCode.ShouldBe(0, output);

        project.Write("docs/notes.md", "A note.\n");
        project.Commit("a note");

        var (noteExitCode, noteOutput) = CheckSince(project, "HEAD^1");

        noteExitCode.ShouldBe(0, noteOutput);
        noteOutput.ShouldContain("no C# file under src/ or tests/ changed");
    }

    [Fact]
    public void A_change_that_decides_the_format_of_every_file_checks_every_file()
    {
        using var project = CommittedProject();
        var editorConfig = Path.Combine(project.ProjectDirectory, ".editorconfig");
        File.AppendAllText(editorConfig, "\n# A comment.\n");
        project.Commit("another format");

        var (exitCode, output) = CheckSince(project, "HEAD^1");

        exitCode.ShouldNotBe(0, output);
        output.ShouldContain("Unchanged.cs(", Case.Sensitive, output);
    }

    [Fact]
    public void A_ref_that_is_missing_or_unknown_fails_instead_of_checking_nothing()
    {
        using var project = CommittedProject();

        var (unknownExitCode, unknownOutput) = CheckSince(project, "origin/nowhere");
        var (emptyExitCode, emptyOutput) = Shell.Run(project.ProjectDirectory, "bash", Script, "--verify-no-changes", "--since");

        unknownExitCode.ShouldBe(2, unknownOutput);
        unknownOutput.ShouldContain("origin/nowhere and HEAD have no common commit here");
        emptyExitCode.ShouldBe(2, emptyOutput);
        emptyOutput.ShouldContain("--since needs a git ref");
    }

    /// <summary>
    /// The step as CI runs it: on a pull request against the first parent of the merge commit it checked out, which takes
    /// two commits of history, and on any other event against nothing, so every file is checked.
    /// </summary>
    [Fact]
    public void The_generated_CI_checks_a_pull_requests_changed_files_and_everything_elsewhere()
    {
        using var project = CommittedProject();
        var ci = File.ReadAllText(Path.Combine(project.ProjectDirectory, ".github", "workflows", "ci.yml"));
        var backend = ci[ci.IndexOf("\n  backend:\n", StringComparison.Ordinal)..ci.IndexOf("\n  frontend:\n", StringComparison.Ordinal)];
        backend.ShouldContain("fetch-depth: 2");
        backend.ShouldContain("SINCE: ${{ github.event_name == 'pull_request' && 'HEAD^1' || '' }}");
        project.Write($"{Domain}/Formatted.cs", Formatted("Formatted"));
        project.Commit("a change");

        var (pullRequestExitCode, pullRequestOutput) = FormattingTests.RunFormatCheck(
            project,
            new Dictionary<string, string> { ["SINCE"] = "HEAD^1" });
        var (pushExitCode, pushOutput) = FormattingTests.RunFormatCheck(
            project,
            new Dictionary<string, string> { ["SINCE"] = "" });

        pullRequestExitCode.ShouldBe(0, pullRequestOutput);
        pushExitCode.ShouldNotBe(0, pushOutput);
        pushOutput.ShouldContain("Unchanged.cs(", Case.Sensitive, pushOutput);
    }

    /// <summary>A committed project with one module, whose Unchanged.cs breaks the whitespace rules.</summary>
    private static GeneratedProject CommittedProject()
    {
        var project = new GeneratedProject("lean-crud");
        project.AddModule("billing");
        project.Write($"{Domain}/Unchanged.cs", Unformatted("Unchanged"));
        project.Commit("the project");

        return project;
    }

    private static (int ExitCode, string Output) CheckSince(GeneratedProject project, string since) =>
        Shell.Run(project.ProjectDirectory, "bash", Script, "--verify-no-changes", "--since", since);

    private static string Unformatted(string type) =>
        $"namespace Shop.Modules.Billing;\n\npublic static class {type}\n{{\n        public const int Answer = 42;\n}}\n";

    private static string Formatted(string type) =>
        $"namespace Shop.Modules.Billing;\n\npublic static class {type}\n{{\n    public const int Answer = 42;\n}}\n";
}
