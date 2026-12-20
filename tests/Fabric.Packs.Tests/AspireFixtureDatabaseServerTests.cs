using System.Text.RegularExpressions;
using Fabric.Core.Generation;

namespace Fabric.Packs.Tests;

/// <summary>
/// <c>backend.test.integration: aspire-fixture</c> (#1010): the tests' <c>ApplicationDatabase</c> takes the AppHost's
/// database server by the name the database pack gives it, and only that server's databases. Another integration can
/// bring a server of the same type: the Azure Service Bus emulator runs on a SQL Server of its own, so a lookup by type
/// alone finds two and the fixture fails before any test runs.
/// </summary>
public sealed partial class AspireFixtureDatabaseServerTests
{
    private const string Profile = "saas-standard-react";

    [Theory]
    [InlineData("backend.database=postgres", "backend.tenancy=none")]
    [InlineData("backend.database=sqlserver", "backend.tenancy=none")]
    [InlineData("backend.database=postgres", "backend.topology=services", "backend.tenancy=none", "backend.authorization=roles")]
    [InlineData("backend.database=sqlserver", "backend.topology=services", "backend.tenancy=none", "backend.authorization=roles")]
    [InlineData("backend.database=postgres", "backend.topology=services", "backend.tenancy=none", "backend.authorization=roles", "backend.llm=openai", "backend.llm.extras=rag")]
    public void The_fixture_takes_the_apphosts_database_server_by_its_name_beside_the_service_bus_emulators(params string[] overrides)
    {
        var generated = Generator.New(
            Repository.Catalog,
            Repository.GeneratorPacks,
            "shop",
            Profile,
            [.. overrides, "backend.bus.transport=azure-service-bus", "backend.test.integration=aspire-fixture", "backend.data-access.reads=dapper"]);
        generated.Errors.ShouldBeEmpty();
        var files = generated.Files.ToDictionary(file => file.Path, file => file.Content, StringComparer.Ordinal);
        var server = ServerName().Match(files["src/AppHost/AppHost.cs"]);
        server.Success.ShouldBeTrue("the AppHost declares the database server");
        var fixture = files["tests/Reads.Tests/ApplicationDatabase.cs"];

        fixture.ShouldNotMatch(
            @"ServerResource>\(\)\.Single\(\)",
            "the Service Bus emulator's SQL Server is a server of the same type; a lookup by type alone finds two.");
        fixture.ShouldContain($".Single(resource => resource.Name == \"{server.Groups["name"].Value}\")");
        fixture.ShouldNotMatch(
            @"\.\. builder\.Resources\.OfType<(SqlServer|Postgres)DatabaseResource>\(\),",
            "only the application server's databases are kept, not another server's.");
    }

    [GeneratedRegex("""builder\.Add(SqlServer|Postgres)\("(?<name>[a-z-]+)"\)""")]
    private static partial Regex ServerName();
}
