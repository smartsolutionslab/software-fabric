namespace Fabric.Packs.Tests;

/// <summary>
/// A run's result is kept for a later run of the same diff (#987, rule 4). build/diff-fingerprint.sh prints the
/// fingerprint of a pull request's own diff: its head against the commit it shares with the base, so merging the base
/// into the branch without touching the branch's changes leaves it as it was, and any change of the branch, a rename
/// and a binary file's content among them, gives another. Each case builds a repository of its own.
/// </summary>
public sealed class DiffFingerprintTests : IDisposable
{
    private static readonly string Script = Path.Combine(Repository.Root, "build", "diff-fingerprint.sh");

    private readonly string work = Directory.CreateTempSubdirectory("fabric-fingerprint-").FullName;
    private readonly string repository;

    public DiffFingerprintTests()
    {
        repository = Directory.CreateDirectory(Path.Combine(work, "repository")).FullName;
        Git("init", "--quiet", "--initial-branch", "main");
        Write("src/a", "first\n");
        Write("src/b", "first\n");
        File.WriteAllBytes(Path.Combine(repository, "logo.bin"), [0, 1, 2, 0, 255, 254]);
        Commit();
        Git("checkout", "--quiet", "-b", "feature");
        Write("src/a", "second\n");
        Commit();
    }

    public void Dispose()
    {
        // Git's object files are read-only.
        foreach (var file in Directory.EnumerateFiles(work, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(work, recursive: true);
    }

    [Fact]
    public void The_fingerprint_is_the_SHA_256_of_the_head_s_diff_against_the_commit_it_shares_with_the_base()
    {
        Git("mv", "src/b", "src/c");
        File.WriteAllBytes(Path.Combine(repository, "logo.bin"), [0, 1, 2, 0, 9, 9, 9]);
        Commit();
        AdvanceMain();

        var (exitCode, expected) = Shell.Run(
            repository,
            "bash",
            "-c",
            "set -o pipefail; git diff --no-color --no-ext-diff --no-renames --full-index --binary \"$(git merge-base main feature)\" feature | sha256sum | cut -d ' ' -f 1");

        exitCode.ShouldBe(0, expected);
        expected.Trim().ShouldMatch("^[0-9a-f]{64}$");
        Fingerprint("main", "feature").ShouldBe(expected.Trim());
    }

    [Fact]
    public void Merging_the_base_into_the_head_without_touching_its_changes_keeps_the_fingerprint()
    {
        var before = Fingerprint("main", "feature");
        AdvanceMain();
        var behind = Fingerprint("main", "feature");
        Git("merge", "--quiet", "--no-edit", "main");

        Fingerprint("main", "feature").ShouldBe(before, "the pull request's own diff is as it was.");
        behind.ShouldBe(before, "the base moving on alone changes nothing of the pull request's diff either.");
        Fingerprint("main", "feature^1").ShouldBe(before);
    }

    [Fact]
    public void A_further_change_of_the_head_changes_the_fingerprint()
    {
        var before = Fingerprint("main", "feature");
        Write("src/b", "second\n");
        Commit();

        Fingerprint("main", "feature").ShouldNotBe(before);
        Fingerprint("main", "feature^1").ShouldBe(before);
    }

    [Fact]
    public void A_rename_changes_the_fingerprint_and_so_does_where_the_file_went()
    {
        var before = Fingerprint("main", "feature");
        Git("mv", "src/b", "src/c");
        Commit();
        var renamed = Fingerprint("main", "feature");
        Git("mv", "src/c", "src/d");
        Commit();

        renamed.ShouldNotBe(before);
        Fingerprint("main", "feature").ShouldNotBe(renamed);
    }

    [Fact]
    public void A_binary_file_s_content_changes_the_fingerprint()
    {
        var before = Fingerprint("main", "feature");
        File.WriteAllBytes(Path.Combine(repository, "logo.bin"), [0, 1, 2, 0, 9, 9, 9]);
        Commit();
        var changed = Fingerprint("main", "feature");
        File.WriteAllBytes(Path.Combine(repository, "logo.bin"), [0, 1, 2, 0, 9, 9, 8]);
        Commit();

        changed.ShouldNotBe(before);
        Fingerprint("main", "feature").ShouldNotBe(changed);
    }

    [Theory]
    [InlineData("main", "0123456789abcdef0123456789abcdef01234567")]
    [InlineData("0123456789abcdef0123456789abcdef01234567", "feature")]
    [InlineData("main", "no-such-branch")]
    public void A_commit_that_is_not_in_the_repository_is_refused(string @base, string head)
    {
        var (exitCode, output) = Shell.Run(repository, "bash", Script, @base, head);

        exitCode.ShouldBe(2, output);
        output.Split('\n').ShouldNotContain(line => line.Length == 64, "no fingerprint is printed for a diff that cannot be made.");
    }

    [Fact]
    public void Commits_that_share_no_ancestor_are_refused()
    {
        Git("checkout", "--quiet", "--orphan", "island");
        Write("src/a", "elsewhere\n");
        Commit();

        var (exitCode, output) = Shell.Run(repository, "bash", Script, "main", "island");

        exitCode.ShouldBe(2, output);
    }

    private string Fingerprint(string @base, string head)
    {
        var stderr = Path.Combine(work, "stderr.txt");
        var (exitCode, output) = Shell.Run(repository, "bash", "-c", "\"$0\" \"$2\" \"$3\" 2> \"$1\"", Script, stderr, @base, head);
        exitCode.ShouldBe(0, File.Exists(stderr) ? File.ReadAllText(stderr) : output);
        output.Trim().ShouldMatch("^[0-9a-f]{64}$");
        return output.Trim();
    }

    /// <summary>The base branch moves on in a file the feature branch does not touch; the feature branch is checked out again.</summary>
    private void AdvanceMain()
    {
        Git("checkout", "--quiet", "main");
        Write("docs/m", "on main\n");
        Commit();
        Git("checkout", "--quiet", "feature");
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
