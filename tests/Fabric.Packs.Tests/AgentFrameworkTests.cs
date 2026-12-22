using Fabric.Core.Generation;

namespace Fabric.Packs.Tests;

/// <summary>
/// <c>backend.llm.agents: agent-framework</c> (ADR-0011): agents with Microsoft Agent Framework on the project's one
/// <c>IChatClient</c>. An agent lives in a module's Application project, is run by a command or query, and calls the
/// module's use cases as tools through <c>IDispatcher</c>; MCP client tools can be given to it too. No test here calls a
/// model: the generated tests use a stand-in that asks for a tool call.
/// </summary>
[Collection(FixedPorts.Name)]
public sealed class AgentFrameworkTests
{
    private const string Profile = "lean-crud";
    private const string Anthropic = "backend.llm=anthropic";
    private const string AgentFramework = "backend.llm.agents=agent-framework";
    private const string Sdk = "<PackageVersion Include=\"Microsoft.Agents.AI\" Version=\"1.28.0\" />";

    private const string AgentInApplication = """
        using Shop.BuildingBlocks.Agents;
        using Shop.BuildingBlocks.Messaging;
        using Shop.Modules.Billing.Application.Queries.AskTheModel;
        using Microsoft.Agents.AI;
        using Microsoft.Extensions.AI;

        namespace Shop.Modules.Billing.Application.Agents;

        public static class BillingAgent
        {
            public static AIAgent Create(
                IChatClient model,
                IDispatcher dispatcher) =>
                model.AsAIAgent(
                    instructions: "Answer questions about invoices with the tools.",
                    name: "billing",
                    tools: [DispatcherTool.For<AskTheModel>(dispatcher, "Asks the model a question.")]);
        }
        """;

    private const string EndpointSendingTheToolsRequest = """
        using Microsoft.AspNetCore.Builder;
        using Microsoft.AspNetCore.Http;
        using Microsoft.AspNetCore.Routing;
        using Shop.BuildingBlocks.Api;
        using Shop.BuildingBlocks.Messaging;
        using Shop.Modules.Billing.Application.Queries.AskTheModel;

        namespace Shop.Modules.Billing.Api.Endpoints;

        public sealed class Ask : IEndpoint
        {
            public void Map(IEndpointRouteBuilder endpoints) =>
                endpoints.MapGet("/ask", async (string question, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.QueryAsync(new AskTheModel(question), cancellationToken)).ToHttpResult())
                    .Sends<AskTheModel>();
        }
        """;

    private const string EndpointRunningAnAgent = """
        using Microsoft.Agents.AI;
        using Microsoft.AspNetCore.Builder;
        using Microsoft.AspNetCore.Http;
        using Microsoft.AspNetCore.Routing;
        using Microsoft.Extensions.AI;
        using Shop.BuildingBlocks.Api;

        namespace Shop.Modules.Billing.Api.Endpoints;

        public sealed class AskAnAgent : IEndpoint
        {
            public void Map(IEndpointRouteBuilder endpoints) =>
                endpoints.MapGet("/ask", async (string question, IChatClient model, CancellationToken cancellationToken) =>
                    TypedResults.Ok((await model.AsAIAgent(instructions: "Answer.").RunAsync(
                        question,
                        cancellationToken: cancellationToken)).Text));
        }
        """;

    private const string ToolBypassingTheDispatcher = """
        using Microsoft.Agents.AI;
        using Microsoft.Extensions.AI;

        namespace Shop.Modules.Billing.Application.Agents;

        public static class ShortcutAgent
        {
            public static AIAgent Create(IChatClient model) =>
                model.AsAIAgent(
                    instructions: "Count the invoices.",
                    tools: [AIFunctionFactory.Create(() => 42, "count_invoices", "Counts the invoices.")]);
        }
        """;

    private const string AgentSelectingMcpTools = """
        using Shop.BuildingBlocks.Agents;
        using Shop.BuildingBlocks.Mcp;
        using Microsoft.Agents.AI;
        using Microsoft.Extensions.AI;

        namespace Shop.Modules.Billing.Application.Agents;

        public static class DocsAgent
        {
            public static async Task<AIAgent> CreateAsync(
                IChatClient model,
                IAgentMcpTools mcpTools,
                CancellationToken cancellationToken)
            {
                var tools = await mcpTools.ToolsAsync(AllowSearch, cancellationToken);
                var first = tools[0];
                var search = tools.Single(tool => tool.Name == "docs__search");
                return model.AsAIAgent(instructions: "Answer from the docs.", tools: [first, search]);
            }

            private static bool AllowSearch(McpToolCall call) => call.Tool == "search";
        }
        """;

    private const string ToolWithOptionsInCollections = """
        using Shop.BuildingBlocks.Agents;
        using Shop.BuildingBlocks.Messaging;
        using Microsoft.Agents.AI;
        using Microsoft.Extensions.AI;

        namespace Shop.Modules.Billing.Application.Agents;

        public sealed record FilterInvoices(
            IReadOnlyList<Option<int>> Amounts,
            IReadOnlyDictionary<string, Option<string>> Notes) : IQuery<Result<int, ApiError>>;

        public sealed class FilterInvoicesHandler : IQueryHandler<FilterInvoices, Result<int, ApiError>>
        {
            public Task<Result<int, ApiError>> HandleAsync(
                FilterInvoices query,
                CancellationToken cancellationToken) =>
                Task.FromResult<Result<int, ApiError>>(Success(0));
        }

        public static class FilterAgent
        {
            public static AIAgent Create(
                IChatClient model,
                IDispatcher dispatcher) =>
                model.AsAIAgent(
                    instructions: "Filter the invoices.",
                    tools: [DispatcherTool.For<FilterInvoices>(dispatcher, "Filters the invoices.")]);
        }
        """;

    private const string ToolWithAnInheritedCollectionOfOptions = """
        using Shop.BuildingBlocks.Agents;
        using Shop.BuildingBlocks.Messaging;
        using Microsoft.Agents.AI;
        using Microsoft.Extensions.AI;

        namespace Shop.Modules.Billing.Application.Agents;

        public sealed class AmountCollection : List<Option<int>>;

        public sealed record CheckBudget(AmountCollection Amounts) : IQuery<Result<int, ApiError>>;

        public sealed class CheckBudgetHandler : IQueryHandler<CheckBudget, Result<int, ApiError>>
        {
            public Task<Result<int, ApiError>> HandleAsync(
                CheckBudget query,
                CancellationToken cancellationToken) =>
                Task.FromResult<Result<int, ApiError>>(Success(0));
        }

        public static class BudgetAgent
        {
            public static AIAgent Create(
                IChatClient model,
                IDispatcher dispatcher) =>
                model.AsAIAgent(
                    instructions: "Check the budget.",
                    tools: [DispatcherTool.For<CheckBudget>(dispatcher, "Checks the budget.")]);
        }
        """;

    private const string ToolWithAListOfInheritedCollectionsOfOptions = """
        using Shop.BuildingBlocks.Agents;
        using Shop.BuildingBlocks.Messaging;
        using Microsoft.Agents.AI;
        using Microsoft.Extensions.AI;

        namespace Shop.Modules.Billing.Application.Agents;

        public sealed class AmountCollection : List<Option<int>>;

        public sealed record CheckBudgets(List<AmountCollection> Budgets) : IQuery<Result<int, ApiError>>;

        public sealed class CheckBudgetsHandler : IQueryHandler<CheckBudgets, Result<int, ApiError>>
        {
            public Task<Result<int, ApiError>> HandleAsync(
                CheckBudgets query,
                CancellationToken cancellationToken) =>
                Task.FromResult<Result<int, ApiError>>(Success(0));
        }

        public static class BudgetsAgent
        {
            public static AIAgent Create(
                IChatClient model,
                IDispatcher dispatcher) =>
                model.AsAIAgent(
                    instructions: "Check the budgets.",
                    tools: [DispatcherTool.For<CheckBudgets>(dispatcher, "Checks the budgets.")]);
        }
        """;

    // The building blocks and these tests, loaded again into a context of their own: a fresh process's first use of the
    // tools' serializer options, whatever other tests have built or called before. Tools built on several threads at once
    // is how TUnit runs a module's agent tests.
    private const string ToolsAtFirstUse = """
        using System.Reflection;
        using System.Runtime.Loader;
        using System.Text.Json;
        using Shop.BuildingBlocks.Agents;
        using Shop.BuildingBlocks.Messaging;
        using Shouldly;
        using Xunit;

        namespace Shop.Agents.Tests;

        public sealed class ToolsAtFirstUseTests
        {
            private const int Threads = 8;

            [Fact]
            public void Before_any_tool_is_built_the_serializer_options_of_a_tool_name_their_resolver()
            {
                var context = new FirstUse();
                try
                {
                    var function = context.LoadFromAssemblyName(typeof(DispatcherTool).Assembly.GetName())
                        .GetType("Shop.BuildingBlocks.Agents.UseCaseFunction", throwOnError: true)!;
                    var options = function.GetFields(BindingFlags.NonPublic | BindingFlags.Static)
                        .Where(field => field.FieldType == typeof(JsonSerializerOptions))
                        .ToList();

                    options.ShouldNotBeEmpty();
                    foreach (var field in options)
                    {
                        ((JsonSerializerOptions)field.GetValue(null)!).TypeInfoResolver.ShouldNotBeNull(field.Name);
                    }
                }
                finally
                {
                    context.Unload();
                }
            }

            [Fact]
            public void Tools_built_on_several_threads_at_first_use_all_get_their_schema()
            {
                List<string> failures = [];
                for (var run = 0; run < 500 && failures.Count == 0; run++)
                {
                    var context = new FirstUse();
                    try
                    {
                        var build = context.LoadFromAssemblyName(typeof(ToolsAtFirstUseTests).Assembly.GetName())
                            .GetType(typeof(ToolsAtFirstUseTests).FullName!, throwOnError: true)!
                            .GetMethod(nameof(BuildAtOnce))!;
                        failures.AddRange((IReadOnlyList<string>)build.Invoke(null, null)!);
                    }
                    finally
                    {
                        context.Unload();
                    }
                }

                failures.ShouldBeEmpty();
            }

            public static IReadOnlyList<string> BuildAtOnce()
            {
                List<string> failures = [];
                using var barrier = new Barrier(Threads);
                var threads = Enumerable.Range(0, Threads).Select(_ => new Thread(() =>
                {
                    // Warm, so the threads reach the schema together rather than one at a time.
                    DispatcherTool.Problems(typeof(CountWords));
                    barrier.SignalAndWait();
                    try
                    {
                        DispatcherTool.For<CountWords>(new NoDispatcher(), "Counts the words of a text.");
                    }
                    catch (InvalidOperationException exception)
                    {
                        lock (failures)
                        {
                            failures.Add(exception.ToString());
                        }
                    }
                })).ToList();
                foreach (var thread in threads)
                {
                    thread.Start();
                }

                foreach (var thread in threads)
                {
                    thread.Join();
                }

                return failures;
            }

            private sealed class FirstUse() : AssemblyLoadContext(isCollectible: true)
            {
                protected override Assembly? Load(AssemblyName assemblyName) =>
                    assemblyName.Name == typeof(DispatcherTool).Assembly.GetName().Name || assemblyName.Name == typeof(FirstUse).Assembly.GetName().Name
                        ? LoadFromAssemblyPath(Path.Combine(AppContext.BaseDirectory, assemblyName.Name + ".dll"))
                        : null;
            }

            private sealed class NoDispatcher : IDispatcher
            {
                public Task<TResult> SendAsync<TResult>(
                    ICommand<TResult> command,
                    CancellationToken cancellationToken) =>
                    throw new InvalidOperationException("Building a tool never dispatches.");

                public Task<TResult> QueryAsync<TResult>(
                    IQuery<TResult> query,
                    CancellationToken cancellationToken) =>
                    throw new InvalidOperationException("Building a tool never dispatches.");
            }
        }
        """;

    private const string AgentWithoutTheChoice = """
        using Microsoft.Agents.AI;
        using Microsoft.Extensions.AI;

        namespace Shop.Modules.Billing.Application;

        public static class HandWiredAgent
        {
            public static AIAgent Create(IChatClient model) => model.AsAIAgent(instructions: "Answer.");
        }
        """;

    // The agents.md example, in a module's own tests: the tool's endpoint names the module's policy, which the module's
    // Api project registers, and the caller does not hold it.
    private const string ModuleToolAccessTest = """
        using Shop.BuildingBlocks.Agents;
        using Shop.BuildingBlocks.Messaging;
        using Shop.Modules.Billing.Application;
        using Shop.Modules.Billing.Application.Queries.CanManage;
        using Shop.Tests.Fakes;
        using Microsoft.Extensions.AI;
        using Shouldly;
        using Xunit;

        namespace Shop.Modules.Billing.Tests.Agents;

        public sealed class CanManageToolTests
        {
            [Fact]
            public async Task A_caller_without_the_modules_policy_is_refused()
            {
                using var caller = AgentCaller.SignedIn("visitor", AgentCaller.Sending<CanManage>(BillingPolicyNames.Manage));
                var tool = DispatcherTool.For<CanManage>(new UnusedDispatcher(), "Whether the caller may manage billing.");

                var answer = await tool.InvokeAsync([], TestContext.Current.CancellationToken);

                answer.ShouldNotBeNull().ToString().ShouldBe("Refused: CanManage, which sends CanManage, requires the policy billing.manage, and the caller does not meet it.");
            }
        }

        public sealed class UnusedDispatcher : IDispatcher
        {
            public Task<TResult> SendAsync<TResult>(
                ICommand<TResult> command,
                CancellationToken cancellationToken) =>
                throw new InvalidOperationException("A refused tool never dispatches.");

            public Task<TResult> QueryAsync<TResult>(
                IQuery<TResult> query,
                CancellationToken cancellationToken) =>
                throw new InvalidOperationException("A refused tool never dispatches.");
        }
        """;

    private const string ApplicationReferencingTheFramework = """
        <Project Sdk="Microsoft.NET.Sdk">
          <ItemGroup>
            <PackageReference Include="Microsoft.Agents.AI" VersionOverride="1.28.0" />
          </ItemGroup>
        </Project>
        """;

    [Fact]
    public void A_project_with_agents_generates_from_the_real_packs_alone()
    {
        Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", Profile, [Anthropic, AgentFramework]).Errors.ShouldBeEmpty();
        Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", Profile, [Anthropic, AgentFramework, "backend.mcp=client"]).Errors.ShouldBeEmpty();
        Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", Profile, [Anthropic]).Errors.ShouldBeEmpty();
    }

    [Fact]
    public void Application_projects_reference_the_framework_and_the_tools_go_through_the_dispatcher()
    {
        var files = Files(Profile, Anthropic, AgentFramework);

        Count(files["Directory.Packages.props"], Sdk).ShouldBe(1);
        files["src/Modules/Directory.Build.props"].ShouldContain("<PackageReference Include=\"Microsoft.Agents.AI\" />");
        files["src/BuildingBlocks/BuildingBlocks.csproj"].ShouldNotContain("Microsoft.Agents.AI");
        files["src/BuildingBlocks/Agents/DispatcherTool.cs"].ShouldContain("IDispatcher");
        files.Keys.ShouldContain("tests/Architecture.Tests/Rules/AgentsLiveInApplication.cs");
        files.Keys.ShouldContain("tests/Architecture.Tests/Rules/AgentToolsGoThroughTheDispatcher.cs");
        files.Keys.ShouldNotContain("tests/Architecture.Tests/Rules/NoAgentFramework.cs");
        files["Solution.slnx"].ShouldContain("tests/Agents.Tests/Agents.Tests.csproj");
        files.Keys.ShouldNotContain("src/BuildingBlocks/Agents/IAgentMcpTools.cs");
    }

    [Fact]
    public void A_project_that_calls_a_model_without_agents_gets_the_rule_against_the_framework_and_no_package()
    {
        var files = Files(Profile, Anthropic);

        files.Keys.ShouldContain("tests/Architecture.Tests/Rules/NoAgentFramework.cs");
        files["Directory.Packages.props"].ShouldNotContain("Microsoft.Agents.AI");
        files.Keys.ShouldNotContain(path => path.StartsWith("tests/Agents.Tests/", StringComparison.Ordinal));
    }

    [Fact]
    public void With_the_mcp_client_an_agent_can_be_given_the_declared_servers_tools()
    {
        var files = Files(Profile, Anthropic, AgentFramework, "backend.mcp=client");

        files["src/BuildingBlocks/Agents/IAgentMcpTools.cs"].ShouldContain("interface IAgentMcpTools");
        files["src/Host/Program.cs"].ShouldContain("builder.Services.AddAgentMcpTools();");
        files["tests/Agents.Tests/Agents.Tests.csproj"].ShouldContain("Mcp.TestServer.csproj");
    }

    [Fact]
    public void A_profile_without_a_model_does_not_change_and_one_with_agents_gets_them()
    {
        var withoutAModel = Repository.ProfilesChoosing("backend.llm", "none");
        var withAgents = Repository.ProfilesChoosing("backend.llm.agents", "agent-framework");
        withoutAModel.ShouldNotBeEmpty();
        withAgents.ShouldNotBeEmpty();

        foreach (var profile in withAgents)
        {
            var files = Files(profile);
            files.Keys.ShouldContain(path => path.Contains("Agent", StringComparison.Ordinal), profile);
            files["fabric.yaml"].ShouldContain("  backend.llm.agents: agent-framework\n", customMessage: profile);
        }

        foreach (var profile in withoutAModel)
        {
            var files = Files(profile);
            files.Keys.ShouldNotContain(path => path.Contains("Agent", StringComparison.Ordinal), profile);
            files["fabric.yaml"].ShouldNotContain("backend.llm.agents", customMessage: profile);
        }
    }

    [Fact]
    public void The_generated_agent_tests_pass_and_an_agent_in_application_passes_the_architecture_rules()
    {
        using var project = NewProject(Anthropic, AgentFramework);
        project.AddModule("billing");
        project.WriteTypes("src/Modules/Billing/Billing.Application/Agents", AgentInApplication);
        project.WriteTypes("src/Modules/Billing/Billing.Api/Endpoints", EndpointSendingTheToolsRequest);
        project.Build();

        var (agentsExitCode, agentsOutput) = project.Test("tests/Agents.Tests/Agents.Tests.csproj");
        agentsExitCode.ShouldBe(0, agentsOutput);
        agentsOutput.ShouldContain("failed: 0");
        agentsOutput.ShouldContain("succeeded: 31");

        var (architectureExitCode, architectureOutput) = project.Test("tests/Architecture.Tests/Architecture.Tests.csproj");
        architectureExitCode.ShouldBe(0, architectureOutput);
        architectureOutput.ShouldContain("failed: 0");

        var (moduleExitCode, moduleOutput) = project.Test("tests/Modules/Billing.Tests/Billing.Tests.csproj");
        moduleExitCode.ShouldBe(0, moduleOutput);
        moduleOutput.ShouldContain("failed: 0");
    }

    [Fact]
    public void A_module_test_following_the_documented_example_with_its_modules_policy_refuses_the_caller()
    {
        using var project = NewProject(Anthropic, AgentFramework, "backend.authorization=roles");
        project.AddModule("billing");
        project.WriteTypes("tests/Modules/Billing.Tests/Agents", ModuleToolAccessTest);
        project.Build();

        var (exitCode, output) = project.Test("tests/Modules/Billing.Tests/Billing.Tests.csproj");

        exitCode.ShouldBe(0, output);
        output.ShouldContain("failed: 0");
    }

    [Fact]
    public void With_the_mcp_client_the_generated_agent_tests_give_an_agent_a_declared_servers_tool()
    {
        using var project = NewProject(Anthropic, AgentFramework, "backend.mcp=client");
        project.Build();

        var (agentsExitCode, agentsOutput) = project.Test("tests/Agents.Tests/Agents.Tests.csproj");
        agentsExitCode.ShouldBe(0, agentsOutput);
        agentsOutput.ShouldContain("failed: 0");
        agentsOutput.ShouldContain("succeeded: 32");

        var (mcpExitCode, mcpOutput) = project.Test("tests/Mcp.Tests/Mcp.Tests.csproj");
        mcpExitCode.ShouldBe(0, mcpOutput);
        mcpOutput.ShouldContain("failed: 0");
    }

    [Fact]
    public void Without_authentication_a_tool_runs_without_an_http_caller_and_the_generated_agent_tests_pass()
    {
        using var project = NewProject(Anthropic, AgentFramework, "backend.auth=none");
        project.Build();

        var (exitCode, output) = project.Test("tests/Agents.Tests/Agents.Tests.csproj");

        exitCode.ShouldBe(0, output);
        output.ShouldContain("failed: 0");
        output.ShouldContain("succeeded: 31");
        output.ShouldNotContain("Without_an_http_caller_a_tool_is_refused");
    }

    [Theory]
    [InlineData("backend.absence=nullable", "backend.result-style=minimal", "backend.guards=bcl")]
    [InlineData("backend.absence=option")]
    public void Tools_built_at_once_at_first_use_get_their_schema_with_either_absence(params string[] absence)
    {
        using var project = NewProject([Anthropic, AgentFramework, .. absence]);
        project.WriteTypes("tests/Agents.Tests", ToolsAtFirstUse);
        project.Build();

        // Alone, so no other test class takes the threads apart.
        var (exitCode, output) = project.DotNetCommand(
            new Dictionary<string, string>(),
            "test", "--project", "tests/Agents.Tests/Agents.Tests.csproj", "-c", "Release", "--no-build", "--no-ansi",
            "--", "--filter-class", "Shop.Agents.Tests.ToolsAtFirstUseTests");

        exitCode.ShouldBe(0, output);
        output.ShouldContain("succeeded: 2", customMessage: output);
        output.ShouldContain("failed: 0", customMessage: output);
    }

    [Fact]
    public void With_nullable_absence_and_minimal_results_the_generated_agent_tests_pass()
    {
        // The BCL's guards: minimal's own Result does not compile with Ensure.That's (on main too), which is not this pack's.
        using var project = NewProject(Anthropic, AgentFramework, "backend.absence=nullable", "backend.result-style=minimal", "backend.guards=bcl");
        project.Build();

        var (exitCode, output) = project.Test("tests/Agents.Tests/Agents.Tests.csproj");

        exitCode.ShouldBe(0, output);
        output.ShouldContain("failed: 0");
        output.ShouldContain("succeeded: 21");
    }

    [Fact]
    public void With_union_results_the_generated_agent_tests_and_an_agent_in_application_pass_and_agents_md_shows_no_wrapper()
    {
        using var project = NewProject(Anthropic, AgentFramework, "backend.result-style=union");
        project.AddModule("billing");
        project.WriteTypes("src/Modules/Billing/Billing.Application/Agents", AgentInApplication);
        project.WriteTypes("src/Modules/Billing/Billing.Api/Endpoints", EndpointSendingTheToolsRequest);
        project.Build();

        var (agentsExitCode, agentsOutput) = project.Test("tests/Agents.Tests/Agents.Tests.csproj");
        agentsExitCode.ShouldBe(0, agentsOutput);
        agentsOutput.ShouldContain("failed: 0");
        agentsOutput.ShouldContain("succeeded: 31");

        var (architectureExitCode, architectureOutput) = project.Test("tests/Architecture.Tests/Architecture.Tests.csproj");
        architectureExitCode.ShouldBe(0, architectureOutput);
        architectureOutput.ShouldContain("failed: 0");

        var (moduleExitCode, moduleOutput) = project.Test("tests/Modules/Billing.Tests/Billing.Tests.csproj");
        moduleExitCode.ShouldBe(0, moduleOutput);
        moduleOutput.ShouldContain("failed: 0");

        var agents = File.ReadAllText(Path.Combine(project.ProjectDirectory, "AGENTS.md"));
        foreach (var wrapper in new[] { "Success(", "Failure(", "SuccessOutcome", "FailureOutcome" })
        {
            agents.ShouldNotContain(wrapper, Case.Sensitive, $"AGENTS.md shows {wrapper}, which the union style does not have.");
        }

        foreach (var source in Directory.EnumerateFiles(Path.Combine(project.ProjectDirectory, "tests", "Agents.Tests"), "*.cs"))
        {
            var text = File.ReadAllText(source);
            foreach (var wrapper in new[] { "Success(", "Failure(", "IsSuccess", ", ApiError>" })
            {
                text.ShouldNotContain(wrapper, Case.Sensitive, $"{Path.GetFileName(source)} shows {wrapper}, which the union style does not have.");
            }
        }
    }

    [Fact]
    public void An_endpoint_running_an_agent_fails_the_architecture_tests_naming_its_assembly()
    {
        var output = ArchitectureFailure("src/Modules/Billing/Billing.Api/Endpoints", EndpointRunningAnAgent);

        output.ShouldContain("Shop.Modules.Billing.Api references Microsoft.Agents.AI, but an agent lives in a module's Application project");
    }

    [Fact]
    public void A_tool_whose_request_no_endpoint_sends_fails_the_architecture_tests_naming_the_request()
    {
        var output = ArchitectureFailure("src/Modules/Billing/Billing.Application/Agents", AgentInApplication);

        output.ShouldContain("Shop.Modules.Billing.Application.Queries.AskTheModel.AskTheModel is an agent's tool, but no endpoint sends it");
    }

    [Fact]
    public void A_tool_that_bypasses_the_dispatcher_fails_the_architecture_tests_naming_the_agent()
    {
        var output = ArchitectureFailure("src/Modules/Billing/Billing.Application/Agents", ToolBypassingTheDispatcher);

        output.ShouldContain("Shop.Modules.Billing.Application.Agents.ShortcutAgent makes a tool with AIFunctionFactory.Create, not DispatcherTool.For");
    }

    [Fact]
    public void An_agent_selecting_mcp_tools_by_index_and_by_single_passes_the_architecture_rules()
    {
        using var project = NewProject(Anthropic, AgentFramework, "backend.mcp=client");
        project.AddModule("billing");
        project.WriteTypes("src/Modules/Billing/Billing.Application/Agents", AgentSelectingMcpTools);
        project.Build();

        var (exitCode, output) = project.Test("tests/Architecture.Tests/Architecture.Tests.csproj");

        exitCode.ShouldBe(0, output);
        output.ShouldContain("failed: 0");
    }

    [Fact]
    public void A_tool_request_with_an_option_inside_a_collection_or_dictionary_fails_the_architecture_tests_naming_the_request_and_the_property()
    {
        var output = ArchitectureFailure("src/Modules/Billing/Billing.Application/Agents", ToolWithOptionsInCollections);

        output.ShouldContain("Shop.Modules.Billing.Application.Agents.FilterInvoices has an Option inside a collection or dictionary at Amounts");
        output.ShouldContain("Shop.Modules.Billing.Application.Agents.FilterInvoices has an Option inside a collection or dictionary at Notes");
    }

    [Fact]
    public void A_tool_request_with_an_inherited_collection_of_options_fails_the_architecture_tests_naming_the_request_and_the_property()
    {
        var output = ArchitectureFailure("src/Modules/Billing/Billing.Application/Agents", ToolWithAnInheritedCollectionOfOptions);

        output.ShouldContain("Shop.Modules.Billing.Application.Agents.CheckBudget has an Option inside a collection or dictionary at Amounts");
    }

    [Fact]
    public void A_tool_request_with_a_list_of_inherited_collections_of_options_fails_the_architecture_tests_naming_the_request_and_the_property()
    {
        var output = ArchitectureFailure("src/Modules/Billing/Billing.Application/Agents", ToolWithAListOfInheritedCollectionsOfOptions);

        output.ShouldContain("Shop.Modules.Billing.Application.Agents.CheckBudgets has an Option inside a collection or dictionary at Budgets");
    }

    [Fact]
    public void Without_agents_a_module_referencing_the_framework_fails_the_architecture_tests_naming_it()
    {
        using var project = NewProject(Anthropic);
        project.AddModule("billing");
        project.Write("src/Modules/Billing/Billing.Application/Billing.Application.csproj", ApplicationReferencingTheFramework);
        project.WriteTypes("src/Modules/Billing/Billing.Application", AgentWithoutTheChoice);
        project.Build();

        var (exitCode, output) = project.Test("tests/Architecture.Tests/Architecture.Tests.csproj");

        exitCode.ShouldNotBe(0, output);
        output.ShouldContain("Shop.Modules.Billing.Application references Microsoft.Agents.AI, but this project has no agents (backend.llm.agents: none)");
    }

    /// <summary>The architecture tests' output for a project with agents whose billing module holds the source.</summary>
    private static string ArchitectureFailure(string directory, string source)
    {
        using var project = NewProject(Anthropic, AgentFramework);
        project.AddModule("billing");
        project.WriteTypes(directory, source);
        project.Build();

        var (exitCode, output) = project.Test("tests/Architecture.Tests/Architecture.Tests.csproj");

        exitCode.ShouldNotBe(0, output);
        return output;
    }

    private static Dictionary<string, string> Files(string profile, params string[] overrides)
    {
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", profile, overrides);
        generated.Errors.ShouldBeEmpty();
        return generated.Files.ToDictionary(file => file.Path, file => file.Content);
    }

    private static int Count(string text, string line) =>
        text.Split('\n').Count(candidate => candidate.Trim() == line);

    /// <summary>A lean-crud project with the overrides; fails while any of its options is generated by a stand-in.</summary>
    private static GeneratedProject NewProject(params string[] overrides)
    {
        var project = new GeneratedProject(Profile, overrides);
        var standIns = Directory.EnumerateFiles(Path.Combine(project.ProjectDirectory, "docs", "adr", "fabric"))
            .Where(file => File.ReadAllText(file).Contains("This option's pack is not written yet.", StringComparison.Ordinal))
            .Select(Path.GetFileName)
            .ToList();
        if (standIns.Count > 0)
        {
            project.Dispose();
        }

        standIns.ShouldBeEmpty();
        return project;
    }
}
