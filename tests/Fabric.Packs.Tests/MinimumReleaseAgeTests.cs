using Fabric.Core.Generation;
using YamlDotNet.RepresentationModel;

namespace Fabric.Packs.Tests;

/// <summary>
/// Every generated pnpm workspace installs only releases at least a day old (#876): <c>web/pnpm-workspace.yaml</c> sets
/// <c>minimumReleaseAge: 1440</c> with a comment saying why, a CI step fails when it is missing, and the agent rules take
/// a security fix sooner through <c>minimumReleaseAgeExclude</c>, never by removing the setting. Brand-new npm releases
/// the registry did not yet serve broke CI six times in three days (ERR_PNPM_NO_MATCHING_VERSION, ERR_PNPM_FETCH_404).
/// </summary>
public sealed class MinimumReleaseAgeTests
{
    private const string Dimension = "frontend.workspace";

    private const string WorkspaceFile = "web/pnpm-workspace.yaml";

    private const string Step = "The workspace installs only releases a day old";

    private const string ExclusionStep = "The workspace excludes only exact versions from the release age";

    /// <summary>The packages each profile's workspace lists today; a profile not named here lists only the app.</summary>
    private static readonly Dictionary<string, string[]> Packages = new(StringComparer.Ordinal)
    {
        ["industrial-event-driven-mfe"] = ["app", "modules/*", "packages/tokens", "packages/ui"],
    };

    public static TheoryData<string> Workspaces => [.. Repository.Catalog.Dimensions[Dimension].Options.Keys];

    public static TheoryData<string> Profiles => [.. Repository.Catalog.Profiles.Keys];

    [Fact]
    public void Every_workspace_option_of_the_catalog_writes_web_pnpm_workspace_yaml()
    {
        var options = Repository.Catalog.Dimensions[Dimension].Options.Keys.ToList();
        options.ShouldNotBeEmpty();

        var missing = options
            .Where(option => !Repository.Packs.Packs.TryGetValue($"{Dimension}.{option}", out var pack)
                || !pack.Files.Any(file => file.Target == WorkspaceFile))
            .ToList();

        missing.ShouldBeEmpty($"every {Dimension} pack writes {WorkspaceFile}");
    }

    [Theory]
    [MemberData(nameof(Workspaces))]
    public void Every_workspace_option_sets_a_minimum_release_age_of_a_day_with_the_reason(string workspace)
    {
        var content = Files("saas-standard-react", $"{Dimension}={workspace}")[WorkspaceFile];
        var root = Root(content);

        Scalar(root, "minimumReleaseAge").ShouldBe("1440", $"{WorkspaceFile} of {workspace}:\n{content}");
        PackageList(root).ShouldContain("app", $"{WorkspaceFile} of {workspace}:\n{content}");

        var lines = content.ReplaceLineEndings("\n").Split('\n');
        var setting = Array.FindIndex(lines, line => line.StartsWith("minimumReleaseAge:", StringComparison.Ordinal));
        setting.ShouldBeGreaterThan(0, $"{WorkspaceFile} of {workspace} has a line above minimumReleaseAge:\n{content}");
        lines[setting - 1].ShouldStartWith("#", customMessage: $"the line directly above minimumReleaseAge is a comment saying why:\n{content}");

        var start = setting;
        while (start > 0 && lines[start - 1].StartsWith('#'))
        {
            start--;
        }

        string.Join('\n', lines[start..setting]).ShouldContain("minimumReleaseAgeExclude", Case.Sensitive, $"the comment names the way to take a fix sooner:\n{content}");
    }

    [Theory]
    [MemberData(nameof(Profiles))]
    public void Every_profile_installs_only_releases_a_day_old(string profile)
    {
        var content = Files(profile)[WorkspaceFile];
        var root = Root(content);

        Scalar(root, "minimumReleaseAge").ShouldBe("1440", $"{WorkspaceFile} of {profile}:\n{content}");
        PackageList(root).ShouldBe(Packages.GetValueOrDefault(profile, ["app"]), ignoreOrder: false, customMessage: $"{WorkspaceFile} of {profile} lists the packages it listed before:\n{content}");
    }

    /// <summary>What a developer's pnpm sees: the generated workspace's setting, without installing anything.</summary>
    [Fact]
    public void Pnpm_reads_the_minimum_release_age_of_the_generated_workspace()
    {
        using var project = new GeneratedProject("saas-standard-react");
        var web = Path.Combine(project.ProjectDirectory, "web");

        var (exitCode, output) = Shell.Run(web, "pnpm", "config", "get", "minimumReleaseAge");

        exitCode.ShouldBe(0, $"pnpm config get minimumReleaseAge:\n{output}");
        output.Trim().ShouldBe("1440", $"pnpm config get minimumReleaseAge in web/:\n{output}");
    }

    /// <summary>The gate: the generated CI step passes on the generated workspace and fails once the setting is removed.</summary>
    [Fact]
    public void The_ci_gate_fails_when_the_workspace_sets_no_minimum_release_age()
    {
        using var project = new GeneratedProject("saas-standard-react");
        var (script, workingDirectory) = CiStep(project.ProjectDirectory, Step);

        var (passingExitCode, passingOutput) = Shell.Run(workingDirectory, "bash", "--noprofile", "--norc", "-eo", "pipefail", "-c", script);
        passingExitCode.ShouldBe(0, $"\"{Step}\" on the generated workspace:\n{passingOutput}");

        var path = Path.Combine(project.ProjectDirectory, "web", "pnpm-workspace.yaml");
        var without = File.ReadAllLines(path).Where(line => !line.StartsWith("minimumReleaseAge:", StringComparison.Ordinal));
        File.WriteAllText(path, string.Join('\n', without) + "\n");

        var (failingExitCode, failingOutput) = Shell.Run(workingDirectory, "bash", "--noprofile", "--norc", "-eo", "pipefail", "-c", script);
        failingExitCode.ShouldNotBe(0, $"\"{Step}\" without minimumReleaseAge:\n{failingOutput}");
        failingOutput.ShouldContain("sets no minimumReleaseAge", customMessage: failingOutput);
    }

    /// <summary>The gate holds the floor, not only the key: a value below a day fails as a missing one does.</summary>
    [Theory]
    [InlineData("1")]
    [InlineData("1439")]
    [InlineData("0")]
    public void The_ci_gate_fails_when_the_workspace_lowers_the_minimum_release_age(string lowered)
    {
        using var project = new GeneratedProject("saas-standard-react");
        var (script, workingDirectory) = CiStep(project.ProjectDirectory, Step);

        var path = Path.Combine(project.ProjectDirectory, "web", "pnpm-workspace.yaml");
        var lowering = File.ReadAllLines(path).Select(line => line.StartsWith("minimumReleaseAge:", StringComparison.Ordinal) ? $"minimumReleaseAge: {lowered}" : line);
        File.WriteAllText(path, string.Join('\n', lowering) + "\n");

        var (exitCode, output) = Shell.Run(workingDirectory, "bash", "--noprofile", "--norc", "-eo", "pipefail", "-c", script);
        exitCode.ShouldNotBe(0, $"\"{Step}\" with minimumReleaseAge: {lowered}:\n{output}");
        output.ShouldContain("sets no minimumReleaseAge", customMessage: output);
    }

    /// <summary>An unquoted scoped name (<c>- @scope/name@1.2.3</c>) is not valid YAML, so the example quotes the entry.</summary>
    [Theory]
    [MemberData(nameof(Workspaces))]
    public void The_exclude_example_quotes_the_entry_so_a_scoped_package_parses(string workspace)
    {
        var files = Files("saas-standard-react", $"{Dimension}={workspace}");

        files["web/pnpm-workspace.yaml"].ShouldContain("- \"<package>@<version>\"", Case.Sensitive);
        files["web/pnpm-workspace.yaml"].ShouldContain("Never remove or lower", Case.Sensitive);
        files["AGENTS.md"].ShouldContain("- \"<package>@<version>\"", Case.Sensitive);
    }

    [Theory]
    [MemberData(nameof(Workspaces))]
    public void The_workspace_agent_rules_take_a_security_fix_through_minimumReleaseAgeExclude_never_by_removing_the_setting(string workspace)
    {
        var agents = Files("saas-standard-react", $"{Dimension}={workspace}")["AGENTS.md"];

        foreach (var phrase in new[] { "minimumReleaseAge: 1440", "minimumReleaseAgeExclude", "the reason in the pull request", "Never remove or lower it" })
        {
            agents.ShouldContain(phrase, Case.Sensitive, $"AGENTS.md of {workspace} says \"{phrase}\"");
        }
    }

    /// <summary>
    /// #889: no exclusion, or exclusions of one exact version each, pass the step that checks
    /// <c>minimumReleaseAgeExclude</c>; a scoped name and a prerelease with build metadata are exact versions too.
    /// </summary>
    [Theory]
    [InlineData]
    [InlineData("\"@types/node@24.19.4\"")]
    [InlineData("lodash@4.17.21")]
    [InlineData("\"@types/node@24.19.4\"", "lodash@4.17.21")]
    [InlineData("\"@scope/pkg@1.0.0-rc.1+build.5\"")]
    public void The_ci_gate_passes_with_no_exclusions_and_with_exact_versions(params string[] entries)
    {
        using var project = new GeneratedProject("saas-standard-react");
        WriteExclusions(project.ProjectDirectory, entries);
        var (script, workingDirectory) = CiStep(project.ProjectDirectory, ExclusionStep);

        var (exitCode, output) = Shell.Run(workingDirectory, "bash", "--noprofile", "--norc", "-eo", "pipefail", "-c", script);
        exitCode.ShouldBe(0, $"\"{ExclusionStep}\" with minimumReleaseAgeExclude [{string.Join(", ", entries)}]:\n{output}");
    }

    /// <summary>
    /// #889: <c>"*"</c>, a bare name, a range or a pattern turns the release age off for what it matches, and the step
    /// that checks <c>minimumReleaseAge</c> alone still passes; the new step fails and names the entry.
    /// </summary>
    [Theory]
    [InlineData("\"*\"", "*")]
    [InlineData("lodash", "lodash")]
    [InlineData("\"react@^19\"", "react@^19")]
    [InlineData("\"@scope/name\"", "@scope/name")]
    [InlineData("\"a@1.2.3 || 1.2.4\"", "a@1.2.3 || 1.2.4")]
    [InlineData("lodash@4.17", "lodash@4.17")]
    [InlineData("\"@scope/*\"", "@scope/*")]
    public void The_ci_gate_fails_naming_each_entry_that_is_not_an_exact_version(string entry, string unquoted)
    {
        using var project = new GeneratedProject("saas-standard-react");
        WriteExclusions(project.ProjectDirectory, entry);

        var (ageScript, ageDirectory) = CiStep(project.ProjectDirectory, Step);
        var (ageExitCode, ageOutput) = Shell.Run(ageDirectory, "bash", "--noprofile", "--norc", "-eo", "pipefail", "-c", ageScript);
        ageExitCode.ShouldBe(0, $"\"{Step}\" does not look at minimumReleaseAgeExclude ({entry}):\n{ageOutput}");

        var (script, workingDirectory) = CiStep(project.ProjectDirectory, ExclusionStep);
        var (exitCode, output) = Shell.Run(workingDirectory, "bash", "--noprofile", "--norc", "-eo", "pipefail", "-c", script);
        exitCode.ShouldNotBe(0, $"\"{ExclusionStep}\" with minimumReleaseAgeExclude [{entry}]:\n{output}");
        output.ShouldContain($"'{unquoted}'", Case.Sensitive, output);
        output.ShouldContain("is not an exact version", Case.Sensitive, output);
    }

    /// <summary>#889: the step checks every entry before it fails, and names only the bad ones.</summary>
    [Fact]
    public void The_ci_gate_names_every_bad_entry_and_no_good_one()
    {
        using var project = new GeneratedProject("saas-standard-react");
        WriteExclusions(project.ProjectDirectory, "\"@types/node@24.19.4\"", "\"*\"", "lodash");
        var (script, workingDirectory) = CiStep(project.ProjectDirectory, ExclusionStep);

        var (exitCode, output) = Shell.Run(workingDirectory, "bash", "--noprofile", "--norc", "-eo", "pipefail", "-c", script);
        exitCode.ShouldNotBe(0, output);

        var errors = output.ReplaceLineEndings("\n").Split('\n').Where(line => line.StartsWith("::error::", StringComparison.Ordinal)).ToList();
        errors.Count.ShouldBe(2, output);
        errors.ShouldContain(line => line.Contains("'*'", StringComparison.Ordinal), output);
        errors.ShouldContain(line => line.Contains("'lodash'", StringComparison.Ordinal), output);
        errors.ShouldNotContain(line => line.Contains("@types/node", StringComparison.Ordinal), output);
    }

    /// <summary>
    /// #889 review: an entry is printed into an <c>::error::</c> line, so a line break inside it must not start a
    /// workflow command of its own (<c>::add-mask::</c>, <c>::stop-commands::</c>).
    /// </summary>
    [Fact]
    public void The_ci_gate_prints_no_line_an_entry_could_turn_into_a_workflow_command()
    {
        using var project = new GeneratedProject("saas-standard-react");
        WriteExclusions(project.ProjectDirectory, "\"a@1.2.3\\n::add-mask::forged\\r::warning::forged\"");
        var (script, workingDirectory) = CiStep(project.ProjectDirectory, ExclusionStep);

        var (exitCode, output) = Shell.Run(workingDirectory, "bash", "--noprofile", "--norc", "-eo", "pipefail", "-c", script);
        exitCode.ShouldNotBe(0, output);

        var lines = output.Split('\n', '\r');
        lines.ShouldNotContain(line => line.TrimStart().StartsWith("::add-mask::", StringComparison.Ordinal), output);
        lines.ShouldNotContain(line => line.TrimStart().StartsWith("::warning::", StringComparison.Ordinal), output);
        lines.Count(line => line.StartsWith("::error::", StringComparison.Ordinal)).ShouldBe(1, output);
    }

    /// <summary>
    /// #889 review: a young release often comes with young dependencies (TypeScript's platform packages share its
    /// version), so the rule says to list each package pnpm names, each as its exact version, not the one release alone.
    /// </summary>
    [Theory]
    [MemberData(nameof(Workspaces))]
    public void The_rules_say_to_exclude_each_young_package_pnpm_names_by_its_exact_version(string workspace)
    {
        var files = Files("saas-standard-react", $"{Dimension}={workspace}");
        var adr = $"docs/adr/fabric/{Dimension.Replace('.', '-')}-{workspace}.md";

        foreach (var file in new[] { "AGENTS.md", adr, "web/pnpm-workspace.yaml" })
        {
            files[file].ShouldContain("each package pnpm names", Case.Sensitive, $"{file} of {workspace}");
            files[file].ShouldNotContain("only that version", Case.Sensitive, $"{file} of {workspace}");
        }
    }

    /// <summary>
    /// #889: a scalar (<c>minimumReleaseAgeExclude: "*"</c>) is not a list; pnpm 10.34.9 prints it as the JSON string
    /// <c>"*"</c>, and the step fails rather than reading it as no exclusions.
    /// </summary>
    [Fact]
    public void The_ci_gate_fails_closed_when_the_exclusions_are_not_a_list_of_strings()
    {
        using var project = new GeneratedProject("saas-standard-react");
        var path = Path.Combine(project.ProjectDirectory, "web", "pnpm-workspace.yaml");
        File.AppendAllText(path, "minimumReleaseAgeExclude: \"*\"\n");
        var (script, workingDirectory) = CiStep(project.ProjectDirectory, ExclusionStep);

        var (exitCode, output) = Shell.Run(workingDirectory, "bash", "--noprofile", "--norc", "-eo", "pipefail", "-c", script);
        exitCode.ShouldNotBe(0, $"\"{ExclusionStep}\" with minimumReleaseAgeExclude: \"*\":\n{output}");
        output.ShouldContain("::error::", Case.Sensitive, output);
    }

    /// <summary>#889: when pnpm fails or prints something that is not JSON, the step fails rather than passing.</summary>
    [Theory]
    [InlineData("echo 'not json'; exit 0")]
    [InlineData("exit 1")]
    public void The_ci_gate_fails_closed_when_pnpm_cannot_report_the_exclusions(string stub)
    {
        using var project = new GeneratedProject("saas-standard-react");
        var (script, workingDirectory) = CiStep(project.ProjectDirectory, ExclusionStep);

        var bin = Directory.CreateTempSubdirectory("fabric-pnpm-stub-");
        try
        {
            var pnpm = Path.Combine(bin.FullName, "pnpm");
            File.WriteAllText(pnpm, $"#!/usr/bin/env bash\n{stub}\n");
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(pnpm, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }

            var environment = new Dictionary<string, string>
            {
                ["PATH"] = $"{bin.FullName}{Path.PathSeparator}{Environment.GetEnvironmentVariable("PATH")}",
            };

            var (exitCode, output) = Shell.Run(workingDirectory, environment, "bash", "--noprofile", "--norc", "-eo", "pipefail", "-c", script);
            exitCode.ShouldNotBe(0, $"\"{ExclusionStep}\" with a pnpm that runs `{stub}`:\n{output}");
            output.ShouldContain("::error::", Case.Sensitive, output);
        }
        finally
        {
            bin.Delete(recursive: true);
        }
    }

    [Theory]
    [MemberData(nameof(Workspaces))]
    public void The_workspace_agent_rules_and_adr_say_the_ci_step_accepts_only_exact_versions(string workspace)
    {
        var files = Files("saas-standard-react", $"{Dimension}={workspace}");
        var adr = $"docs/adr/fabric/{Dimension.Replace('.', '-')}-{workspace}.md";
        files.ShouldContainKey(adr);

        foreach (var file in new[] { "AGENTS.md", adr })
        {
            files[file].ShouldContain("CI fails on any", Case.Sensitive, $"{file} of {workspace}");
            files[file].ShouldContain("<package>@<exact version>", Case.Sensitive, $"{file} of {workspace}");
        }

        Repository.Packs.Packs[$"{Dimension}.{workspace}"].Gates
            .ShouldContain(gate => gate.Describes.Contains("minimumReleaseAgeExclude", StringComparison.Ordinal), $"the gate of {workspace} describes the check of minimumReleaseAgeExclude");
    }

    /// <summary>Appends a <c>minimumReleaseAgeExclude</c> block list to the generated workspace, each entry as given.</summary>
    private static void WriteExclusions(string projectDirectory, params string[] entries)
    {
        if (entries.Length == 0)
        {
            return;
        }

        var path = Path.Combine(projectDirectory, "web", "pnpm-workspace.yaml");
        File.AppendAllText(path, "minimumReleaseAgeExclude:\n" + string.Concat(entries.Select(entry => $"  - {entry}\n")));
    }

    /// <summary>The run script and working directory of the named CI step, from the generated ci.yml.</summary>
    private static (string Script, string WorkingDirectory) CiStep(string projectDirectory, string name)
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(File.ReadAllText(Path.Combine(projectDirectory, ".github", "workflows", "ci.yml"))));
        var jobs = ((YamlMappingNode)stream.Documents[0].RootNode).Children[new YamlScalarNode("jobs")].ShouldBeOfType<YamlMappingNode>();
        var step = jobs.Children.Values
            .OfType<YamlMappingNode>()
            .SelectMany(job => job.Children.TryGetValue(new YamlScalarNode("steps"), out var steps) ? ((YamlSequenceNode)steps).Children : [])
            .OfType<YamlMappingNode>()
            .FirstOrDefault(candidate => Scalar(candidate, "name") == name);
        step.ShouldNotBeNull($"the generated ci.yml has a step named \"{name}\"");

        var script = Scalar(step, "run");
        script.ShouldNotBeNull($"\"{name}\" runs a script");
        var workingDirectory = Scalar(step, "working-directory");
        workingDirectory.ShouldBe("web", $"\"{name}\" runs in web/");
        return (script, Path.Combine(projectDirectory, "web"));
    }

    private static YamlMappingNode Root(string content)
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(content));
        return stream.Documents[0].RootNode.ShouldBeOfType<YamlMappingNode>();
    }

    private static string? Scalar(YamlMappingNode node, string key) =>
        node.Children.TryGetValue(new YamlScalarNode(key), out var value) ? (value as YamlScalarNode)?.Value : null;

    private static List<string> PackageList(YamlMappingNode root) =>
        [.. root.Children[new YamlScalarNode("packages")].ShouldBeOfType<YamlSequenceNode>().Children.Select(item => ((YamlScalarNode)item).Value!)];

    private static Dictionary<string, string> Files(string profile, params string[] overrides)
    {
        var generated = Generator.New(Repository.Catalog, Repository.Packs.Packs, "shop", profile, overrides);
        generated.Errors.ShouldBeEmpty(string.Join(' ', overrides));
        return generated.Files.ToDictionary(file => file.Path, file => file.Content);
    }
}
