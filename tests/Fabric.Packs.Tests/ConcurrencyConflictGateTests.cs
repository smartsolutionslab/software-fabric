namespace Fabric.Packs.Tests;

/// <summary>
/// backend.database.postgres gates its 409 <c>concurrency-conflict</c> in the generated project (#925): a host that stops
/// registering <c>AddConcurrencyConflictResponses()</c> fails the project's own architecture tests, naming the SQLSTATE
/// that would answer 500 again, in either topology.
/// </summary>
public sealed class ConcurrencyConflictGateTests
{
    private const string ArchitectureTests = "tests/Architecture.Tests/Architecture.Tests.csproj";

    private const string Registration = "builder.Services.AddConcurrencyConflictResponses();";

    [Theory]
    [InlineData("lean-crud", "src/Host/Program.cs")]
    [InlineData("saas-services-vue", "src/Services/Billing/Host/Program.cs")]
    public void A_host_that_stops_registering_the_concurrency_conflict_responses_fails_the_architecture_tests(
        string profile,
        string program)
    {
        using var project = new GeneratedProject(profile);
        project.AddModule("billing");
        var path = Path.Combine(project.ProjectDirectory, program);
        var source = File.ReadAllText(path);
        source.ShouldContain(Registration);
        File.WriteAllText(path, source.Replace(Registration, string.Empty, StringComparison.Ordinal));
        project.Build();

        var (exitCode, output) = project.Test(ArchitectureTests);

        exitCode.ShouldNotBe(0, output);
        output.ShouldContain("Rule_holds(rule: \"LostConcurrentWritesAnswer409\")", Case.Sensitive, output);
        output.ShouldContain("40001", Case.Sensitive, output);
        output.ShouldContain("40P01", Case.Sensitive, output);
        output.ShouldContain("55P03", Case.Sensitive, output);
    }
}
