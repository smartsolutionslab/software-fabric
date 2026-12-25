namespace Fabric.Packs.Tests;

/// <summary>
/// ADR-0030 for tools: with a strict module, an agent's tool and an MCP server's tool read a request's value objects
/// through the one converter every <c>IValueObject&lt;T&gt;</c> shares. The schema shows the primitive a value object is
/// backed by, and a value its factory refuses is a tool error, never a dispatched request.
/// </summary>
[Collection(FixedPorts.Name)]
public sealed class ValueObjectToolsTests
{
    private const string Requests = """
        using System.ComponentModel;
        using Shop.BuildingBlocks.Mcp;
        using Shop.BuildingBlocks.Messaging;

        namespace Shop.{0};

        public sealed record CrateIdentifier : IValueObject<Guid>
        {
            private CrateIdentifier(Guid value) => Value = value;

            public Guid Value { get; }

            public static CrateIdentifier From(Guid value)
            {
                Ensure.That(value).IsNotEmpty();
                return new CrateIdentifier(value);
            }
        }

        public sealed record CrateCode : IValueObject<string>
        {
            private CrateCode(string value) => Value = value;

            public string Value { get; }

            public static CrateCode From(string value)
            {
                Ensure.That(value).IsNotNullOrWhiteSpace();
                return new CrateCode(value);
            }
        }

        [McpTool("Finds a crate.")]
        public sealed record FindCrate(
            CrateIdentifier Crate,
            [property: Description("The code painted on it.")] CrateCode Code,
            Option<CrateCode> Shelf,
            IReadOnlyList<CrateCode> Labels) : IQuery<Result<string, ApiError>>;

        public sealed class FindCrateHandler : IQueryHandler<FindCrate, Result<string, ApiError>>
        {
            public Task<Result<string, ApiError>> HandleAsync(
                FindCrate query,
                CancellationToken cancellationToken) =>
                Task.FromResult<Result<string, ApiError>>(
                    Success($"{query.Crate.Value} {query.Code.Value} {query.Shelf.Match(shelf => shelf.Value, () => "none")} {query.Labels.Count}"));
        }
        """;

    private const string Schema = """
            private static void ShouldShowPrimitives(System.Text.Json.JsonElement schema)
            {
                var properties = schema.GetProperty("properties");
                properties.GetProperty("crate").GetProperty("type").GetString().ShouldBe("string", schema.GetRawText());
                properties.GetProperty("crate").GetProperty("format").GetString().ShouldBe("uuid", schema.GetRawText());
                properties.GetProperty("code").GetProperty("type").GetString().ShouldBe("string", schema.GetRawText());
                properties.GetProperty("code").GetProperty("description").GetString().ShouldBe("The code painted on it.", schema.GetRawText());
                properties.GetProperty("labels").GetProperty("items").GetProperty("type").GetString().ShouldBe("string", schema.GetRawText());
            }
        """;

    private const string AgentToolTests = """
        using Shop.BuildingBlocks.Agents;
        using Shop.BuildingBlocks.Messaging;
        using Microsoft.Extensions.DependencyInjection;
        using Shop.Tests.Fakes;

        namespace Shop.Agents.Tests;

        public class ValueObjectToolTests
        {
            [Fact]
            public void The_schema_shows_the_primitive_behind_each_value_object()
            {
                var schema = Tool(Dispatcher()).JsonSchema;

                ShouldShowPrimitives(schema);
                schema.GetProperty("properties").GetProperty("shelf").GetProperty("anyOf")[0].GetProperty("type").GetString().ShouldBe("string", schema.GetRawText());
            }

            [Fact]
            public async Task A_primitive_becomes_the_value_object_the_request_holds()
            {
                using var caller = AgentCaller.SignedIn("developer", AgentCaller.Sending<FindCrate>());
                var crate = Guid.CreateVersion7();

                var answer = await Tool(Dispatcher()).InvokeAsync(
                    [with(Arguments(crate, "C-1"))],
                    TestContext.Current.CancellationToken);

                answer.ShouldNotBeNull().ToString().ShouldBe($"{crate} C-1 S-1 1");
            }

            [Fact]
            public async Task A_value_the_factory_refuses_is_told_to_the_model_and_never_dispatched()
            {
                using var caller = AgentCaller.SignedIn("developer", AgentCaller.Sending<FindCrate>());
                var dispatcher = Dispatcher();

                var blank = await Tool(dispatcher).InvokeAsync(
                    [with(Arguments(Guid.CreateVersion7(), " "))],
                    TestContext.Current.CancellationToken);
                var empty = await Tool(dispatcher).InvokeAsync(
                    [with(Arguments(Guid.Empty, "C-1"))],
                    TestContext.Current.CancellationToken);

                blank.ShouldNotBeNull().ToString().ShouldNotBeNull().ShouldStartWith("The arguments are not a FindCrate: ");
                empty.ShouldNotBeNull().ToString().ShouldNotBeNull().ShouldStartWith("The arguments are not a FindCrate: ");
                dispatcher.Requests.ShouldBeEmpty();
            }

            private static Microsoft.Extensions.AI.AIFunction Tool(IDispatcher dispatcher) =>
                DispatcherTool.For<FindCrate>(dispatcher, "Finds a crate.");

            private static RecordingDispatcher Dispatcher()
            {
                var services = new ServiceCollection()
                    .AddScoped<IQueryHandler<FindCrate, Result<string, ApiError>>, FindCrateHandler>()
                    .BuildServiceProvider();
                var dispatcher = new Dispatcher(services.GetRequiredService);
                return new RecordingDispatcher(dispatcher);
            }

            private static Dictionary<string, object?> Arguments(
                Guid crate,
                string code) =>
                new() { ["crate"] = crate, ["code"] = code, ["shelf"] = "S-1", ["labels"] = new[] { "red" } };

        {0}
        }
        """;

    private const string McpToolTests = """
        using Microsoft.AspNetCore.TestHost;
        using Microsoft.Extensions.DependencyInjection;
        using ModelContextProtocol.Client;
        using ModelContextProtocol.Protocol;
        using Shop.BuildingBlocks.Messaging;

        namespace Shop.Mcp.Server.Tests;

        public class ValueObjectToolTests
        {
            [Fact]
            public async Task A_value_the_factory_refuses_is_a_tool_error_and_one_it_takes_reaches_the_handler()
            {
                var cancellationToken = TestContext.Current.CancellationToken;
                await using var host = new McpHost();
                await using var factory = host.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
                    services.AddScoped<IQueryHandler<FindCrate, Result<string, ApiError>>, FindCrateHandler>()));
                using var http = factory.CreateClient();
                var options = new HttpClientTransportOptions { Endpoint = new Uri(http.BaseAddress!, "/mcp"), TransportMode = HttpTransportMode.StreamableHttp };
                var transport = new HttpClientTransport(options, http);
                await using var client = await McpClient.CreateAsync(transport, cancellationToken: cancellationToken);
                var crate = Guid.CreateVersion7();

                var tools = await client.ListToolsAsync(cancellationToken: cancellationToken);
                var found = await client.CallToolAsync("samples_find_crate", Arguments(crate, "C-1"), cancellationToken: cancellationToken);
                var blank = await client.CallToolAsync("samples_find_crate", Arguments(crate, " "), cancellationToken: cancellationToken);

                ShouldShowPrimitives(tools.Single(tool => tool.Name == "samples_find_crate").JsonSchema);
                Text(found).ShouldBe($"\"{crate} C-1 S-1 1\"");
                (blank.IsError ?? false).ShouldBeTrue(Text(blank));
                Text(blank).ShouldStartWith("The arguments are not a FindCrate: ");
            }

            private static Dictionary<string, object?> Arguments(
                Guid crate,
                string code) =>
                new() { ["crate"] = crate, ["code"] = code, ["shelf"] = "S-1", ["labels"] = new[] { "red" } };

            private static string Text(CallToolResult result) =>
                result.Content.OfType<TextContentBlock>().Single().Text;

        {0}
        }
        """;

    [Fact]
    public void A_tools_schema_shows_the_primitive_and_a_value_the_factory_refuses_is_a_tool_error()
    {
        using var project = new GeneratedProject(
            "lean-crud",
            "module.style=ddd",
            "module.cqrs=logical",
            "module.ddd-depth=strict",
            "backend.auth=none",
            "backend.llm=anthropic",
            "backend.llm.agents=agent-framework",
            "backend.mcp=server");
        project.WriteTypes("tests/Agents.Tests", Requests.Replace("{0}", "Agents.Tests", StringComparison.Ordinal).Replace("[McpTool(\"Finds a crate.\")]\n", string.Empty, StringComparison.Ordinal).Replace("using Shop.BuildingBlocks.Mcp;\n", string.Empty, StringComparison.Ordinal));
        project.Write("tests/Agents.Tests/ValueObjectToolTests.cs", AgentToolTests.Replace("{0}", Schema, StringComparison.Ordinal));
        project.WriteTypes("tests/Mcp.Server.Tests", Requests.Replace("{0}", "Mcp.Server.Tests", StringComparison.Ordinal));
        project.Write("tests/Mcp.Server.Tests/ValueObjectToolTests.cs", McpToolTests.Replace("{0}", Schema, StringComparison.Ordinal));
        project.Build();

        foreach (var tests in new[] { "tests/Agents.Tests/Agents.Tests.csproj", "tests/Mcp.Server.Tests/Mcp.Server.Tests.csproj" })
        {
            var (exitCode, output) = project.Test(tests);

            exitCode.ShouldBe(0, output);
            output.ShouldContain("failed: 0");
        }
    }

    /// <summary>
    /// What fabric generates meets the queries' rule: the sample's query, the model's, and the dashboards module's with its
    /// agent. A finding would show as a skipped, report-only rule.
    /// </summary>
    [Theory]
    [InlineData("module.style=ddd")]
    [InlineData("module.style=event-sourced", "module.event-store=marten", "backend.tenancy=none")]
    public void The_queries_fabric_generates_into_a_strict_project_hold_no_primitive(params string[] style)
    {
        using var project = new GeneratedProject("saas-ai-react", ["module.ddd-depth=strict", .. style]);
        project.AddModule("billing");
        project.Build();

        foreach (var tests in new[] { "tests/Architecture.Tests/Architecture.Tests.csproj", "tests/Modules/Dashboards.Tests/Dashboards.Tests.csproj", "tests/Modules/Billing.Tests/Billing.Tests.csproj", "tests/Kernel/ValueObjects.Tests/ValueObjects.Tests.csproj", "tests/Agents.Tests/Agents.Tests.csproj" })
        {
            var (exitCode, output) = project.Test(tests);

            exitCode.ShouldBe(0, output);
            output.ShouldNotContain("QueriesHoldNoPrimitives", customMessage: output);
        }
    }
}
