namespace Fabric.Packs.Tests;

/// <summary>
/// <c>backend.test.integration: aspire-fixture</c> (#888): when the application does not start within the fixture's limit,
/// the fixture says what it was still waiting for, each resource that was not yet running and healthy with its state, so
/// a stall in the nightly shows its cause without a re-run. Without it the run ends in a bare <c>TaskCanceledException</c>.
/// </summary>
[Collection(DockerPorts.Name)]
public sealed class AspireFixtureStartupStallTests
{
    private const string Fixture = "tests/Integration.Tests/AspireFixture.cs";

    private const string Limit = "TimeSpan.FromSeconds(138)";

    [Fact]
    public void A_start_up_that_runs_into_the_limit_fails_naming_the_resources_it_waited_for_and_their_states()
    {
        using var project = new GeneratedProject("saas-standard-react");
        var fixture = File.ReadAllText(Path.Combine(project.ProjectDirectory, Fixture));
        fixture.ShouldContain(Limit);

        // A limit no start-up meets, so every run stalls the way the nightly's did, at a point decided by the machine.
        project.Write(Fixture, fixture.Replace(Limit, "TimeSpan.FromSeconds(3)", StringComparison.Ordinal));
        project.Build();
        var (exitCode, output) = project.Test("tests/Integration.Tests/Integration.Tests.csproj");

        exitCode.ShouldNotBe(0, output);
        output.ShouldContain("The application did not start within 3 s.", customMessage: output);
        output.ShouldContain("Still waiting for:", customMessage: output);
        output.ShouldContain("host (", customMessage: output);
        output.ShouldNotContain("-password (", customMessage: "a parameter is a value, not something the start-up waits for.");
    }
}
