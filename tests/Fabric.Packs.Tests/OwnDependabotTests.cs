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
        groups.Children.Values.Where(group => Value(group, "patterns") == null).ShouldHaveSingleItem("one group takes what no other does");
        groups.Children.Values.Where(group => Value(group, "update-types") != null)
            .ShouldAllBe(group => Strings(group, "update-types").Order(StringComparer.Ordinal).SequenceEqual(MinorAndPatch));
        Scalar(Value(entry, "cooldown"), "default-days").ShouldBe(Scalar(Value(Updates(GeneratedConfig())["npm"], "cooldown"), "default-days"));
        Scalar(Value(entry, "commit-message"), "prefix").ShouldBe("chore(deps)");
        File.ReadAllLines(Path.Combine(Repository.Root, ".github", "commit-scopes")).ShouldContain("deps");
    }

    /// <summary>
    /// To Dependabot every path of an action is a dependency of its own, while ActionVersionsTests holds them to one
    /// version: so they share one group at every level (#1160), and any other major update still comes on its own.
    /// Only one group may match: Dependabot's order among several is not the one the documentation gives.
    /// </summary>
    [Fact]
    public void The_paths_of_one_action_move_in_one_pull_request_and_other_majors_one_by_one()
    {
        var groups = Value(Updates(OwnConfig())["github-actions"], "groups").ShouldBeOfType<YamlMappingNode>();
        var actions = Directory.EnumerateFiles(Path.Combine(Repository.Root, ".github"), "*.y*ml", SearchOption.AllDirectories)
            .SelectMany(File.ReadLines)
            .Select(line => PinnedPath().Match(line))
            .Where(pin => pin.Success)
            .Select(pin => (Action: pin.Groups["action"].Value, Path: pin.Groups["path"].Value))
            .Distinct()
            .ToLookup(pin => pin.Action, pin => pin.Action + pin.Path);
        actions["actions/cache"].ShouldBe(["actions/cache", "actions/cache/restore", "actions/cache/save"], ignoreOrder: true);

        foreach (var paths in actions)
        {
            foreach (var level in (string[])["major", "minor", "patch"])
            {
                var taken = paths.Select(path => string.Join(" and ", GroupsOf(groups, path, level))).Distinct().ToList();

                if (paths.Count() > 1)
                {
                    var group = taken.ShouldHaveSingleItem($"{level} updates of {string.Join(", ", paths)} go to different groups");
                    groups.Children.Keys.Select(name => name.ToString()).ShouldContain(group, $"{level} updates of {paths.Key} have no one group");
                    continue;
                }

                taken.ShouldBe([level == "major" ? "" : "actions-minor-and-patch"], $"{level} updates of {paths.Key}");
            }
        }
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

    /// <summary>The groups that take an update of this level to this dependency.</summary>
    private static IEnumerable<string> GroupsOf(YamlMappingNode groups, string dependency, string level) =>
        from @group in groups.Children
        where Value(@group.Value, "patterns") == null || Matches(@group.Value, "patterns", dependency)
        where !Matches(@group.Value, "exclude-patterns", dependency)
        where Value(@group.Value, "update-types") == null || Strings(@group.Value, "update-types").Contains(level)
        select @group.Key.ToString();

    /// <summary>Whether a pattern matches the whole name, <c>*</c> standing for any text, as Dependabot reads it.</summary>
    private static bool Matches(YamlNode group, string key, string dependency) =>
        Value(group, key) != null
        && Strings(group, key).Any(pattern => Regex.IsMatch(dependency, $"^{Regex.Escape(pattern).Replace(@"\*", ".*", StringComparison.Ordinal)}$", RegexOptions.IgnoreCase));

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

    [GeneratedRegex("""^[^#]*\buses["']?\s*:\s*["']?(?<action>[\w.-]+/[\w.-]+)(?<path>/[^@\s]+)?@""")]
    private static partial Regex PinnedPath();

    /// <summary>An ignored package under comment lines that name an issue.</summary>
    [GeneratedRegex(@"^ *#.*#\d+.*\n(?: *#.*\n)* *- dependency-name:", RegexOptions.Multiline)]
    private static partial Regex HeldWithItsIssue();
}
