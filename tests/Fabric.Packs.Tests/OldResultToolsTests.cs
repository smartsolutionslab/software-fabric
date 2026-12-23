namespace Fabric.Packs.Tests;

/// <summary>
/// The use cases a model calls (ADR-0016 C5): an agent's tool and an MCP tool read their handler's result by reflection,
/// so one that still returns a <c>Result&lt;T, ApiError&gt;</c>, which <c>fabric codemod</c> leaves as it is, has to answer
/// with its value or its error's code on the union too, as it did on <c>typed-outcomes</c>.
/// </summary>
[Collection(FixedPorts.Name)]
public sealed class OldResultToolsTests
{
    private const string Letters = """
        using System.Net;
        using Shop.BuildingBlocks.Mcp;
        using Shop.BuildingBlocks.Messaging;

        namespace Shop.Modules.Billing.Application.Queries.CountLetters;

        public sealed record NoLetters() : ApiError("billing.no-letters", "There are no letters.", HttpStatusCode.BadRequest);

        [McpTool("Counts the letters of a text.")]
        public sealed record CountLetters(string Text) : IQuery<Result<int, ApiError>>;

        public sealed class CountLettersHandler : IQueryHandler<CountLetters, Result<int, ApiError>>
        {
            public Task<Result<int, ApiError>> HandleAsync(
                CountLetters query,
                CancellationToken cancellationToken)
            {
                Ensure.That(query).IsNotNull();

                if (query.Text.Length == 0) return Task.FromResult<Result<int, ApiError>>(Failure<ApiError>(new NoLetters()));

                return Task.FromResult<Result<int, ApiError>>(Success(query.Text.Length));
            }
        }
        """;

    private const string AgentTool = """
        using Shop.BuildingBlocks.Agents;
        using Shop.BuildingBlocks.Messaging;
        using Shop.Tests.Fakes;
        using Shop.Modules.Billing.Application.Queries.CountLetters;
        using Microsoft.Extensions.DependencyInjection;

        namespace Shop.Agents.Tests;

        public class OldResultTests
        {
            [Theory]
            [InlineData("four", "4")]
            [InlineData("", "Failed: billing.no-letters: There are no letters.")]
            public async Task An_old_result_reaches_the_model_as_its_value_or_its_error(
                string text,
                string expected)
            {
                using var caller = AgentCaller.SignedIn("developer", AgentCaller.Sending<CountLetters>());
                await using var services = new ServiceCollection()
                    .AddScoped<IQueryHandler<CountLetters, Result<int, ApiError>>, CountLettersHandler>()
                    .BuildServiceProvider();
                var tool = DispatcherTool.For<CountLetters>(new Dispatcher(services.GetRequiredService), "Counts the letters of a text.");
                Dictionary<string, object?> arguments = new() { ["text"] = text };

                var answer = await tool.InvokeAsync([with(arguments)], TestContext.Current.CancellationToken);

                answer?.ToString().ShouldBe(expected);
            }
        }
        """;

    private const string McpTool = """
        using ModelContextProtocol.Protocol;

        namespace Shop.Mcp.Server.Tests;

        public class OldResultTests
        {
            [Theory]
            [InlineData("four", false, "4")]
            [InlineData("", true, "billing.no-letters: There are no letters.")]
            public async Task An_old_result_answers_with_its_value_or_its_error(
                string text,
                bool failed,
                string expected)
            {
                var cancellationToken = TestContext.Current.CancellationToken;
                await using var host = new McpHost();
                await using var client = await host.ConnectAsync("developer", [], cancellationToken);

                var result = await client.CallToolAsync(
                    "billing_count_letters",
                    new Dictionary<string, object?> { ["text"] = text },
                    cancellationToken: cancellationToken);

                result.Content.OfType<TextContentBlock>().Single().Text.ShouldBe(expected);
                (result.IsError ?? false).ShouldBe(failed);
            }
        }
        """;

    [Theory]
    [InlineData("typed-outcomes")]
    [InlineData("union")]
    public void An_agents_tool_and_an_mcp_tool_answer_with_what_an_old_result_holds(string resultStyle)
    {
        using var project = new GeneratedProject(
            "lean-crud",
            "backend.llm=anthropic",
            "backend.llm.agents=agent-framework",
            "backend.mcp=server",
            $"backend.result-style={resultStyle}");
        project.AddModule("billing");
        project.WriteTypes("src/Modules/Billing/Billing.Application/Queries/CountLetters", Letters);
        project.Write("tests/Agents.Tests/OldResultTests.cs", AgentTool + "\n");
        project.Write("tests/Mcp.Server.Tests/OldResultTests.cs", McpTool + "\n");
        var agents = Path.Combine(project.ProjectDirectory, "tests", "Agents.Tests", "Agents.Tests.csproj");
        var reference = "<ProjectReference Include=\"../../src/Modules/Billing/Billing.Application/Billing.Application.csproj\" />";
        File.WriteAllText(
            agents,
            File.ReadAllText(agents).Replace("</Project>", $"  <ItemGroup>\n    {reference}\n  </ItemGroup>\n</Project>", StringComparison.Ordinal));
        project.Build();

        var (agentsExitCode, agentsOutput) = project.Test("tests/Agents.Tests/Agents.Tests.csproj");
        var (mcpExitCode, mcpOutput) = project.Test("tests/Mcp.Server.Tests/Mcp.Server.Tests.csproj");

        (agentsExitCode, mcpExitCode).ShouldBe((0, 0), agentsOutput + mcpOutput);
    }
}
