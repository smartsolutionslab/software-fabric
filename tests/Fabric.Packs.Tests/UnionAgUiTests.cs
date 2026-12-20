using System.Text.RegularExpressions;
using Fabric.Core.Generation;

namespace Fabric.Packs.Tests;

/// <summary>
/// frontend.agent-ui ag-ui under backend.result-style union (ADR-0022 D7, #964): the assistant's queries return
/// <c>Result&lt;T&gt;</c>, and the host's <c>POST /agents/{name}</c> reads the conversation's result by its cases, in the
/// modular monolith and with services.
/// </summary>
public sealed partial class UnionAgUiTests
{
    private const string Union = "backend.result-style=union";
    private const string Anthropic = "backend.llm=anthropic";
    private const string AgentFramework = "backend.llm.agents=agent-framework";
    private const string AgUi = "frontend.agent-ui=ag-ui";

    [Theory]
    [InlineData("lean-crud")]
    [InlineData("saas-standard-react")]
    [InlineData("saas-services-vue")]
    public void A_union_project_with_the_agent_panel_builds_and_passes_its_assistant_and_architecture_tests(string profile)
    {
        using var project = new GeneratedProject(profile, Union, Anthropic, AgentFramework, AgUi);
        project.Build();

        foreach (var tests in new[] { "tests/Modules/Assistant.Tests/Assistant.Tests.csproj", "tests/Architecture.Tests/Architecture.Tests.csproj" })
        {
            var (exitCode, output) = project.Test(tests);
            exitCode.ShouldBe(0, output);
            output.ShouldContain("failed: 0");
        }
    }

    /// <summary>
    /// The host reads the run's result with a switch on its cases, so a new case fails the build until it is handled; a
    /// <c>default:</c> or <c>_ =&gt;</c> arm would hide it (the union style's agents.md), and no wrapper is left behind. Switches
/// on other types (an <c>object?</c>, a syntax node) keep the arms they have without the union.
    /// </summary>
    [Theory]
    [InlineData("lean-crud")]
    [InlineData("saas-services-vue")]
    public void The_agent_runs_read_the_result_by_its_cases_without_a_discard_arm_or_a_wrapper(string profile)
    {
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", profile, [Union, Anthropic, AgentFramework, AgUi]);
        generated.Errors.ShouldBeEmpty();

        var files = generated.Files.ToDictionary(file => file.Path, file => file.Content);
        files["src/Host/Agents/AgentRuns.cs"].ShouldContain("ApiError error => error.ToProblem(),");
        var agentUiCode = files
            .Where(file => file.Key.EndsWith(".cs", StringComparison.Ordinal)
                && (file.Key.StartsWith("src/Host/Agents/", StringComparison.Ordinal)
                    || file.Key.StartsWith("src/BuildingBlocks/Agents/", StringComparison.Ordinal)
                    || file.Key.Contains("/Assistant", StringComparison.Ordinal)))
            .ToList();
        agentUiCode.ShouldNotBeEmpty();
        var withoutUnion = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", profile, [Anthropic, AgentFramework, AgUi])
            .Files.ToDictionary(file => file.Path, file => file.Content);
        agentUiCode
            .Where(file => DiscardArms(file.Value) > DiscardArms(withoutUnion.GetValueOrDefault(file.Key, string.Empty)))
            .Select(file => file.Key)
            .ShouldBeEmpty();
        agentUiCode
            .Where(file => Wrapper().IsMatch(file.Value))
            .Select(file => file.Key)
            .ShouldBeEmpty();
    }

    private static int DiscardArms(string code) => DiscardArm().Count(code);

    [GeneratedRegex(@"^\s*(default:|_ =>)", RegexOptions.Multiline)]
    private static partial Regex DiscardArm();

    [GeneratedRegex(@"Success\(|Failure\(|IsSuccess|\.Error\b|, ApiError>")]
    private static partial Regex Wrapper();
}
