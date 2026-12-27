using System.Diagnostics;

namespace Fabric.Packs.Tests;

/// <summary>
/// A generated project as CI checks out a pull request of it: a git repository whose <c>main</c> is the project as
/// generated, and HEAD the merge of a branch into it, whose first parent is the base branch. Git runs without the
/// developer's configuration, so hooks, signing or colours cannot change what it prints.
/// </summary>
internal sealed class ScopedProject : IDisposable
{
    public const string Script = ".github/scripts/affected.sh";

    private static readonly Dictionary<string, string> Environment = new()
    {
        ["GIT_CONFIG_GLOBAL"] = "/dev/null",
        ["GIT_CONFIG_NOSYSTEM"] = "1",
        ["GIT_AUTHOR_NAME"] = "fabric",
        ["GIT_AUTHOR_EMAIL"] = "fabric@example.com",
        ["GIT_COMMITTER_NAME"] = "fabric",
        ["GIT_COMMITTER_EMAIL"] = "fabric@example.com",
    };

    private readonly string work = Directory.CreateTempSubdirectory("fabric-scope-").FullName;

    /// <param name="origin">The generated project's repository, or a directory that is none yet.</param>
    public ScopedProject(string origin)
    {
        Root = Path.Combine(work, "project");
        if (!Directory.Exists(Path.Combine(origin, ".git")))
        {
            GitIn(origin, "init", "--quiet", "--initial-branch", "main");
            GitIn(origin, "add", "--all");
            GitIn(origin, "commit", "--quiet", "--message", "the project as generated");
        }

        GitIn(work, "clone", "--quiet", origin, Root);
    }

    public string Root { get; }

    /// <summary>
    /// Merges a pull request: <paramref name="onMain"/> is on main already, <paramref name="change"/> is the pull
    /// request's, and <paramref name="meanwhile"/> what main gained after it was opened.
    /// </summary>
    public ScopedProject PullRequest(Action<ScopedProject> change, Action<ScopedProject>? onMain = null, Action<ScopedProject>? meanwhile = null)
    {
        Commit("before", onMain);
        Git("checkout", "--quiet", "-b", "change");
        Commit("change", change);
        Git("checkout", "--quiet", "main");
        Commit("meanwhile", meanwhile);
        Git("checkout", "--quiet", "--detach");
        Git("merge", "--quiet", "--no-ff", "--message", "merge", "change");
        return this;
    }

    /// <summary>Appends a line to each file, or adds it.</summary>
    public void Change(params string[] paths)
    {
        foreach (var path in paths)
        {
            Write(path, (File.Exists(Path.Combine(Root, path)) ? File.ReadAllText(Path.Combine(Root, path)) : "") + "changed\n");
        }
    }

    public void Write(string path, string content)
    {
        var file = Path.Combine(Root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, content);
    }

    public string Git(params string[] arguments) => GitIn(Root, arguments);

    /// <summary>Runs the project's affected.sh in it.</summary>
    public ScopeRun Affected(params string[] arguments) => Run(Root, "bash", [Script, .. arguments]);

    public void Dispose()
    {
        // Git's object files are read-only. Links are not followed: a test's link may lead round in a circle or out of here.
        var own = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = false, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var file in Directory.EnumerateFiles(work, "*", own))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(work, recursive: true);
    }

    private void Commit(string message, Action<ScopedProject>? change)
    {
        change?.Invoke(this);
        Git("add", "--all");
        Git("commit", "--quiet", "--allow-empty", "--message", message);
    }

    private static string GitIn(string directory, params string[] arguments)
    {
        var run = Run(directory, "git", arguments);
        run.ExitCode.ShouldBe(0, $"git {string.Join(' ', arguments)}: {run}");
        return run.Output;
    }

    private static ScopeRun Run(string directory, string command, params string[] arguments)
    {
        var start = new ProcessStartInfo(command) { WorkingDirectory = directory, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        foreach (var (key, value) in Environment)
        {
            start.Environment[key] = value;
        }

        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return new ScopeRun(process.ExitCode, output, error.Result);
    }
}
