using System.Text.RegularExpressions;
using Fabric.Core.Generation;

namespace Fabric.Packs.Tests;

/// <summary>
/// #1062: Playwright matches part of a name, whatever its case, so a test that clicks a module's link and then waits for
/// a heading named "Assistant" goes on at once from a start page headed "my-assistant". Such a wait names the page's own
/// heading: its level and its whole name.
/// </summary>
public sealed partial class EndToEndHeadingTests
{
    private const string MicroFrontends = "frontend.architecture=micro-frontends";
    private const string ModuleFederation = "frontend.mfe-technique=module-federation";
    private const string NativeFederation = "frontend.mfe-technique=native-federation";
    private const string WebComponents = "frontend.mfe-technique=web-components";
    private const string Tokens = "frontend.design-system=tokens";

    /// <summary>A project, and the generated end-to-end test in it that opens a module's page by its link.</summary>
    public static TheoryData<string, string[], string> Projects => new()
    {
        { "saas-ai-react", ["frontend.agent-ui=ag-ui"], "agent-panel.spec.ts" },
        {
            "saas-standard-vue",
            ["backend.llm=anthropic", "backend.llm.agents=agent-framework", "frontend.agent-ui=ag-ui"],
            "agent-panel.spec.ts"
        },
        { "saas-standard-react", [MicroFrontends, Tokens, ModuleFederation], "remotes/billing.spec.ts" },
        { "saas-standard-react", [MicroFrontends, Tokens, NativeFederation], "remotes/billing.spec.ts" },
        { "saas-standard-vue", [MicroFrontends, Tokens, NativeFederation], "remotes/billing.spec.ts" },
        { "saas-standard-react", [MicroFrontends, Tokens, WebComponents], "remotes/billing.spec.ts" },
        { "saas-standard-vue", [MicroFrontends, Tokens, WebComponents], "remotes/billing.spec.ts" },
    };

    [Theory]
    [MemberData(nameof(Projects))]
    public void After_a_click_on_a_link_an_end_to_end_test_waits_for_a_heading_only_the_opened_page_has(
        string profile,
        string[] overrides,
        string expected)
    {
        var specs = EndToEndTests(profile, overrides)
            .Where(spec => spec.Value.Contains("getByRole('link'", StringComparison.Ordinal))
            .ToDictionary(StringComparer.Ordinal);

        specs.Keys.ShouldContain("web/app/e2e/" + expected);
        PageWideHeading().Count(specs["web/app/e2e/" + expected]).ShouldBeGreaterThan(0);
        specs
            .SelectMany(spec => PageWideHeading().Matches(spec.Value).Select(match => $"{spec.Key}: {match.Value}"))
            .Where(wait => !wait.Contains("level: 1", StringComparison.Ordinal) || !wait.Contains("exact: true", StringComparison.Ordinal))
            .ShouldBeEmpty();
    }

    private static Dictionary<string, string> EndToEndTests(string profile, string[] overrides)
    {
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "billing-assistant", profile, overrides);
        generated.Errors.ShouldBeEmpty();
        var files = generated.Files.ToDictionary(file => file.Path, file => file.Content);
        var record = FabricFile.Read(new StringReader(files[FabricFile.FileName]), FabricFile.FileName);
        var addition = Generator.AddModule(Repository.Catalog, Repository.GeneratorPacks, record, "billing", []);
        addition.Errors.ShouldBeEmpty();
        foreach (var file in addition.Created)
        {
            files[file.Path] = file.Content;
        }

        return files
            .Where(file => file.Key.StartsWith("web/app/e2e/", StringComparison.Ordinal))
            .ToDictionary(StringComparer.Ordinal);
    }

    /// <summary>A heading looked for in the whole page; one looked for inside a page's own element cannot be another page's.</summary>
    [GeneratedRegex(@"page\.getByRole\('heading', \{[^}]*\}\)")]
    private static partial Regex PageWideHeading();
}
