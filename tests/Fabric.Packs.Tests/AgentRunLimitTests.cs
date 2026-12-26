namespace Fabric.Packs.Tests;

/// <summary>
/// frontend.agent-ui ag-ui bounds what one agent run holds and how much of its body the host reads (#950): the generated
/// project's own tests against the endpoint pass, in the modular monolith and with services, and fail without the bounds.
/// </summary>
public sealed class AgentRunLimitTests
{
    private const string Tests = "tests/AgentRuns.Tests/AgentRuns.Tests.csproj";
    private const string Runs = "src/Host/Agents/AgentRuns.cs";
    private const string Endpoints = "src/Host/Wiring/AgentUiEndpoints.cs";

    private static readonly string[] Agents = ["backend.llm=anthropic", "backend.llm.agents=agent-framework", "frontend.agent-ui=ag-ui"];

    private static readonly string[] OpenServicesWithUnions =
    [
        "backend.topology=services",
        "backend.bus.transport=rabbitmq",
        "backend.bus.library=wolverine",
        "backend.auth=none",
        "backend.result-style=union",
        "backend.absence=nullable",
        "backend.guards=bcl",
    ];

    [Fact]
    public void The_generated_tests_of_the_bounds_pass_in_the_modular_monolith()
    {
        using var project = new GeneratedProject("lean-crud", Agents);

        var (exitCode, output) = BuildAndTest(project);

        exitCode.ShouldBe(0, output);
        output.ShouldContain("succeeded: 26", customMessage: output);
    }

    [Fact]
    public void The_generated_tests_of_the_bounds_pass_with_services_open_to_anyone_unions_bcl_guards_and_nullable_absence()
    {
        using var project = new GeneratedProject("lean-crud", [.. Agents, .. OpenServicesWithUnions]);

        var (exitCode, output) = BuildAndTest(project);

        exitCode.ShouldBe(0, output);
        output.ShouldContain("succeeded: 25", customMessage: output);
    }

    [Fact]
    public void An_endpoint_without_the_body_limit_and_a_host_that_does_not_ask_the_bounds_fail_the_generated_tests()
    {
        using var project = new GeneratedProject("lean-crud", Agents);
        Remove(project, Endpoints, ".LimitAgentRunBody()");
        Remove(project, Runs, "if (AgentRunLimits.Refusal(messages) is { } refusal) return Problem(refusal);");

        var (exitCode, output) = BuildAndTest(project);

        exitCode.ShouldNotBe(0, output);
        string[] broken =
        [
            "A_body_that_declares_a_length_over_the_limit_is_refused_before_any_of_it_arrives",
            "A_chunked_body_over_the_limit_is_refused_although_it_never_ends",
            "A_conversation_has_at_most_100_messages(messages: 101, status: 413)",
            "A_conversation_has_at_most_32000_characters(characters: 32001, status: 413)",
            "An_image_a_link_or_a_hosted_file_is_refused_however_small(kind: \"image\")",
            "An_image_a_link_or_a_hosted_file_is_refused_however_small(kind: \"link\")",
            "An_image_a_link_or_a_hosted_file_is_refused_however_small(kind: \"file\")",
        ];
        foreach (var test in broken)
        {
            output.ShouldContain("failed Shop.AgentRuns.Tests.AgentRunTests." + test, customMessage: output);
        }

        output.ShouldContain("failed: 7", customMessage: output);
    }

    private static (int ExitCode, string Output) BuildAndTest(GeneratedProject project)
    {
        var (exitCode, output) = project.DotNetCommand(
            new Dictionary<string, string>(),
            "build", Tests, "-c", "Release");
        exitCode.ShouldBe(0, output);
        return project.Test(Tests);
    }

    private static void Remove(
        GeneratedProject project,
        string path,
        string code)
    {
        var written = File.ReadAllText(Path.Combine(project.ProjectDirectory, path));
        var without = written.Replace(code, string.Empty, StringComparison.Ordinal);
        without.ShouldNotBe(written);
        project.Write(path, without);
    }
}
