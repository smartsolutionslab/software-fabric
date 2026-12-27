namespace Fabric.Packs.Tests;

/// <summary>
/// frontend.agent-ui ag-ui bounds what one agent run holds and how much of its body the host reads (#950): the generated
/// project's own tests against the endpoint pass, in the modular monolith and with services, and fail without the bounds
/// or with what a model reasoned passed on to the conversion, which throws on it (#1068). A caller that is still sending a refused body gets the answer, with the edge and without it (#1067).
/// </summary>
public sealed class AgentRunLimitTests
{
    private const string Tests = "tests/AgentRuns.Tests/AgentRuns.Tests.csproj";
    private const string Runs = "src/Host/Agents/AgentRuns.cs";
    private const string Limits = "src/Host/Agents/AgentRunLimits.cs";
    private const string TooLarge = "src/BuildingBlocks/Agents/AgentRunTooLarge.cs";
    private const string Unsupported = "src/BuildingBlocks/Agents/AgentRunContentUnsupported.cs";
    private const string Endpoints = "src/Host/Wiring/AgentUiEndpoints.cs";

    private const string OwnBounds = """
        using Microsoft.Extensions.AI;

        namespace Shop.Host.Agents;

        /// <summary>The project's own bounds, which its AgentRuns.cs asks.</summary>
        public static class OwnBounds
        {
            public static ApiError? Refusal(
                int arrived,
                IReadOnlyList<ChatMessage> messages) => AgentRunLimits.Refusal(arrived, messages);
        }
        """;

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
        output.ShouldContain("succeeded: 50", customMessage: output);
    }

    [Fact]
    public void The_generated_tests_of_the_bounds_pass_with_services_open_to_anyone_unions_bcl_guards_and_nullable_absence()
    {
        using var project = new GeneratedProject("lean-crud", [.. Agents, .. OpenServicesWithUnions]);

        var (exitCode, output) = BuildAndTest(project);

        exitCode.ShouldBe(0, output);
        output.ShouldContain("succeeded: 53", customMessage: output);
    }

    /// <summary>The README lets a project keep its numbers and its texts, and an AgentRuns.cs of its own (#1094).</summary>
    [Fact]
    public void The_generated_tests_of_the_bounds_pass_with_numbers_texts_and_agent_files_of_the_projects_own()
    {
        using var project = new GeneratedProject("lean-crud", Agents);
        Replace(project, Limits, "MaxMessages = 100;", "MaxMessages = 250;");
        Replace(project, Limits, "MaxCharacters = 32_000;", "MaxCharacters = 120_000;");
        Replace(project, TooLarge, "The conversation is too long for the agent; start a new one.", "Das Gespräch ist zu lang; beginne \\\"von vorn\\\".");
        Replace(project, Unsupported, "An agent takes text, tool calls, their results and approvals that name their call; this holds something else.", "Der Assistent liest nur Text.");
        Replace(project, Runs, "AgentRunLimits.Refusal(", "OwnBounds.Refusal(");
        project.Write("src/Host/Agents/OwnBounds.cs", OwnBounds);

        var (exitCode, output) = BuildAndTest(project);

        exitCode.ShouldBe(0, output);
        output.ShouldContain("succeeded: 50", customMessage: output);
    }

    [Fact]
    public void An_endpoint_without_the_body_limit_and_a_host_that_asks_no_bounds_and_passes_reasoning_on_fail_the_generated_tests()
    {
        using var project = new GeneratedProject("lean-crud", Agents);
        Remove(project, Endpoints, ".LimitAgentRunBody()");
        Remove(project, Runs, "if (AgentRunLimits.Refusal(arrived, messages) is { } refusal) return Problem(refusal);");
        Remove(project, Runs, ".Where(message => message is not (AGUIReasoningMessage or AGUIActivityMessage))");

        var (exitCode, output) = BuildAndTest(project);

        exitCode.ShouldNotBe(0, output);
        string[] broken =
        [
            "A_body_that_declares_a_length_over_the_limit_is_refused_before_any_of_it_arrives",
            "A_chunked_body_over_the_limit_is_refused_although_it_never_ends",
            "A_conversation_has_at_most_the_limits_messages(messages: 101, status: 413)",
            "A_conversation_has_at_most_the_limits_characters(characters: 32001, status: 413)",
            "An_image_a_link_or_a_hosted_file_is_refused_however_small(kind: \"image\")",
            "An_image_a_link_or_a_hosted_file_is_refused_however_small(kind: \"link\")",
            "An_image_a_link_or_a_hosted_file_is_refused_however_small(kind: \"file\")",
            "Messages_the_host_merges_or_drops_and_contents_without_text_count_too(conversation: \"too many calls, each in a message of its own\")",
            "Messages_the_host_merges_or_drops_and_contents_without_text_count_too(conversation: \"too many system messages\")",
            "Messages_the_host_merges_or_drops_and_contents_without_text_count_too(conversation: \"too many messages of reasoning\")",
            "Messages_the_host_merges_or_drops_and_contents_without_text_count_too(conversation: \"too many calls without a name in one message\")",
            "Messages_the_host_merges_or_drops_and_contents_without_text_count_too(conversation: \"too many empty parts in one message\")",
            "The_question_after_an_answer_that_streamed_reasoning_is_answered_without_the_reasoning",
            "A_message_about_an_activity_is_left_out_of_the_run",
            "A_cancelled_approval_is_told_what_an_agent_takes",
        ];
        foreach (var test in broken)
        {
            output.ShouldContain("failed Shop.AgentRuns.Tests.AgentRunTests." + test, customMessage: output);
        }

        output.ShouldContain("failed Shop.AgentRuns.Tests.RefusedBodyTests.The_rest_of_a_refused_body_that_declares_its_length_is_read_off", customMessage: output);
        output.ShouldContain("failed Shop.AgentRuns.Tests.RefusedBodyTests.The_rest_of_a_refused_chunked_body_is_read_off", customMessage: output);

        output.ShouldContain("failed: 17", customMessage: output);
    }

    [Fact]
    public void An_edge_that_sends_a_body_unasked_fails_the_generated_tests()
    {
        using var project = new GeneratedProject("lean-crud", [.. Agents, .. OpenServicesWithUnions]);
        Remove(project, "src/Edge/Agents/AgentRouteTable.cs", """new Dictionary<string, string>(StringComparer.Ordinal) { ["RequestHeader"] = "Expect", ["Set"] = "100-continue" },""");

        var (exitCode, output) = BuildAndTest(project);

        exitCode.ShouldNotBe(0, output);
        output.ShouldContain("failed Shop.AgentRuns.Tests.AgentRunsThroughTheEdgeTests.A_body_that_declares_a_length_over_the_limit_is_refused_before_any_of_it_arrives", customMessage: output);
        output.ShouldContain("failed Shop.AgentRuns.Tests.AgentRunsThroughTheEdgeTests.A_service_that_never_answers_the_expectation_gets_the_run_all_the_same", customMessage: output);
        output.ShouldContain("failed: 2", customMessage: output);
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
        string code) => Replace(project, path, code, string.Empty);

    private static void Replace(
        GeneratedProject project,
        string path,
        string code,
        string with)
    {
        var written = File.ReadAllText(Path.Combine(project.ProjectDirectory, path));
        var changed = written.Replace(code, with, StringComparison.Ordinal);
        changed.ShouldNotBe(written);
        project.Write(path, changed);
    }
}
