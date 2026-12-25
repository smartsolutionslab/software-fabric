using System.Globalization;

namespace Fabric.Packs.Tests;

/// <summary>
/// module.event-store marten (#1045): what a module's unit of work does with the DbContext's changes. A transaction the
/// use case opened on the DbContext, such as one holding an advisory lock, is committed; an integration event published
/// without aggregate events commits with the rows it announces, or neither does; and a commit that would need the event
/// store's transaction and the DbContext's for one announcement is refused before anything is stored. Against PostgreSQL,
/// on the module's own outbox table and on Wolverine's.
/// </summary>
[Collection(DockerPorts.Name)]
public sealed class EventStoreRowCommitTests
{
    private const string DatabasePassword = "fabric-tests";

    /// <summary>
    /// Runs one use case on the generated sample with <c>id</c>: <c>?locked</c> opens a transaction on the DbContext and holds
    /// an advisory lock in it, <c>?events</c> stages the sample's events, <c>?row</c> records its row, <c>?sql</c> writes its
    /// row with a statement in the open transaction, <c>?publish</c> announces it. Then it commits; with <c>?again</c> it
    /// commits a second time on the same unit of work after the first commit failed and its reason is gone.
    /// </summary>
    private const string CommitEndpoints = """
        using Microsoft.AspNetCore.Builder;
        using Microsoft.AspNetCore.Http;
        using Microsoft.AspNetCore.Routing;
        using Microsoft.EntityFrameworkCore;
        using Microsoft.Extensions.Configuration;
        using Shop.BuildingBlocks.Api;
        using Shop.BuildingBlocks.Persistence;
        using Shop.Contracts.Billing;
        using Shop.Modules.Billing.Application;
        using Shop.Modules.Billing.Domain.Samples;
        using Shop.Modules.Billing.Infrastructure.Persistence;

        namespace Shop.Modules.Billing.Api;

        public sealed class CommitEndpoints : IEndpoint
        {
            public void Map(IEndpointRouteBuilder endpoints) =>
                endpoints.MapPost("/commits/{id}", async (Guid id, bool? locked, bool? events, bool? row, bool? sql, bool? publish, bool? again, BillingDbContext context, IBillingAggregateStore samples, ISampleSummaries summaries, IBillingUnitOfWork unitOfWork, IConfiguration configuration, CancellationToken cancellationToken) =>
                {
                    var sample = Sample.Create(SampleIdentifier.From(id), SampleName.From("Committed"));
                    await using var transaction = locked == true ? await context.Database.BeginTransactionAsync(cancellationToken) : null;
                    if (locked == true)
                    {
                        await context.Database.HoldAdvisoryLockAsync("billing.commits", TimeSpan.FromSeconds(5), cancellationToken);
                    }

                    if (events == true)
                    {
                        await samples.SaveAsync(sample, cancellationToken);
                    }

                    if (row == true)
                    {
                        await summaries.RecordAsync(sample, cancellationToken);
                    }

                    if (sql == true)
                    {
                        await context.Database.ExecuteSqlAsync($"insert into billing.sample_summaries (id, name) values ({id}, 'Committed')", cancellationToken);
                    }

                    if (publish == true)
                    {
                        await unitOfWork.PublishAsync(new SampleAnnouncedV1(id));
                    }

                    try
                    {
                        await unitOfWork.CommitAsync(cancellationToken);
                    }
                    catch (Exception) when (again == true)
                    {
                        await using var accept = DatabaseDataSource.For(configuration.GetConnectionString("database")!)
                            .CreateCommand($"delete from refused_commits where id = '{id}'");
                        await accept.ExecuteNonQueryAsync(cancellationToken);
                        await unitOfWork.CommitAsync(cancellationToken);
                    }

                    return Results.NoContent();
                }).AllowAnonymous();
        }
        """;

    private const string Consumer = """
        using System.Collections.Concurrent;
        using Shop.Contracts.Billing;

        namespace Shop.Modules.Shipping.Application;

        public sealed class SampleAnnouncedConsumer
        {
            public static ConcurrentQueue<Guid> Received { get; } = [];

            public static void Handle(SampleAnnouncedV1 message) => Received.Enqueue(message.SampleId);
        }
        """;

    private const string Deliveries = """
        using Microsoft.AspNetCore.Builder;
        using Microsoft.AspNetCore.Routing;
        using Shop.BuildingBlocks.Api;
        using Shop.Modules.Shipping.Application;

        namespace Shop.Modules.Shipping.Api;

        public sealed class Deliveries : IEndpoint
        {
            public void Map(IEndpointRouteBuilder endpoints) =>
                endpoints.MapGet("/received", () => SampleAnnouncedConsumer.Received.ToArray()).AllowAnonymous();
        }
        """;

    /// <summary>PostgreSQL itself refuses the commit of a row listed in <c>refused_commits</c>: a deferred constraint fails at COMMIT, not at the insert.</summary>
    private const string RefusedCommits = """
        create table refused_commits (id uuid primary key);
        create function refuse_commit() returns trigger language plpgsql as $$
        begin
            if exists (select from public.refused_commits where id = new.id) then
                raise exception 'the commit of % is refused', new.id;
            end if;
            return null;
        end $$;
        create constraint trigger refuse_commit after insert on billing.sample_summaries
            deferrable initially deferred for each row execute function refuse_commit();
        """;

    [Theory]
    [InlineData("none")]
    [InlineData("rabbitmq")]
    public async Task A_commit_stores_the_rows_with_their_announcement_or_neither_and_refuses_what_one_transaction_cannot_hold(string transport)
    {
        DockerPorts.EnsureRunsAlone();
        using var project = new GeneratedProject(
            "lean-crud",
            "module.style=event-sourced",
            "module.event-store=marten",
            "module.cqrs=logical",
            $"backend.bus.transport={transport}");
        project.AddModule("billing");
        project.AddModule("shipping");
        project.Write("src/Contracts/Billing/SampleAnnouncedV1.cs", """
            namespace Shop.Contracts.Billing;

            public sealed record SampleAnnouncedV1(Guid SampleId) : IntegrationEvent;
            """);
        project.Write("src/Modules/Billing/Billing.Api/CommitEndpoints.cs", CommitEndpoints);
        project.Write("src/Modules/Shipping/Shipping.Application/SampleAnnouncedConsumer.cs", Consumer);
        project.Write("src/Modules/Shipping/Shipping.Api/Deliveries.cs", Deliveries);
        project.Build();

        using var postgres = Container.Postgres(DatabasePassword);
        using var broker = transport == "none" ? null : Container.RabbitMq();
        var environment = new Dictionary<string, string>
        {
            ["ConnectionStrings__database"] = $"Host=127.0.0.1;Port={postgres.Port};Database=postgres;Username=postgres;Password={DatabasePassword}",
            ["Authentication__Authority"] = "http://127.0.0.1:1/realms/shop",
        };
        if (broker is not null)
        {
            environment["ConnectionStrings__messaging"] = $"amqp://guest:guest@127.0.0.1:{broker.Port.ToString(CultureInfo.InvariantCulture)}";
        }

        var (migrateExitCode, migrateOutput) = project.DotNetCommand(environment, $"src/MigrationRunner/bin/Release/{GeneratedProject.TargetFramework}/MigrationRunner.dll");
        migrateExitCode.ShouldBe(0, migrateOutput);
        postgres.Psql(DatabasePassword, RefusedCommits);
        using var host = project.StartHost(environment);

        async Task<string> CommitAsync(string useCase, bool refused = false)
        {
            var id = Guid.CreateVersion7();
            if (refused)
            {
                postgres.Psql(DatabasePassword, $"insert into refused_commits values ('{id}')");
            }

            using var response = await host.PostAsync($"/billing/commits/{id}?{useCase}");
            var announcements = transport == "none"
                ? $"select count(*) from billing.outbox_messages where payload like '%{id}%'"
                : $"""
                    select (select count(*) from wolverine.wolverine_incoming_envelopes where position('{id}'::bytea in body) > 0)
                        + (select count(*) from wolverine.wolverine_outgoing_envelopes where position('{id}'::bytea in body) > 0)
                    """;

            // Read by psql, on a connection of its own: what is there was committed.
            var stored = postgres.Psql(DatabasePassword, $"""
                select 'events ' || (select count(*) from billing.mt_events where stream_id = '{id}')
                    || ', rows ' || (select count(*) from billing.sample_summaries where id = '{id}')
                    || ', announcements ' || ({announcements})
                """);
            return $"{(int)response.StatusCode}: {stored}";
        }

        Dictionary<string, string> observed = new()
        {
            ["a row, under a lock"] = await CommitAsync("locked=true&row=true"),
            ["a row and its announcement"] = await CommitAsync("row=true&publish=true"),
            ["a row and its announcement, under a lock"] = await CommitAsync("locked=true&row=true&publish=true"),
            ["an announcement alone"] = await CommitAsync("publish=true"),
            ["a row and its announcement, the commit refused by PostgreSQL"] = await CommitAsync("row=true&publish=true", refused: true),
            ["the same under a lock"] = await CommitAsync("locked=true&row=true&publish=true", refused: true),
            ["a row and its announcement, committed again after a refused commit"] = await CommitAsync("row=true&publish=true&again=true", refused: true),
            ["events, a row and an announcement"] = await CommitAsync("events=true&row=true&publish=true"),
            ["events, a row written by a statement and an announcement, under a lock"] = await CommitAsync("locked=true&events=true&sql=true&publish=true"),
            ["events and an announcement, under a lock"] = await CommitAsync("locked=true&events=true&publish=true"),
            ["events and a row"] = await CommitAsync("events=true&row=true"),
            ["events and a row, the row's commit refused by PostgreSQL"] = await CommitAsync("events=true&row=true", refused: true),
        };

        string.Join('\n', observed.Select(entry => $"{entry.Key} -> {entry.Value}")).ShouldBe(
            """
            a row, under a lock -> 204: events 0, rows 1, announcements 0
            a row and its announcement -> 204: events 0, rows 1, announcements 1
            a row and its announcement, under a lock -> 204: events 0, rows 1, announcements 1
            an announcement alone -> 204: events 0, rows 0, announcements 1
            a row and its announcement, the commit refused by PostgreSQL -> 500: events 0, rows 0, announcements 0
            the same under a lock -> 500: events 0, rows 0, announcements 0
            a row and its announcement, committed again after a refused commit -> 204: events 0, rows 1, announcements 1
            events, a row and an announcement -> 500: events 0, rows 0, announcements 0
            events, a row written by a statement and an announcement, under a lock -> 500: events 0, rows 0, announcements 0
            events and an announcement, under a lock -> 204: events 1, rows 0, announcements 1
            events and a row -> 204: events 1, rows 1, announcements 0
            events and a row, the row's commit refused by PostgreSQL -> 500: events 1, rows 0, announcements 0
            """);

        // Stored is not yet sent: each announcement that was stored arrives, once.
        const int Announced = 5;
        var received = "[]";
        for (var attempt = 0; attempt < 120 && received.Split(',').Length < Announced; attempt++)
        {
            await Task.Delay(500, TestContext.Current.CancellationToken);
            using var response = await host.GetAsync("/shipping/received");
            received = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        }

        received.Split(',').Distinct().Count().ShouldBe(Announced, received);
        received.Split(',').Length.ShouldBe(Announced, received);
    }
}
