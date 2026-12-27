namespace Fabric.Packs.Tests;

/// <summary>
/// <c>backend.result-style.union</c> and <c>backend.absence.nullable</c> together, with everything that reads a use case's
/// result or takes an absent argument: REST, gRPC, agents and an MCP server (ADR-0016 C5, #1096).
/// </summary>
[Collection(FixedPorts.Name)]
public sealed class UnionWithNullableTests
{
    [Theory]
    [InlineData("backend.mediator=hand-rolled")]
    [InlineData("backend.mediator=wolverine")]
    public void A_project_with_both_builds_and_passes_its_tests_with_rest_grpc_agents_and_an_mcp_server(string mediator)
    {
        using var project = new GeneratedProject(
            "saas-standard-react",
            mediator,
            "backend.result-style=union",
            "backend.absence=nullable",
            "backend.api-protocols=rest,grpc",
            "backend.llm=anthropic",
            "backend.llm.agents=agent-framework",
            "backend.mcp=server");
        project.AddModule("billing");
        project.Build();

        foreach (var tests in new[] { "Kernel/Results.Tests", "Modules/Billing.Tests", "GrpcServices.Tests", "Agents.Tests", "Mcp.Server.Tests", "Architecture.Tests" })
        {
            var (exitCode, output) = project.Test($"tests/{tests}/{tests[(tests.LastIndexOf('/') + 1)..]}.csproj");
            exitCode.ShouldBe(0, output);
            output.ShouldContain("failed: 0");
        }
    }
}
