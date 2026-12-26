using Fabric.Core.Generation;

namespace Fabric.Packs.Tests;

/// <summary>
/// frontend.realtime signalr and sse: the browsers' hub or stream, and the Development test endpoint that feeds it, serve
/// a person; an application's own token is refused unless the hub or stream is mapped with AllowApplications() (#1086).
/// The generated project's own tests ask a Kestrel that maps it, with every identity provider, in the host and on the
/// edge.
/// </summary>
public sealed class RealtimeAccessTests
{
    private const string Tests = "tests/Realtime.Tests/Realtime.Tests.csproj";

    private static readonly string[] Services = ["backend.topology=services", "backend.tenancy=none"];

    [Theory]
    [InlineData("signalr", "keycloak", false, 13)]
    [InlineData("signalr", "generic-oidc", true, 13)]
    [InlineData("signalr", "entra-id", false, 13)]
    [InlineData("sse", "keycloak", true, 10)]
    [InlineData("sse", "generic-oidc", false, 10)]
    [InlineData("sse", "entra-id", true, 10)]
    public void The_generated_tests_of_who_may_listen_pass(string realtime, string auth, bool services, int tests)
    {
        using var project = new GeneratedProject("saas-standard-react", Overrides(realtime, auth, services));

        var (exitCode, output) = BuildAndTest(project);

        exitCode.ShouldBe(0, output);
        output.ShouldContain($"succeeded: {tests}", customMessage: output);
    }

    [Theory]
    [InlineData("signalr")]
    [InlineData("sse")]
    public void A_hub_or_stream_that_asks_for_a_signed_in_caller_only_fails_the_generated_tests(string realtime)
    {
        const string endpoints = "src/Host/Wiring/ServerEventsEndpoints.cs";
        using var project = new GeneratedProject("saas-standard-react", Overrides(realtime, "keycloak", services: false));
        var written = File.ReadAllText(Path.Combine(project.ProjectDirectory, endpoints));
        written.ShouldContain(".RequireAPerson()");
        project.Write(endpoints, written.Replace(".RequireAPerson()", ".RequireAuthorization()", StringComparison.Ordinal));

        var (exitCode, output) = BuildAndTest(project);

        exitCode.ShouldNotBe(0, output);
        output.ShouldContain("An_application_is_told_that_the_", customMessage: output);
        output.ShouldContain("In_Development_a_person_only_sends_a_test_event(", customMessage: output);
    }

    [Theory]
    [InlineData("signalr")]
    [InlineData("sse")]
    public void Without_authentication_no_such_test_or_method_is_generated(string realtime)
    {
        var generated = Generator.New(
            Repository.Catalog,
            Repository.GeneratorPacks,
            "shop",
            "lean-crud",
            [$"frontend.realtime={realtime}", "backend.auth=none"]);

        generated.Errors.ShouldBeEmpty();
        generated.Files.ShouldNotContain(file => file.Path.StartsWith("tests/Realtime.Tests/", StringComparison.Ordinal));
        generated.Files.ShouldNotContain(file => file.Path.EndsWith("/HubApplications.cs", StringComparison.Ordinal));
        generated.Files.ShouldNotContain(file => file.Content.Contains("Realtime.Tests", StringComparison.Ordinal));
    }

    private static string[] Overrides(string realtime, string auth, bool services) =>
        [$"frontend.realtime={realtime}", $"backend.auth={auth}", .. services ? Services : []];

    private static (int ExitCode, string Output) BuildAndTest(GeneratedProject project)
    {
        var (exitCode, output) = project.DotNetCommand(
            new Dictionary<string, string>(),
            "build", Tests, "-c", "Release");
        exitCode.ShouldBe(0, output);
        return project.Test(Tests);
    }
}
