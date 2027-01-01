using System.Text.Json;
using System.Text.RegularExpressions;
using Fabric.Core.Generation;

namespace Fabric.Packs.Tests;

/// <summary>
/// The Node.js line of generated projects is stated once, as the base pack's <c>node_version</c> template function, and
/// every workflow, README and <c>@types/node</c> of a generated project and this repository's own CI use it (#1144).
/// </summary>
public sealed partial class NodeVersionTests
{
    private const string Functions = "packs/base/core/templates/functions.sbn";

    private const string ArchitectureTests = "tests/Architecture.Tests/Architecture.Tests.csproj";

    private static readonly string[] DependencyGroups = ["dependencies", "devDependencies"];

    private static readonly string[] Workspaces = ["pnpm-workspaces", "nx", "turborepo"];

    public static TheoryData<string, string> ProfilesAndWorkspaces
    {
        get
        {
            TheoryData<string, string> data = [];
            foreach (var profile in Repository.Catalog.Profiles.Keys)
            {
                foreach (var workspace in Workspaces)
                {
                    data.Add(profile, workspace);
                }
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(ProfilesAndWorkspaces))]
    public void A_generated_project_names_the_stated_node_version_everywhere(string profile, string workspace)
    {
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", profile, [$"frontend.workspace={workspace}"]);
        generated.Errors.ShouldBeEmpty();

        var setUp = generated.Files
            .Where(file => file.Path.StartsWith(".github/", StringComparison.Ordinal))
            .SelectMany(file => SetUpNode().Matches(file.Content).Select(setup => $"{file.Path}: {setup.Groups["version"].Value}"))
            .ToList();
        setUp.ShouldNotBeEmpty();
        setUp.ShouldAllBe(version => version.EndsWith($": {Version()}", StringComparison.Ordinal));

        generated.Files.Single(file => file.Path == "README.md").Content.ShouldContain($"- Node.js {Version()} and pnpm ");

        var types = generated.Files
            .Where(file => Path.GetFileName(file.Path) == "package.json")
            .SelectMany(file => NodeTypes(file.Content).Select(version => $"{file.Path}: {version}"))
            .ToList();
        types.ShouldNotBeEmpty();
        types.ShouldAllBe(version => version.Contains($": {Version()}.", StringComparison.Ordinal));
    }

    /// <summary>Node.js has shipped no corepack since 25, so the README's prerequisites install pnpm without it.</summary>
    [Theory]
    [InlineData("pnpm-workspaces")]
    [InlineData("nx")]
    [InlineData("turborepo")]
    public void The_readme_installs_pnpm_with_what_that_node_ships(string workspace)
    {
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", "lean-crud", [$"frontend.workspace={workspace}"]);
        generated.Errors.ShouldBeEmpty();
        using var package = JsonDocument.Parse(generated.Files.Single(file => file.Path == "web/package.json").Content);
        var pnpm = package.RootElement.GetProperty("packageManager").GetString();

        var readme = generated.Files.Single(file => file.Path == "README.md").Content;

        readme.ShouldContain($"`npm install --global {pnpm}`");
        readme.ShouldNotContain("corepack enable");
    }

    [Fact]
    public void No_pack_template_names_a_node_version_of_its_own()
    {
        // The rule's probe plants two versions: they are its example, not one the project runs on.
        FilesUnder("packs")
            .Where(path => NamedNode().IsMatch(File.ReadAllText(path)))
            .Select(Relative)
            .ShouldBe(["packs/base/core/templates/tests/TheProjectNamesOneNodeVersion.cs.sbn"]);
    }

    [Fact]
    public void Only_the_base_pack_defines_node_version()
    {
        // The last definition wins, so a second one would silently override the base's.
        FilesUnder("packs").Where(path => Definition().IsMatch(File.ReadAllText(path))).Select(Relative).ShouldBe([Functions]);
    }

    [Fact]
    public void This_repositorys_workflows_scripts_and_readme_name_the_stated_node_version()
    {
        var named = FilesUnder(".github").Concat(FilesUnder("build")).Append(Path.Combine(Repository.Root, "README.md"))
            .SelectMany(path => OwnNode().Matches(File.ReadAllText(path)).Select(node => $"{Relative(path)}: {node.Groups["version"].Value}"))
            .ToList();

        named.ShouldContain(name => name.StartsWith(".github/workflows/ci.yml: ", StringComparison.Ordinal));
        named.ShouldContain(name => name.StartsWith(".github/workflows/matrix.yml: ", StringComparison.Ordinal));
        named.ShouldContain(name => name.StartsWith("README.md: ", StringComparison.Ordinal));
        named.ShouldAllBe(name => name.EndsWith($": {Version()}", StringComparison.Ordinal));
    }

    /// <summary>
    /// The gate in the project: a workflow and a Dockerfile of its own on another Node major fail its tests, naming each
    /// place, and the same major in whatever spelling passes.
    /// </summary>
    [Fact]
    public void A_project_whose_own_dockerfile_builds_on_another_node_fails_its_tests_naming_every_place()
    {
        using var project = new GeneratedProject("lean-crud");
        project.Write("web/Dockerfile", $"FROM docker.io/library/node:{Version()}.15.1-slim AS build\n");
        project.Write(
            "tools/mailer/Mailer.Dockerfile",
            $"# FROM node:18\nARG NODE_VERSION={Version()}.1.0\nFROM --platform=linux/amd64 node:${{NODE_VERSION}}-alpine\nFROM node-exporter:1\n");
        project.Build("tests/Architecture.Tests");

        var (sameExitCode, sameOutput) = project.Test(ArchitectureTests);
        sameExitCode.ShouldBe(0, sameOutput);

        project.Write("web/Dockerfile", "FROM node:22-alpine AS build\n");
        project.Write("tools/mailer/Mailer.Dockerfile", "ARG NODE_VERSION=24\nFROM node:${NODE_VERSION}-alpine\n");
        var (exitCode, output) = project.Test(ArchitectureTests);

        exitCode.ShouldNotBe(0, output);
        output.ShouldContain("web/Dockerfile:1: uses Node.js 22, but the project also names", Case.Sensitive, output);
        output.ShouldContain("tools/mailer/Mailer.Dockerfile:2: uses Node.js 24, but the project also names", Case.Sensitive, output);
        output.ShouldMatch($@"\.github/workflows/ci\.yml:\d+: uses Node\.js {Version()}, but the project also names 22 and 24");
    }

    /// <summary>The Node.js major line the base pack's <c>node_version</c> function returns.</summary>
    private static string Version()
    {
        var match = StatedVersion().Match(File.ReadAllText(Path.Combine(Repository.Root, Functions)));
        match.Success.ShouldBeTrue($"{Functions} defines func node_version returning a major version");
        return match.Groups["version"].Value;
    }

    private static IEnumerable<string> NodeTypes(string package)
    {
        using var document = JsonDocument.Parse(package);
        return
        [
            .. DependencyGroups
                .Where(group => document.RootElement.TryGetProperty(group, out _))
                .Select(group => document.RootElement.GetProperty(group))
                .Where(group => group.TryGetProperty("@types/node", out _))
                .Select(group => group.GetProperty("@types/node").GetString()!),
        ];
    }

    private static IEnumerable<string> FilesUnder(string folder) =>
        Directory.EnumerateFiles(Path.Combine(Repository.Root, folder), "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal);

    private static string Relative(string path) => Path.GetRelativePath(Repository.Root, path).Replace('\\', '/');

    [GeneratedRegex(@"func node_version\s+ret ""(?<version>\d+)""")]
    private static partial Regex StatedVersion();

    [GeneratedRegex(@"func node_version\b")]
    private static partial Regex Definition();

    [GeneratedRegex(@"node-version:[ \t]*(?<version>[^\s#]+)")]
    private static partial Regex SetUpNode();

    /// <summary>A number where a template sets up, requires or runs on Node.js; "Node.js 25 and later" is history, not a use.</summary>
    [GeneratedRegex(@"node-version:[ \t]*[""']?\d|\bnode:\d|^- Node(\.js)? \d", RegexOptions.Multiline)]
    private static partial Regex NamedNode();

    [GeneratedRegex(@"node-version:[ \t]*(?<version>[^\s#]+)|\bNode(\.js)? (?<version>\d+) with pnpm")]
    private static partial Regex OwnNode();
}
