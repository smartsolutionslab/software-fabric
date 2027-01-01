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

    /// <summary>
    /// Docker's grammar for FROM and the arguments it sees: each Dockerfile with the line and the major the rule names, no
    /// major where it has to refuse the image, and neither where the file is fine. CI's 26 makes every other one a finding.
    /// </summary>
    private static readonly (string What, string Dockerfile, int Line, string? Major)[] Dockerfiles =
    [
        ("a stage's own argument", "ARG V=22\nFROM alpine AS tools\nARG V=26\nFROM node:${V}-alpine\n", 4, "22"),
        ("a stage's own argument, the other way", "ARG V=26\nFROM alpine AS tools\nARG V=18\nFROM node:$V-alpine\n", 0, null),
        ("a fallback", "FROM node:${V:-20}-alpine\n", 1, "20"),
        ("a fallback without a colon", "FROM node:${V-20}-alpine\n", 1, "20"),
        ("a default before the fallback", "ARG V=26\nFROM node:${V:-16}-alpine\n", 0, null),
        ("an empty default before the fallback", "ARG V=\nFROM node:${V:-16}-alpine\n", 2, "16"),
        ("an argument without a default", "ARG V\nFROM node:${V}-alpine\n", 2, ""),
        ("an image that is an argument without a default", "ARG IMAGE\nFROM $IMAGE\n", 2, ""),
        ("an image that is an argument", "ARG V=24\nARG IMAGE=node:${V}-alpine\nFROM $IMAGE\n", 3, "24"),
        ("an argument of an argument without a default", "ARG V\nARG IMAGE=node:${V}\nFROM $IMAGE\n", 3, ""),
        ("an alternative value", "ARG V=1\nFROM node:${V:+22}\n", 2, ""),
        ("a pattern", "ARG V=22.1\nFROM node:${V%.*}\n", 2, ""),
        ("several arguments on one line", "ARG R=docker.io V=18 W=1\nFROM ${R}/library/node:${V:-26}\n", 2, "18"),
        ("quotes", "ARG V=\"18\"\nFROM 'node:${V}'\n", 2, "18"),
        ("the case of an instruction", "arg V=18\nfrom node:${V} as build\n", 2, "18"),
        ("a platform", "FROM --platform=$BUILDPLATFORM node:22-alpine AS build\n", 1, "22"),
        ("a registry and a digest", "FROM registry.local:5000/library/node:22@sha256:0a1b\n", 1, "22"),
        ("a continued line", "\nFROM --platform=linux/amd64 \\  \n    node:22-alpine AS build\n", 2, "22"),
        ("comments and blank lines in a continued line", "FROM \\\n  # the build \\\n\n  node:22\n", 1, "22"),
        ("a continued last line", "FROM node:22 \\\n", 1, "22"),
        ("a line continued inside the image", "FROM docker.io/\\\nlibrary/node:22-alpine\n", 1, "22"),
        ("a line continued inside the version", "FROM node:2\\\n2-alpine\n", 1, "22"),
        ("a continued argument", "ARG R=docker.io \\\n  V=18\nFROM node:${V}\n", 3, "18"),
        ("an escape directive", "# syntax=docker/dockerfile:1\n# Escape = `\nFROM `\n  node:20\n", 3, "20"),
        ("a backtick without the directive", "FROM alpine\nRUN echo `date`\nFROM node:20\n", 3, "20"),
        ("a later stage", "FROM node:26 AS base\nFROM base AS build\nFROM node:22\n", 3, "22"),
        ("an image copied from", "FROM alpine\nCOPY --chown=app --from=node:14-slim /usr/local/bin/node /usr/bin/\n", 2, "14"),
        ("after a heredoc", "FROM alpine\nRUN <<EOF\necho\nEOF\nFROM node:22\n", 5, "22"),
        ("no heredoc", "FROM alpine\nRUN cat <<EOT || true\nFROM node:22\n", 3, "22"),
        ("a here-string", "FROM alpine\nRUN cat <<<FROM\nFROM node:22\n", 3, "22"),
        ("a heredoc with a dash in its delimiter", "FROM node:26\nCOPY <<EOF-JSON /a.txt\nFROM node:22\nEOF-JSON\n", 0, null),
        ("two heredocs", "FROM node:26\nCOPY <<\"a.txt\" <<-b.txt /tmp/\nFROM node:22\na.txt\nFROM node:20\n\tb.txt\n", 0, null),
        ("an indented line that ends no heredoc", "FROM node:26\nRUN <<EOF\nFROM node:22\n\tEOF\nFROM node:22\nEOF\n", 0, null),
        ("a shift that is no heredoc", "FROM alpine\nRUN echo $((1<<FROM))\nFROM node:22\nFROM\n", 3, "22"),
        ("an instruction that takes no heredoc", "FROM alpine\nLABEL text=a <<END\nFROM node:22\nEND\n", 3, "22"),
        ("a heredoc's text", "FROM alpine\nRUN psql <<-'SQL'\nSELECT 1\nFROM ${TABLE}\nSQL\nFROM node:26\n", 0, null),
        ("a comment", "# FROM node:18\nFROM node:26\n", 0, null),
        ("a stage of a platform", "FROM alpine AS base-arm64\nFROM base-${TARGETARCH}\n", 0, null),
        ("a platform argument's fallback", "FROM node:${TARGETVARIANT:-22}\n", 1, "22"),
        ("a platform argument in a node image", "FROM node:${TARGETVARIANT}\n", 1, ""),
        ("a platform argument after a version", "FROM node:22${TARGETVARIANT}\n", 1, ""),
        ("a heredoc in quotes", "FROM node:26\nRUN printf '%s\\n' ' <<EOF '\nFROM node:22\nRUN <<EOF\necho hi\nEOF\n", 3, "22"),
        ("an argument in quotes", "ARG \"V=22\"\nFROM node:${V:-26}\n", 2, "22"),
        ("a registry without a default", "ARG REGISTRY\nFROM ${REGISTRY}/node:26-alpine\n", 2, ""),
        ("a patch version without a default", "FROM node:26.${PATCH}-alpine\n", 1, ""),
        ("a suffix without a default", "FROM node:26-${VARIANT}\n", 1, ""),
        ("an alias", "FROM node:lts-alpine\n", 0, null),
        ("another image", "FROM node-exporter:1\nFROM my-node:18\n", 0, null),
    ];

    [Fact]
    public void A_dockerfiles_images_are_read_as_docker_reads_them_and_one_that_cannot_be_read_is_named()
    {
        using var project = new GeneratedProject("lean-crud");
        foreach (var (index, file) in Dockerfiles.Index())
        {
            project.Write($"tools/{index:00}/Dockerfile", file.Dockerfile);
        }

        project.Build("tests/Architecture.Tests");

        var (exitCode, output) = project.Test(ArchitectureTests);

        exitCode.ShouldNotBe(0, output);
        Dockerfiles.Index()
            .Select(file => (file.Item.What, Expected: Finding(file.Item.Line, file.Item.Major), Found: FindingsOf(output, $"tools/{file.Index:00}/Dockerfile")))
            .Where(file => file.Expected != file.Found)
            .ShouldBeEmpty();
    }

    private static string Finding(int line, string? major) => major switch
    {
        null => string.Empty,
        "" => $"{line}: names an image",
        _ => $"{line}: uses Node.js {major}",
    };

    /// <summary>What the rule said of the file; a project's 26 is found too, as another version than its neighbours', and is left out.</summary>
    private static string FindingsOf(string output, string file) => string.Join(
        " and ",
        Regex.Matches(output, $@"{Regex.Escape(file)}:(?<finding>\d+: (uses Node\.js \d+|names an image))")
            .Select(finding => finding.Groups["finding"].Value)
            .Where(finding => !finding.EndsWith($" {Version()}", StringComparison.Ordinal))
            .Distinct());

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
