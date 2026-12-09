using System.Net;

namespace Fabric.Packs.Tests;

/// <summary>
/// backend.database.postgres (#925): a host takes every connection to its database from one data source, which EF Core,
/// Marten and Wolverine share, so a replica holds one pool. Each building its own held up to a pool of 100 apiece.
/// The one data source names its connections after the host, so a connection from a pool of its own shows up nameless.
/// </summary>
[Collection(FixedPorts.Name)]
public sealed class DataSourceTests
{
    private const string Profile = "lean-crud";
    private const string DatabasePassword = "fabric-tests";

    /// <summary>The sample's command and query without signing in: Marten stores its events, EF Core its row, Wolverine its outbox.</summary>
    private const string SampleProbe = """
        using Shop.BuildingBlocks.Api;
        using Shop.BuildingBlocks.Messaging;
        using Shop.Modules.Billing.Application.Commands.CreateSample;
        using Shop.Modules.Billing.Application.Queries.ListSamples;
        using Shop.Modules.Billing.Domain.Samples;
        using Microsoft.AspNetCore.Builder;
        using Microsoft.AspNetCore.Http;
        using Microsoft.AspNetCore.Routing;

        namespace Shop.Modules.Billing.Api.Endpoints;

        public sealed class SampleProbe : IEndpoint
        {
            public void Map(IEndpointRouteBuilder endpoints)
            {
                endpoints.MapPost("/probe/{name}", async (string name, IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.SendAsync(new CreateSample(SampleName.From(name)), cancellationToken)).ToHttpResult()).AllowAnonymous();
                endpoints.MapGet("/probe", async (IDispatcher dispatcher, CancellationToken cancellationToken) =>
                    (await dispatcher.QueryAsync(new ListSamples(Page.First, PageSize.Default), cancellationToken)).ToHttpResult()).AllowAnonymous();
            }
        }
        """;

    /// <summary>The host's connections, but the query's own: one line per connection, its application name and last statement.</summary>
    private const string HostConnections = """
        select application_name || '|' || left(regexp_replace(query, '\s+', ' ', 'g'), 80)
        from pg_stat_activity
        where datname = 'postgres' and backend_type = 'client backend' and pid <> pg_backend_pid()
        order by 1
        """;

    [Fact]
    public async Task Ef_core_marten_and_wolverine_take_every_connection_of_the_host_from_its_one_data_source()
    {
        using var project = new GeneratedProject(Profile, "backend.bus.transport=rabbitmq", "module.style=event-sourced", "module.event-store=marten", "module.cqrs=logical");
        project.AddModule("billing");
        project.Write("src/Modules/Billing/Billing.Api/Endpoints/SampleProbe.cs", SampleProbe);
        project.Build();

        using var postgres = Container.Postgres(DatabasePassword);
        using var rabbitMq = Container.RabbitMq();
        var environment = new Dictionary<string, string>
        {
            ["ConnectionStrings__database"] = $"Host=127.0.0.1;Port={postgres.Port};Database=postgres;Username=postgres;Password={DatabasePassword}",
            ["ConnectionStrings__messaging"] = $"amqp://guest:guest@127.0.0.1:{rabbitMq.Port}",
        };
        var (migrateExitCode, migrateOutput) = project.DotNetCommand(environment, $"src/MigrationRunner/bin/Release/{GeneratedProject.TargetFramework}/MigrationRunner.dll");
        migrateExitCode.ShouldBe(0, migrateOutput);

        using var host = project.StartHost(new Dictionary<string, string>(environment)
        {
            ["Authentication__Authority"] = "http://127.0.0.1:1/realms/shop",
        });

        using var created = await host.PostAsync("/billing/probe/fabric");
        created.StatusCode.ShouldBe(HttpStatusCode.OK, await created.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        using var listed = await host.GetAsync("/billing/probe");
        var samples = await listed.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        listed.StatusCode.ShouldBe(HttpStatusCode.OK, samples);
        samples.ShouldContain("fabric");

        // Marten's and EF Core's connections are back in their pool by now; Wolverine's durability agent polls its tables
        // in the background, so wait until one of its statements has been seen too.
        var connections = postgres.Psql(DatabasePassword, HostConnections);
        for (var attempt = 0; attempt < 60 && !connections.Contains("wolverine", StringComparison.Ordinal); attempt++)
        {
            Thread.Sleep(500);
            connections = postgres.Psql(DatabasePassword, HostConnections);
        }

        foreach (var connection in connections.Split('\n'))
        {
            connection.ShouldStartWith("Host|", customMessage: connections);
        }

        // Wolverine's background statements show its connections were among those seen; EF Core's and Marten's went back
        // to the one pool, where another part may have used them since, so their last statements prove nothing.
        connections.ShouldContain("wolverine", customMessage: connections);
    }
}
