using YamlDotNet.RepresentationModel;

namespace Fabric.Packs.Tests;

/// <summary>
/// What release.yml does before it publishes can be run without a tag (#1111): both it and release-rehearsal.yml, which a
/// person starts before pushing one, run build/release-check.sh, so a test that fails only under the release's version
/// fails the rehearsal and not the release. The script runs here against a stand-in for <c>dotnet</c> that records its
/// calls; the real build and pack are the rehearsal's.
/// </summary>
public sealed class ReleaseRehearsalTests : IDisposable
{
    private const string Script = "build/release-check.sh";

    private const string Build = "build Fabric.slnx -c Release -p:VersionSuffix=";

    private const string CoreTests = "test --project tests/Fabric.Core.Tests/Fabric.Core.Tests.csproj -c Release --no-build";

    private const string CliTests = "test --project tests/Fabric.Cli.Tests/Fabric.Cli.Tests.csproj -c Release --no-build";

    private readonly string root = Directory.CreateTempSubdirectory("release-rehearsal-test-").FullName;

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Fact]
    public void Without_a_tag_it_builds_tests_and_packs_the_version_the_next_tag_names()
    {
        var (exitCode, output, calls) = Check(failing: "pack ");

        exitCode.ShouldNotBe(0, output);
        calls.Where(call => !call.StartsWith("msbuild ", StringComparison.Ordinal) && !call.StartsWith("pack ", StringComparison.Ordinal))
            .ShouldBe([Build, CoreTests, CliTests], output);
        calls[^1].ShouldStartWith("pack ", Case.Sensitive, output);
        calls[^1].ShouldEndWith("-p:VersionSuffix=", Case.Sensitive, output);
    }

    [Theory]
    [InlineData(Build)]
    [InlineData(CoreTests)]
    [InlineData(CliTests)]
    public void A_build_or_test_that_fails_under_the_release_s_version_fails_it_before_anything_is_packed(string failing)
    {
        var (exitCode, output, calls) = Check(failing);

        exitCode.ShouldNotBe(0, output);
        calls.LastOrDefault().ShouldBe(failing, output);
    }

    [Fact]
    public void A_tag_that_does_not_name_the_version_fails_it_before_anything_is_packed()
    {
        var (exitCode, output, calls) = Check(failing: "pack ", "v0.0.0");

        exitCode.ShouldNotBe(0, output);
        output.ShouldContain("the tag v0.0.0 does not name the version this commit releases, 9.9.9; tag it v9.9.9.", Case.Sensitive, output);
        calls.ShouldNotContain(call => call.StartsWith("pack ", StringComparison.Ordinal), output);
    }

    [Fact]
    public void The_rehearsal_is_started_by_hand_and_may_only_read_the_repository()
    {
        var workflow = Workflow("release-rehearsal.yml");

        ((YamlMappingNode)workflow["on"]).Children.Keys.Select(key => key.ToString()).ShouldBe(["workflow_dispatch"]);
        ((YamlMappingNode)workflow["permissions"]).Children.Select(entry => $"{entry.Key}: {entry.Value}").ShouldBe(["contents: read"]);
        Job(workflow, "rehearsal").Children.Keys.Select(key => key.ToString())
            .ShouldBe(["runs-on", "env", "steps"], "the job takes the workflow's permissions, and no more.");
        var text = File.ReadAllText(WorkflowPath("release-rehearsal.yml"));
        text.ShouldNotContain("secrets");
        text.ShouldNotContain("github.token");
    }

    [Fact]
    public void The_rehearsal_s_steps_are_the_release_s_up_to_the_push()
    {
        var release = Job(Workflow("release.yml"), "release");
        var rehearsal = Job(Workflow("release-rehearsal.yml"), "rehearsal");

        Steps(release)[^1].ShouldContain("dotnet nuget push ");
        Steps(rehearsal).ShouldBe([.. Steps(release)[..^1].Select(step => step.Replace(" \"$GITHUB_REF_NAME\"", "", StringComparison.Ordinal))]);
        Steps(rehearsal)[^1].ShouldBe($"run: {Script} \"$RUNNER_TEMP/feed\"");
        rehearsal["runs-on"].ToString().ShouldBe(release["runs-on"].ToString());
        Entries((YamlMappingNode)rehearsal["env"]).ShouldBe(Entries((YamlMappingNode)release["env"]));
    }

    /// <summary>Runs the script with a <c>dotnet</c> that builds version 9.9.9 and fails the call that starts with <paramref name="failing"/>.</summary>
    private (int ExitCode, string Output, string[] Calls) Check(string failing, params string[] tag)
    {
        var calls = Path.Combine(root, "calls");
        var dotnet = Path.Combine(root, "bin", "dotnet");
        Directory.CreateDirectory(Path.GetDirectoryName(dotnet)!);
        File.WriteAllText(dotnet, $"""
            #!/usr/bin/env bash
            echo "$*" >> "{calls}"
            case "$*" in
              "{failing}"*) exit 1 ;;
              msbuild*) echo 9.9.9 ;;
            esac
            """);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(dotnet, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var (exitCode, output) = Shell.Run(
            Repository.Root,
            new Dictionary<string, string> { ["PATH"] = $"{Path.GetDirectoryName(dotnet)}:{Environment.GetEnvironmentVariable("PATH")}" },
            "bash",
            [Script, Path.Combine(root, "feed"), .. tag]);
        return (exitCode, output, File.Exists(calls) ? File.ReadAllLines(calls) : []);
    }

    private static string WorkflowPath(string name) => Path.Combine(Repository.Root, ".github", "workflows", name);

    private static YamlMappingNode Workflow(string name)
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(File.ReadAllText(WorkflowPath(name))));
        return (YamlMappingNode)stream.Documents[0].RootNode;
    }

    private static YamlMappingNode Job(YamlMappingNode workflow, string name) => (YamlMappingNode)((YamlMappingNode)workflow["jobs"])[name];

    private static List<string> Steps(YamlMappingNode job) =>
        [.. ((YamlSequenceNode)job["steps"]).Children.Cast<YamlMappingNode>().Select(step => string.Join('\n', Entries(step)))];

    private static List<string> Entries(YamlMappingNode node) =>
        [.. node.Children.Select(entry => $"{entry.Key}: {(entry.Value is YamlMappingNode nested ? string.Join(", ", Entries(nested)) : entry.Value.ToString())}")];
}
