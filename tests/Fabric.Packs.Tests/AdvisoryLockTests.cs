using Fabric.Core.Generation;

namespace Fabric.Packs.Tests;

/// <summary>
/// <c>backend.database: postgres</c> gives <c>HoldAdvisoryLockAsync(key, timeout)</c> on a context's database (#928): a
/// transaction-level advisory lock under a text key, waited for at most the timeout, which reaches PostgreSQL as a
/// parameter of <c>set_config('lock_timeout', ...)</c> and never as SQL text. The generated
/// <c>tests/AdvisoryLocks.Tests</c> hold and wait for it against the AppHost's database.
/// </summary>
[Collection(FixedPorts.Name)]
public sealed class AdvisoryLockTests
{
    private const string Profile = "saas-standard-react";

    [Fact]
    public void Postgres_gives_the_advisory_lock_its_tests_and_its_agent_rule()
    {
        var files = Files();

        files.ShouldContainKey("src/BuildingBlocks/Persistence/AdvisoryLocks.cs");
        files.ShouldContainKey("tests/AdvisoryLocks.Tests/AdvisoryLockTests.cs");
        files["Solution.slnx"].ShouldContain("<Project Path=\"tests/AdvisoryLocks.Tests/AdvisoryLocks.Tests.csproj\" />");
        files["AGENTS.md"].ShouldContain("HoldAdvisoryLockAsync");
    }

    [Fact]
    public void Sql_server_has_no_postgres_advisory_lock()
    {
        var files = Files("backend.database=sqlserver");

        files.Keys.ShouldNotContain(path => path.Contains("AdvisoryLock", StringComparison.Ordinal));
        files["AGENTS.md"].ShouldNotContain("HoldAdvisoryLockAsync");
    }

    [Fact]
    public void The_generated_advisory_lock_tests_pass_against_the_applications_database()
    {
        using var project = new GeneratedProject(Profile);
        project.Build();

        var (exitCode, output) = project.Test("tests/AdvisoryLocks.Tests/AdvisoryLocks.Tests.csproj");

        exitCode.ShouldBe(0, output);
        output.ShouldContain("failed: 0");
        output.ShouldContain("succeeded: 10");
    }

    private static Dictionary<string, string> Files(params string[] overrides)
    {
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", Profile, overrides);
        generated.Errors.ShouldBeEmpty();
        return generated.Files.ToDictionary(file => file.Path, file => file.Content);
    }
}
