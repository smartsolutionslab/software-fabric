using System.Net;
using System.Text.Json;

namespace Fabric.Packs.Tests;

/// <summary>
/// backend.database.postgres at the HTTP edge (#925): PostgreSQL's errors are classified once, through every inner
/// exception. A write that lost to a concurrent one (40001 serialization failure, 40P01 deadlock, 55P03 lock not
/// available) answers 409 <c>concurrency-conflict</c>, which a retry may get past; a duplicate key (23505) stays 409
/// <c>already-exists</c>, however deep it is wrapped; any other database failure stays a 500.
/// </summary>
[Collection(FixedPorts.Name)]
public sealed class PostgresErrorTests
{
    private const string Profile = "lean-crud";
    private const string DatabasePassword = "fabric-tests";

    /// <summary>Raises the SQLSTATE the route names in the database, or throws it wrapped twice as a layer above might.</summary>
    private const string FailingEndpoint = """
        using Microsoft.AspNetCore.Builder;
        using Microsoft.AspNetCore.Http;
        using Microsoft.AspNetCore.Routing;
        using Microsoft.EntityFrameworkCore;
        using Npgsql;
        using Shop.BuildingBlocks.Api;
        using Shop.Modules.Billing.Infrastructure.Persistence;

        namespace Shop.Modules.Billing.Api;

        public sealed class Failing : IEndpoint
        {
            public void Map(IEndpointRouteBuilder endpoints)
            {
                endpoints.MapPost("/raise/{state}", async (string state, BillingDbContext context, CancellationToken cancellationToken) =>
                {
                    var sql = state switch
                    {
                        "40001" => "DO $$ BEGIN RAISE EXCEPTION 'raised-secret' USING ERRCODE = '40001'; END $$",
                        "40P01" => "DO $$ BEGIN RAISE EXCEPTION 'raised-secret' USING ERRCODE = '40P01'; END $$",
                        "55P03" => "DO $$ BEGIN RAISE EXCEPTION 'raised-secret' USING ERRCODE = '55P03'; END $$",
                        "23505" => "DO $$ BEGIN RAISE EXCEPTION 'raised-secret' USING ERRCODE = '23505'; END $$",
                        _ => "DO $$ BEGIN RAISE EXCEPTION 'raised-secret' USING ERRCODE = '22001'; END $$",
                    };
                    await context.Database.ExecuteSqlRawAsync(sql, cancellationToken);
                    return Results.NoContent();
                }).AllowAnonymous();
                endpoints.MapPost("/wrapped/{state}", string (string state) =>
                    throw new InvalidOperationException(
                        "outer",
                        new DbUpdateException("middle", new PostgresException("raised-secret", "ERROR", "ERROR", state)))).AllowAnonymous();
            }
        }
        """;

    [Fact]
    public async Task Each_concurrency_sqlstate_answers_409_concurrency_conflict_a_duplicate_key_409_already_exists_through_any_wrapping_and_anything_else_500()
    {
        using var project = new GeneratedProject(Profile);
        project.AddModule("billing");
        project.Write("src/Modules/Billing/Billing.Api/Failing.cs", FailingEndpoint);
        project.Build();

        using var postgres = Container.Postgres(DatabasePassword);
        var connectionString = $"Host=127.0.0.1;Port={postgres.Port};Database=postgres;Username=postgres;Password={DatabasePassword}";
        var (migrateExitCode, migrateOutput) = project.DotNetCommand(
            new Dictionary<string, string> { ["ConnectionStrings__database"] = connectionString },
            $"src/MigrationRunner/bin/Release/{GeneratedProject.TargetFramework}/MigrationRunner.dll");
        migrateExitCode.ShouldBe(0, migrateOutput);

        using var host = project.StartHost(new Dictionary<string, string>
        {
            ["ConnectionStrings__database"] = connectionString,
            ["Authentication__Authority"] = "http://127.0.0.1:1/realms/shop",
        });

        foreach (var route in new[] { "raise", "wrapped" })
        {
            foreach (var state in new[] { "40001", "40P01", "55P03" })
            {
                await ShouldBeConflictAsync(host, $"/billing/{route}/{state}", "concurrency-conflict");
            }

            await ShouldBeConflictAsync(host, $"/billing/{route}/23505", "already-exists");

            using var other = await host.PostAsync($"/billing/{route}/22001");
            var failure = await other.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            other.StatusCode.ShouldBe(HttpStatusCode.InternalServerError, $"{route}: {failure}");
            failure.ShouldNotContain("conflict");
            failure.ShouldNotContain("already-exists");
        }
    }

    private static async Task ShouldBeConflictAsync(RunningHost host, string path, string code)
    {
        using var response = await host.PostAsync(path);
        var conflict = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Conflict, $"{path}: {conflict}");
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json", conflict);
        using (var problem = JsonDocument.Parse(conflict))
        {
            problem.RootElement.GetProperty("status").GetInt32().ShouldBe(409, conflict);
            problem.RootElement.GetProperty("code").GetString().ShouldBe(code, $"{path}: {conflict}");
        }

        // Nothing from the database's message reaches the caller.
        conflict.ShouldNotContain("raised-secret");
    }
}
