namespace Fabric.Packs.Tests;

/// <summary>
/// <c>backend.test.integration: aspire-fixture</c> (#888): when the application does not start within the fixture's limit,
/// the fixture says what it was still waiting for, each resource that was not yet running and healthy with its state, so
/// a stall in the nightly shows its cause without a re-run. Without it the run ends in a bare <c>TaskCanceledException</c>.
/// </summary>
[Collection(DockerPorts.Name)]
public sealed class AspireFixtureStartupStallTests
{
    private const string AppHost = "src/AppHost/AppHost.cs";

    private const string Run = "builder.Build().Run();";

    /// <summary>
    /// A process that runs but never reports healthy, which the host waits for: the start-up stalls at a resource of the
    /// test's choosing, whatever the machine's speed, and runs into the fixture's own limit.
    /// </summary>
    private const string Stall = """
        Microsoft.Extensions.DependencyInjection.HealthChecksBuilderDelegateExtensions.AddCheck(
            Microsoft.Extensions.DependencyInjection.HealthCheckServiceCollectionExtensions.AddHealthChecks(builder.Services),
            "never-healthy",
            () => Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Unhealthy("the test's stall"));
        var stalled = builder.AddExecutable("stalled", "sleep", ".", "infinity").WithHealthCheck("never-healthy");
        host.WaitFor(stalled);

        """;

    [Fact]
    public void A_start_up_that_runs_into_the_limit_fails_naming_the_resources_it_waited_for_and_their_states()
    {
        DockerPorts.EnsureRunsAlone();
        using var project = new GeneratedProject("saas-standard-react");
        var appHost = File.ReadAllText(Path.Combine(project.ProjectDirectory, AppHost));
        appHost.ShouldContain(Run);
        project.Write(AppHost, appHost.Replace(Run, Stall + Run, StringComparison.Ordinal));
        project.Build();

        var (exitCode, output) = project.Test("tests/Integration.Tests/Integration.Tests.csproj");

        exitCode.ShouldNotBe(0, output);
        output.ShouldContain("The application did not start within 138 s. Still waiting for:", customMessage: output);
        output.ShouldContain("stalled (Running, health Unhealthy)", customMessage: output);
        output.ShouldContain("host (", customMessage: output);
        output.ShouldNotContain("-password (", customMessage: "a parameter is a value, not something the start-up waits for.");
    }
}
