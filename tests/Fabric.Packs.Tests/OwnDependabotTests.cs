using System.Text.RegularExpressions;
using Fabric.Core.Generation;
using YamlDotNet.RepresentationModel;

namespace Fabric.Packs.Tests;

/// <summary>
/// This repository's own <c>.github/dependabot.yml</c> (#1148): its NuGet packages and the actions its workflows and
/// composite actions pin, by the rules a generated project's has (DependabotTests, DependabotHoldsTests).
/// </summary>
public sealed partial class OwnDependabotTests
{
    private const string ConfigPath = ".github/dependabot.yml";

    private static readonly string[] MinorAndPatch = ["minor", "patch"];

    [Fact]
    public void It_keeps_the_packages_and_the_actions_of_the_workflows_and_composite_actions_current()
    {
        var updates = Updates(OwnConfig());

        updates.Keys.ShouldBe(["nuget", "github-actions"], ignoreOrder: true);
        Scalar(updates["nuget"], "directory").ShouldBe("/");
        // "/" is .github/workflows to Dependabot; a composite action is found in its own directory alone.
        Strings(updates["github-actions"], "directories").ShouldBe(["/", "/.github/actions/*"], ignoreOrder: true);
        Directory.EnumerateFiles(Path.Combine(Repository.Root, ".github"), "action.y*ml", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(Repository.Root, path).Replace('\\', '/'))
            .ShouldAllBe(path => CompositeAction().IsMatch(path));
    }

    [Theory]
    [InlineData("nuget")]
    [InlineData("github-actions")]
    public void An_entry_runs_weekly_groups_all_but_majors_waits_the_generated_release_age_and_commits_conventionally(string ecosystem)
    {
        var entry = Updates(OwnConfig())[ecosystem];

        Scalar(Value(entry, "schedule"), "interval").ShouldBe("weekly");
        var groups = Value(entry, "groups").ShouldBeOfType<YamlMappingNode>();
        groups.Children.Values.ShouldHaveSingleItem();
        Strings(groups.Children.Values.Single(), "update-types").ShouldBe(MinorAndPatch, ignoreOrder: true);
        Scalar(Value(entry, "cooldown"), "default-days").ShouldBe(Scalar(Value(Updates(GeneratedConfig())["npm"], "cooldown"), "default-days"));
        Scalar(Value(entry, "commit-message"), "prefix").ShouldBe("chore(deps)");
        File.ReadAllLines(Path.Combine(Repository.Root, ".github", "commit-scopes")).ShouldContain("deps");
    }

    /// <summary>What the generated projects hold back and this repository pins too is held back here, and nothing else.</summary>
    [Fact]
    public void It_ignores_the_held_packages_this_repository_pins_as_a_generated_project_does_and_says_why()
    {
        var packages = File.ReadAllText(Path.Combine(Repository.Root, "Directory.Packages.props"));
        var held = Ignored(Updates(GeneratedConfig())["nuget"])
            .Where(entry => packages.Contains($"Include=\"{entry.Package}\"", StringComparison.Ordinal))
            .ToList();
        var config = OwnConfig();

        var ignored = Ignored(Updates(config)["nuget"]);

        ignored.ShouldBe(held, ignoreOrder: true);
        Ignored(Updates(config)["github-actions"]).ShouldBeEmpty();
        HeldWithItsIssue().Count(config).ShouldBe(ignored.Count, "every ignored package has a comment above it naming the issue that lifts the hold");
    }

    private static string OwnConfig()
    {
        var path = Path.Combine(Repository.Root, ConfigPath);
        File.Exists(path).ShouldBeTrue($"this repository has no {ConfigPath}");
        return File.ReadAllText(path);
    }

    private static string GeneratedConfig()
    {
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", "saas-standard-react", []);
        generated.Errors.ShouldBeEmpty();
        return generated.Files.Single(file => file.Path == ConfigPath).Content;
    }

    /// <summary>The configuration's entries by their ecosystem.</summary>
    private static Dictionary<string, YamlNode> Updates(string config)
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(config));
        Scalar(stream.Documents[0].RootNode, "version").ShouldBe("2");
        return Value(stream.Documents[0].RootNode, "updates").ShouldBeOfType<YamlSequenceNode>()
            .ToDictionary(entry => Scalar(entry, "package-ecosystem").ShouldNotBeNull());
    }

    /// <summary>The packages an entry ignores, each with the update types it ignores, sorted.</summary>
    private static List<(string Package, string UpdateTypes)> Ignored(YamlNode entry) =>
        Value(entry, "ignore") is not YamlSequenceNode ignore
            ? []
            : [.. ignore.Select(hold => (Scalar(hold, "dependency-name").ShouldNotBeNull(), string.Join(", ", Strings(hold, "update-types").Order(StringComparer.Ordinal))))];

    private static List<string> Strings(YamlNode node, string key) =>
        [.. Value(node, key).ShouldBeOfType<YamlSequenceNode>(key).Select(item => item.ToString())];

    private static YamlNode? Value(YamlNode? node, string key) =>
        node is YamlMappingNode mapping && mapping.Children.TryGetValue(new YamlScalarNode(key), out var value) ? value : null;

    private static string? Scalar(YamlNode? node, string key) => (Value(node, key) as YamlScalarNode)?.Value;

    [GeneratedRegex(@"^\.github/actions/[^/]+/action\.ya?ml$")]
    private static partial Regex CompositeAction();

    /// <summary>An ignored package under comment lines that name an issue.</summary>
    [GeneratedRegex(@"^ *#.*#\d+.*\n(?: *#.*\n)* *- dependency-name:", RegexOptions.Multiline)]
    private static partial Regex HeldWithItsIssue();
}
