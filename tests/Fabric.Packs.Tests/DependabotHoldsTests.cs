using System.Text.RegularExpressions;
using Fabric.Core.Generation;
using YamlDotNet.RepresentationModel;

namespace Fabric.Packs.Tests;

/// <summary>
/// A package the generator holds back on purpose is one Dependabot must not propose (#613): the grouped NuGet pull
/// request would take it past the hold and fail restore, and every other minor and patch update in the group with it.
/// So every held version in a generated <c>Directory.Packages.props</c> has an <c>ignore</c> entry in the NuGet entry of
/// <c>.github/dependabot.yml</c>, contributed by the pack that pins it, with a comment naming the issue that lifts the
/// hold; a project that does not pin the package has no entry for it, and nothing else is ignored.
/// </summary>
public sealed partial class DependabotHoldsTests
{
    /// <summary>
    /// The holds: Roslyn at 5.9.0, which Wolverine 7's runtime compiler requires exactly (#615, lifted by #1016). EF Core is
    /// no longer held in PostgreSQL projects: Npgsql 11.0.0 takes EF Core 11.0.0 (#551).
    /// </summary>
    private static readonly (string Package, string Version)[] Held =
    [
        ("Microsoft.CodeAnalysis.CSharp", "5.9.0"),
    ];

    /// <summary>A held package admits no newer version at all, so every kind of update is ignored.</summary>
    private static readonly string[] EveryUpdateType = ["version-update:semver-major", "version-update:semver-minor", "version-update:semver-patch"];

    /// <summary>
    /// What a generated web project holds back of npm (#597): TypeScript 7.2 is outside typescript-eslint's peer range,
    /// whichever of its two names Dependabot reads the alias by.
    /// </summary>
    private static readonly Dictionary<string, string[]> HeldNpm = new()
    {
        ["typescript"] = ["version-update:semver-major", "version-update:semver-minor"],
        ["@typescript/native"] = ["version-update:semver-major", "version-update:semver-minor"],
    };

    /// <summary>With Vue also the alpha, whose every release may change what it finds, and its control's TypeScript 6.</summary>
    private static readonly Dictionary<string, string[]> HeldNpmForVue = new(HeldNpm)
    {
        ["@vue/content-mapper"] = EveryUpdateType,
        ["vue-tsc"] = ["version-update:semver-major"],
    };

    /// <summary>Every profile, and lean-crud on SQL Server.</summary>
    public static TheoryData<string, string> Projects
    {
        get
        {
            TheoryData<string, string> projects = [];
            foreach (var profile in Repository.Catalog.Profiles.Keys)
            {
                projects.Add(profile, "");
            }

            projects.Add("lean-crud", "backend.database=sqlserver");
            return projects;
        }
    }

    [Theory]
    [MemberData(nameof(Projects))]
    public void Every_held_package_version_has_an_ignore_entry_for_every_update_and_nothing_else_is_ignored(string profile, string choice)
    {
        var (packages, dependabot) = Generate(profile, choice);

        var held = Held
            .Where(hold => PackageVersions().Matches(packages).Any(match => match.Groups["id"].Value == hold.Package && match.Groups["version"].Value == hold.Version))
            .Select(hold => hold.Package)
            .ToList();
        held.ShouldContain("Microsoft.CodeAnalysis.CSharp");

        var ignored = Ignores(dependabot);
        ignored.Keys.ShouldBe(held, ignoreOrder: true);
        foreach (var (package, updateTypes) in ignored)
        {
            updateTypes.ShouldBe(EveryUpdateType, ignoreOrder: true, package);
        }
    }

    [Theory]
    [InlineData("saas-standard-react", "pnpm-workspaces")]
    [InlineData("saas-standard-react", "nx")]
    [InlineData("saas-standard-react", "turborepo")]
    [InlineData("saas-standard-vue", "pnpm-workspaces")]
    [InlineData("saas-standard-vue", "nx")]
    [InlineData("saas-standard-vue", "turborepo")]
    public void The_npm_entry_holds_back_what_the_type_check_is_pinned_to_and_nothing_else(string profile, string workspace)
    {
        var (_, dependabot) = Generate(profile, $"frontend.workspace={workspace}");

        var expected = profile == "saas-standard-vue" ? HeldNpmForVue : HeldNpm;
        var ignored = Ignores(dependabot, "npm");
        ignored.Keys.ShouldBe(expected.Keys, ignoreOrder: true);
        foreach (var (package, updateTypes) in ignored)
        {
            updateTypes.ShouldBe(expected[package], ignoreOrder: true, package);
        }
    }

    [Theory]
    [MemberData(nameof(Projects))]
    public void Every_ignore_entry_says_why_and_names_the_generator_issue_that_lifts_the_hold(string profile, string choice)
    {
        var (_, dependabot) = Generate(profile, choice);
        var lines = dependabot.Split('\n');
        lines.ShouldContain(line => line.TrimStart().StartsWith("- dependency-name:", StringComparison.Ordinal), "every project holds Roslyn back, so it has an ignore entry");

        for (var index = 0; index < lines.Length; index++)
        {
            if (!lines[index].TrimStart().StartsWith("- dependency-name:", StringComparison.Ordinal))
            {
                continue;
            }

            // The comment above the entry, or above the run of entries it heads.
            var above = index - 1;
            while (above >= 0 && !lines[above].TrimStart().StartsWith('#') && lines[above].StartsWith("      ", StringComparison.Ordinal))
            {
                above--;
            }

            List<string> comment = [];
            while (above >= 0 && lines[above].TrimStart().StartsWith('#'))
            {
                comment.Insert(0, lines[above].Trim());
                above--;
            }

            var why = string.Join(' ', comment);
            why.ShouldNotBeEmpty($"{lines[index].Trim()} has no comment saying why it is held");
            GeneratorIssue().IsMatch(why).ShouldBeTrue($"{lines[index].Trim()}: '{why}' names no smartsolutionslab/software-fabric issue that lifts the hold");
        }
    }

    private static (string Packages, string Dependabot) Generate(string profile, string choice)
    {
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", profile, choice.Length == 0 ? [] : [choice]);
        generated.Errors.ShouldBeEmpty();

        return (
            generated.Files.Single(file => file.Path == "Directory.Packages.props").Content,
            generated.Files.Single(file => file.Path == ".github/dependabot.yml").Content);
    }

    /// <summary>An ecosystem's ignore list, the NuGet entry's by default: each dependency name with its update types.</summary>
    private static Dictionary<string, List<string>> Ignores(string dependabot, string ecosystem = "nuget")
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(dependabot));
        var updates = (YamlSequenceNode)((YamlMappingNode)stream.Documents[0].RootNode).Children[new YamlScalarNode("updates")];
        var updated = updates.Children.Cast<YamlMappingNode>().Single(entry => entry.Children[new YamlScalarNode("package-ecosystem")].ToString() == ecosystem);
        if (!updated.Children.TryGetValue(new YamlScalarNode("ignore"), out var ignore))
        {
            return [];
        }

        return ((YamlSequenceNode)ignore).Children.Cast<YamlMappingNode>().ToDictionary(
            entry => entry.Children[new YamlScalarNode("dependency-name")].ToString(),
            entry => entry.Children.TryGetValue(new YamlScalarNode("update-types"), out var types)
                ? ((YamlSequenceNode)types).Children.Select(type => type.ToString()).ToList()
                : []);
    }

    [GeneratedRegex("""<PackageVersion Include="(?<id>[^"]+)" Version="(?<version>[^"]+)" />""")]
    private static partial Regex PackageVersions();

    [GeneratedRegex(@"smartsolutionslab/software-fabric#\d+")]
    private static partial Regex GeneratorIssue();
}
