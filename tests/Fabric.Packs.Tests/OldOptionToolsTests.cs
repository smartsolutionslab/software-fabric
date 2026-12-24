namespace Fabric.Packs.Tests;

/// <summary>
/// The requests a model calls (ADR-0016 C5): until fabric 0.14.0 an agent's tool and an MCP tool take an
/// <c>Option&lt;T&gt;</c> argument as its value or <c>null</c>, and answer with one the same way, on nullable absence as on
/// <c>option</c>.
/// </summary>
[Collection(FixedPorts.Name)]
public sealed class OldOptionToolsTests
{
    private const string Seek = """
        using System.Net;
        using Shop.BuildingBlocks.Mcp;
        using Shop.BuildingBlocks.Messaging;

        namespace Shop.Modules.Billing.Application.Queries.Seek;

        public sealed record Sought(Option<string> Word, Option<int> Length);

        [McpTool("Repeats a word, if there is one.")]
        public sealed record Seek(Option<string> Word) : IQuery<Result<Sought, ApiError>>;

        public sealed class SeekHandler : IQueryHandler<Seek, Result<Sought, ApiError>>
        {
            public Task<Result<Sought, ApiError>> HandleAsync(
                Seek query,
                CancellationToken cancellationToken)
            {
                Ensure.That(query).IsNotNull();

                var length = query.Word.HasValue ? Option<int>.Some(query.Word.Value.Length) : Option<int>.None;
                return Task.FromResult<Result<Sought, ApiError>>(Success(new Sought(query.Word, length)));
            }
        }
        """;

    private const string AgentTool = """
        using System.Text.Json;
        using Shop.BuildingBlocks.Agents;
        using Shop.BuildingBlocks.Messaging;
        using Shop.Tests.Fakes;
        using Shop.Modules.Billing.Application.Queries.Seek;
        using Microsoft.Extensions.DependencyInjection;

        namespace Shop.Agents.Tests;

        public class OldOptionTests
        {
            [Theory]
            [InlineData("\"four\"", "{\"word\":\"four\",\"length\":4}")]
            [InlineData("null", "{\"word\":null,\"length\":null}")]
            public async Task An_old_option_is_its_value_or_null_to_the_model(
                string word,
                string expected)
            {
                using var caller = AgentCaller.SignedIn("developer", AgentCaller.Sending<Seek>());
                await using var services = new ServiceCollection()
                    .AddScoped<IQueryHandler<Seek, Result<Sought, ApiError>>, SeekHandler>()
                    .BuildServiceProvider();
                var tool = DispatcherTool.For<Seek>(new Dispatcher(services.GetRequiredService), "Repeats a word, if there is one.");
                Dictionary<string, object?> arguments = new() { ["word"] = JsonElement.Parse(word) };

                var answer = await tool.InvokeAsync([with(arguments)], TestContext.Current.CancellationToken);

                answer?.ToString().ShouldBe(expected);
                var schema = tool.JsonSchema.GetProperty("properties").GetProperty("word").GetProperty("anyOf");
                schema.EnumerateArray().Select(choice => choice.GetProperty("type").GetString()).ShouldBe(["string", "null"]);
                tool.JsonSchema.GetProperty("required").EnumerateArray().Select(name => name.GetString()).ShouldBe(["word"]);
            }

            [Fact]
            public void A_request_with_an_old_option_inside_a_collection_is_refused() =>
                DispatcherTool.Problems(typeof(SeekAll)).ShouldHaveSingleItem().ShouldContain("has an Option inside a collection or dictionary at Words");

            private sealed record SeekAll(IReadOnlyList<Option<string>> Words) : IQuery<Result<Sought, ApiError>>;
        }
        """;

    private const string McpTool = """
        using ModelContextProtocol.Protocol;

        namespace Shop.Mcp.Server.Tests;

        public class OldOptionTests
        {
            [Theory]
            [InlineData("four", "{\"word\":\"four\",\"length\":4}")]
            [InlineData(null, "{\"word\":null,\"length\":null}")]
            public async Task An_old_option_is_its_value_or_null_to_the_client(
                string? word,
                string expected)
            {
                var cancellationToken = TestContext.Current.CancellationToken;
                await using var host = new McpHost();
                await using var client = await host.ConnectAsync("developer", [], cancellationToken);

                var result = await client.CallToolAsync(
                    "billing_seek",
                    new Dictionary<string, object?> { ["word"] = word },
                    cancellationToken: cancellationToken);

                result.Content.OfType<TextContentBlock>().Single().Text.ShouldBe(expected);
                (result.IsError ?? false).ShouldBeFalse();
            }
        }
        """;

    [Theory]
    [InlineData("typed-outcomes", "option")]
    [InlineData("union", "nullable")]
    public void An_agents_tool_and_an_mcp_tool_take_and_give_an_old_option(
        string resultStyle,
        string absence)
    {
        using var project = new GeneratedProject(
            "lean-crud",
            "backend.llm=anthropic",
            "backend.llm.agents=agent-framework",
            "backend.mcp=server",
            $"backend.result-style={resultStyle}",
            $"backend.absence={absence}");
        project.AddModule("billing");
        project.WriteTypes("src/Modules/Billing/Billing.Application/Queries/Seek", Seek);
        project.Write("tests/Agents.Tests/OldOptionTests.cs", AgentTool + "\n");
        project.Write("tests/Mcp.Server.Tests/OldOptionTests.cs", McpTool + "\n");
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
