namespace Fabric.Packs.Tests;

/// <summary>
/// The pack record says which packs each test class used (#987, rule 5); it holds only for the state of the repository
/// it was recorded from. build/test-inputs.sh prints the fingerprint of everything that can change which packs a class
/// uses: every tracked file but documentation, the Markdown files at the root and the option packs, whose changes the
/// record itself answers. Each case commits one change in a repository of its own.
/// </summary>
public sealed class TestInputsTests : IDisposable
{
    private static readonly string Script = Path.Combine(Repository.Root, "build", "test-inputs.sh");

    private readonly string work = Directory.CreateTempSubdirectory("fabric-inputs-").FullName;
    private readonly string repository;

    public TestInputsTests()
    {
        repository = Directory.CreateDirectory(Path.Combine(work, "repository")).FullName;
        Git("init", "--quiet");
        foreach (var path in (string[])["docs/x", "README.md", "packs/backend/x/t", "packs/backend/x/pack.yaml", "src/x", "src/notes.md", "packs/base/core/t", "tests/a", "build/x"])
        {
            Write(path, "first\n");
        }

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
    public void The_fingerprint_is_a_SHA_256_and_the_same_for_the_same_tree()
    {
        var first = Inputs();
        var second = Inputs();

        first.ShouldMatch("^[0-9a-f]{64}$");
        second.ShouldBe(first);
    }

    [Theory]
    [InlineData("docs/x")]
    [InlineData("README.md")]
    [InlineData("packs/backend/x/t")]
    [InlineData("packs/backend/x/pack.yaml")]
    public void A_commit_that_changes_only_what_the_record_answers_or_no_test_reads_keeps_the_fingerprint(string path)
    {
        var before = Inputs();
        Write(path, "second\n");
        Commit();

        Inputs().ShouldBe(before, $"{path} changed");
    }

    [Theory]
    [InlineData("src/x")]
    [InlineData("src/notes.md")]
    [InlineData("packs/base/core/t")]
    [InlineData("tests/a")]
    [InlineData("build/x")]
    public void A_commit_that_changes_anything_else_changes_the_fingerprint(string path)
    {
        var before = Inputs();
        Write(path, "second\n");
        Commit();

        Inputs().ShouldNotBe(before, $"{path} changed");
    }

    [Fact]
    public void A_new_file_outside_documentation_and_the_option_packs_changes_the_fingerprint()
    {
        var before = Inputs();
        Write("docs/new", "second\n");
        Write("packs/frontend/y/t", "second\n");
        Commit();
        var beside = Inputs();
        Write("catalog/catalog.yaml", "second\n");
        Commit();

        beside.ShouldBe(before);
        Inputs().ShouldNotBe(before);
    }

    [Fact]
    public void The_fingerprint_of_another_commit_is_asked_for_by_name()
    {
        var before = Inputs();
        Write("src/x", "second\n");
        Commit();

        Inputs("HEAD^1").ShouldBe(before);
        Inputs("HEAD").ShouldBe(Inputs());
        Inputs("HEAD").ShouldNotBe(before);
    }

    [Fact]
    public void Outside_a_git_repository_the_script_is_refused()
    {
        var outside = Directory.CreateDirectory(Path.Combine(work, "outside")).FullName;

        var (exitCode, output) = Shell.Run(outside, new Dictionary<string, string> { ["GIT_CEILING_DIRECTORIES"] = work }, "bash", Script);

        exitCode.ShouldBe(2, output);
    }

    private string Inputs(params string[] arguments)
    {
        var stderr = Path.Combine(work, "stderr.txt");
        var (exitCode, output) = Shell.Run(repository, "bash", ["-c", "\"$0\" \"${@:2}\" 2> \"$1\"", Script, stderr, .. arguments]);
        exitCode.ShouldBe(0, File.Exists(stderr) ? File.ReadAllText(stderr) : output);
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
        Git("-c", "user.name=test", "-c", "user.email=test@example.invalid", "-c", "commit.gpgsign=false", "commit", "--quiet", "--message", "change");
    }

    private void Git(params string[] arguments)
    {
        var (exitCode, output) = Shell.Run(repository, "git", arguments);
        exitCode.ShouldBe(0, output);
    }
}
