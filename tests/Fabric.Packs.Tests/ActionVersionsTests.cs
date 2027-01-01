using System.Text.RegularExpressions;

namespace Fabric.Packs.Tests;

/// <summary>
/// Dependabot moves the actions this repository runs, but not the ones the packs' templates pin, which are no workflows
/// until they are generated (#1148). So every action a template pins is at the commit and version this repository's own
/// workflows and composite actions pin: the pull request that moves one here fails until the templates follow.
/// An action only the templates use has nothing here to be compared with.
/// </summary>
public sealed partial class ActionVersionsTests
{
    private const string Older = "949feb2413d6458794dcd2491c4babbbce0c15c1";

    private const string Newer = "8fccf151e3ba8038c300f83b40c8fd1e94f9c5ce";

    [Fact]
    public void The_templates_pin_every_action_at_the_version_this_repository_runs()
    {
        var own = Pins(Repository.Root, ".github");
        var templates = Pins(Repository.Root, "packs");

        own.ShouldContain(pin => pin.File.StartsWith(".github/workflows/", StringComparison.Ordinal));
        own.ShouldContain(pin => pin.File.StartsWith(".github/actions/", StringComparison.Ordinal));
        templates.Select(pin => pin.Action).Intersect(own.Select(pin => pin.Action)).ShouldContain("actions/setup-node");
        Differing(own, templates).ShouldBeEmpty();
    }

    [Theory]
    [InlineData($"uses: actions/setup-node@{Older} # v7.1.0", "v7.1.0", Older)]
    [InlineData($"uses: actions/setup-node@{Older} # v7.2.0", "v7.2.0", Older)]
    [InlineData($"uses: actions/setup-node@{Newer} # v7.1.0", "v7.1.0", Newer)]
    public void A_template_at_another_version_or_commit_is_named_with_both_versions(string step, string version, string commit)
    {
        WithFiles(step, root => Differing(Pins(root, ".github"), Pins(root, "packs")).ShouldBe([
            $"actions/setup-node: packs/web/steps.sbn:1 pins {version} ({commit}), .github/workflows/ci.yml:1 pins v7.2.0 ({Newer})",
        ]));
    }

    [Theory]
    [InlineData($"uses: actions/setup-node@{Newer} # v7.2.0")]
    [InlineData($"- {{ uses: \"actions/setup-node@{Newer}\" }} # v7.2.0")]
    [InlineData($"uses: actions/only-generated@{Older} # v1.0.0")]
    [InlineData($"# uses: actions/setup-node@{Older} # v7.1.0")]
    public void A_template_at_the_same_version_or_with_an_action_of_its_own_passes(string step) =>
        WithFiles(step, root => Differing(Pins(root, ".github"), Pins(root, "packs")).ShouldBeEmpty());

    /// <summary>A repository whose workflow runs setup-node 7.2.0, and a template of the one step given.</summary>
    private static void WithFiles(string step, Action<string> check)
    {
        var root = Directory.CreateTempSubdirectory("fabric-action-versions-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(root, ".github", "workflows"));
            Directory.CreateDirectory(Path.Combine(root, "packs", "web"));
            File.WriteAllText(Path.Combine(root, ".github", "workflows", "ci.yml"), $"      - uses: actions/setup-node@{Newer} # v7.2.0\n");
            File.WriteAllText(Path.Combine(root, "packs", "web", "steps.sbn"), $"      {step}\n");

            check(root);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>Every template's pin that is not this repository's, once for each other version this repository pins.</summary>
    private static List<string> Differing(IReadOnlyList<Pin> own, IReadOnlyList<Pin> templates) =>
    [
        .. from template in templates
           join ours in own.DistinctBy(pin => (pin.Action, pin.Commit, pin.Version)) on template.Action equals ours.Action
           where template.Commit != ours.Commit || template.Version != ours.Version
           select $"{template.Action}: {template.File}:{template.Line} pins {template.Version} ({template.Commit}), {ours.File}:{ours.Line} pins {ours.Version} ({ours.Commit})",
    ];

    /// <summary>
    /// Every action pinned under the directory, read by line since a template is not YAML until rendered. The action is
    /// its repository: <c>actions/cache/save</c> is released with <c>actions/cache</c>.
    /// </summary>
    private static List<Pin> Pins(string root, string directory) =>
    [
        .. from path in Directory.EnumerateFiles(Path.Combine(root, directory), "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
           from line in File.ReadLines(path).Select((text, index) => (Text: text, Number: index + 1))
           let pinned = PinnedAction().Match(line.Text)
           where pinned.Success
           select new Pin(
               pinned.Groups["action"].Value,
               pinned.Groups["commit"].Value,
               pinned.Groups["version"].Value,
               Path.GetRelativePath(root, path).Replace('\\', '/'),
               line.Number),
    ];

    [GeneratedRegex("""^[^#]*\buses["']?\s*:\s*["']?(?<action>[\w.-]+/[\w.-]+)(?:/[^@\s]+)?@(?<commit>[0-9a-f]{40})["']?[^#]*#\s*(?<version>v\S+)""")]
    private static partial Regex PinnedAction();

    private sealed record Pin(string Action, string Commit, string Version, string File, int Line);
}
