using System.Globalization;
using System.Net;

namespace Fabric.Packs.Tests;

/// <summary>
/// module.event-store marten (#924): an event-sourced module's events and the integration events announcing them commit
/// in one transaction, over every bus transport. <c>SaveAsync</c> only stages the events; the unit of work's
/// <c>CommitAsync</c> commits them with the messages, so a request that fails before its commit stores nothing and sends
/// nothing, a commit the event store refuses sends nothing, and a commit that succeeds sends its event once.
/// </summary>
[Collection(DockerPorts.Name)]
public sealed class EventStoreOutboxTests
{
    private const string Profile = "lean-crud";
    private const string DatabasePassword = "fabric-tests";

    private const string Invoice = """
        using Shop.BuildingBlocks.EventSourcing;

        namespace Shop.Modules.Billing.Domain.Invoices;

        public sealed record InvoiceIdentifier(Guid Value) : IAggregateIdentifier;

        public sealed record InvoiceIssued(Guid Invoice, decimal Amount) : IDomainEvent;

        public sealed record InvoiceAmended(decimal Amount) : IDomainEvent;

        public sealed class Invoice : EventSourcedAggregate<InvoiceIdentifier>
        {
            private Invoice()
            {
            }

            public decimal Amount { get; private set; }

            public static Invoice Issue(InvoiceIdentifier id, decimal amount)
            {
                Ensure.That(id).IsNotNull();

                var invoice = new Invoice();
                invoice.Raise(new InvoiceIssued(id.Value, amount));
                return invoice;
            }

            public void Amend(decimal amount) => Raise(new InvoiceAmended(amount));

            private void Apply(InvoiceIssued issued)
            {
                Id = new InvoiceIdentifier(issued.Invoice);
                Amount = issued.Amount;
            }

            private void Apply(InvoiceAmended amended) => Amount = amended.Amount;
        }
        """;

    /// <summary>
    /// Issues an invoice without looking for it first, stages its events, publishes the event announcing it, and commits;
    /// with <c>?fail=true</c> it throws between the publish and the commit, as a handler that fails late would; with
    /// <c>?retry=true</c> its first commit fails (cancelled) and it commits again on the same unit of work; with
    /// <c>?publish=false</c> it publishes nothing; with <c>?ledger=true</c> it stages through <c>IInvoiceLedger</c>, another
    /// Application interface the module's aggregate store implements; with <c>?archive=true</c> it stages through
    /// <c>IInvoiceArchive</c>, which a second adapter over the module's store implements; with <c>?interleave=true</c> it
    /// saves the new invoice through the generated adapter, an amendment through the second and another through the first
    /// again, all before one commit; with <c>?unregistered=true</c> it saves through an adapter it creates itself, which no unit
    /// of work commits. <c>GET /invoices/{id}/amount</c> answers the amount its stored events rebuild.
    /// </summary>
    private const string InvoiceEndpoints = """
        using Microsoft.AspNetCore.Builder;
        using Microsoft.AspNetCore.Http;
        using Microsoft.AspNetCore.Routing;
        using Microsoft.Extensions.DependencyInjection;
        using Shop.BuildingBlocks.Api;
        using Shop.Contracts.Billing;
        using Shop.Modules.Billing.Application;
        using Shop.Modules.Billing.Domain.Invoices;

        namespace Shop.Modules.Billing.Api;

        public sealed class InvoiceEndpoints : IEndpoint
        {
            public void Map(IEndpointRouteBuilder endpoints)
            {
                endpoints.MapPost("/invoices/{id}", async (Guid id, bool? fail, bool? retry, bool? publish, bool? ledger, bool? archive, bool? interleave, bool? unregistered, IServiceProvider services, IBillingAggregateStore invoices, IInvoiceLedger invoiceLedger, IInvoiceArchive invoiceArchive, IBillingUnitOfWork unitOfWork, CancellationToken cancellationToken) =>
                {
                    var invoice = Invoice.Issue(new InvoiceIdentifier(id), 42m);
                    if (ledger == true)
                    {
                        await invoiceLedger.RecordAsync(invoice, cancellationToken);
                    }
                    else if (archive == true)
                    {
                        await invoiceArchive.ArchiveAsync(invoice, cancellationToken);
                    }
                    else if (unregistered == true)
                    {
                        var byHand = (IBillingAggregateStore)ActivatorUtilities.CreateInstance(services, invoices.GetType());
                        await byHand.SaveAsync(invoice, cancellationToken);
                    }
                    else if (interleave == true)
                    {
                        await invoices.SaveAsync(invoice, cancellationToken);
                        invoice.Amend(43m);
                        await invoiceArchive.ArchiveAsync(invoice, cancellationToken);
                        invoice.Amend(44m);
                        await invoices.SaveAsync(invoice, cancellationToken);
                    }
                    else
                    {
                        await invoices.SaveAsync(invoice, cancellationToken);
                    }

                    if (publish != false)
                    {
                        await unitOfWork.PublishAsync(new InvoiceIssuedV1(id));
                    }

                    if (fail == true)
                    {
                        throw new InvalidOperationException("The request failed after the publish, before the commit.");
                    }

                    if (retry == true)
                    {
                        using var cancelled = new CancellationTokenSource();
                        await cancelled.CancelAsync();
                        try
                        {
                            await unitOfWork.CommitAsync(cancelled.Token);
                            return Results.Problem("The cancelled commit did not fail.");
                        }
                        catch (OperationCanceledException)
                        {
                        }
                    }

                    await unitOfWork.CommitAsync(cancellationToken);
                    return Results.NoContent();
                }).AllowAnonymous();
                endpoints.MapGet("/invoices/{id}", async (Guid id, IBillingAggregateStore invoices, CancellationToken cancellationToken) =>
                    (await invoices.LoadAsync<Invoice>(new InvoiceIdentifier(id), cancellationToken)).HasValue ? Results.NoContent() : Results.NotFound())
                    .AllowAnonymous();
                endpoints.MapGet("/invoices/{id}/amount", async (Guid id, IBillingAggregateStore invoices, CancellationToken cancellationToken) =>
                    (await invoices.LoadAsync<Invoice>(new InvoiceIdentifier(id), cancellationToken)).Match(invoice => Results.Ok(invoice.Amount), () => Results.NotFound()))
                    .AllowAnonymous();
            }
        }
        """;

    private const string Consumer = """
        using System.Collections.Concurrent;
        using Shop.Contracts.Billing;

        namespace Shop.Modules.Shipping.Application;

        public sealed class InvoiceIssuedConsumer
        {
            public static ConcurrentQueue<Guid> Received { get; } = [];

            public static void Handle(InvoiceIssuedV1 message) => Received.Enqueue(message.InvoiceId);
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
                endpoints.MapGet("/received", () => InvoiceIssuedConsumer.Received.ToArray()).AllowAnonymous();
        }
        """;

    private const string InvoiceLedger = """
        using Shop.Modules.Billing.Domain.Invoices;

        namespace Shop.Modules.Billing.Application;

        public interface IInvoiceLedger
        {
            Task RecordAsync(Invoice invoice, CancellationToken cancellationToken);
        }
        """;

    private const string InvoiceArchive = """
        using Shop.Modules.Billing.Domain.Invoices;

        namespace Shop.Modules.Billing.Application;

        public interface IInvoiceArchive
        {
            Task ArchiveAsync(Invoice invoice, CancellationToken cancellationToken);
        }
        """;

    /// <summary>
    /// A second adapter over the module's store, registered apart from the generated one: its own instance stages. It takes
    /// the store as a plain <c>IDocumentStore</c>, so it derives from <c>MartenAggregateStore</c> over another type than the
    /// module's <c>IBillingEventStore</c>.
    /// </summary>
    private const string InvoiceArchiveStore = """
        using Marten;
        using Shop.BuildingBlocks.EventStore;
        using Shop.Modules.Billing.Application;
        using Shop.Modules.Billing.Domain.Invoices;

        namespace Shop.Modules.Billing.Infrastructure.EventStore;

        public sealed class InvoiceArchiveStore(IDocumentStore store)
            : MartenAggregateStore<IDocumentStore>(store), IInvoiceArchive
        {
            public Task ArchiveAsync(Invoice invoice, CancellationToken cancellationToken) => SaveAsync(invoice, cancellationToken);
        }
        """;

    /// <summary>The generated adapter, implementing a second Application interface over the same staged events.</summary>
    private const string AggregateStore = """
        using Shop.BuildingBlocks.EventStore;
        using Shop.Modules.Billing.Application;
        using Shop.Modules.Billing.Domain.Invoices;

        namespace Shop.Modules.Billing.Infrastructure.EventStore;

        public sealed class BillingAggregateStore(IBillingEventStore store)
            : MartenAggregateStore<IBillingEventStore>(store), IBillingAggregateStore, IInvoiceLedger
        {
            public const string Schema = "billing";

            public Task RecordAsync(Invoice invoice, CancellationToken cancellationToken) => SaveAsync(invoice, cancellationToken);
        }
        """;

    [Theory]
    [InlineData("none")]
    [InlineData("rabbitmq")]
    [InlineData("kafka")]
    [InlineData("azure-service-bus")]
    public async Task An_append_whose_transaction_rolls_back_sends_nothing_and_one_that_commits_sends_its_event_once_even_when_retried(string transport)
    {
        DockerPorts.EnsureRunsAlone();
        using var project = new GeneratedProject(
            Profile,
            "module.style=event-sourced",
            "module.event-store=marten",
            "module.cqrs=logical",
            $"backend.bus.transport={transport}");
        project.AddModule("billing");
        project.AddModule("shipping");
        project.WriteTypes("src/Modules/Billing/Billing.Domain/Invoices", Invoice);
        project.Write("src/Contracts/Billing/InvoiceIssuedV1.cs", """
            namespace Shop.Contracts.Billing;

            public sealed record InvoiceIssuedV1(Guid InvoiceId) : IntegrationEvent;
            """);
        project.Write("src/Modules/Billing/Billing.Application/IInvoiceLedger.cs", InvoiceLedger);
        project.Write("src/Modules/Billing/Billing.Infrastructure/EventStore/BillingAggregateStore.cs", AggregateStore);
        project.Write("src/Modules/Billing/Billing.Application/IInvoiceArchive.cs", InvoiceArchive);
        project.Write("src/Modules/Billing/Billing.Infrastructure/EventStore/InvoiceArchiveStore.cs", InvoiceArchiveStore);
        project.Write("src/Modules/Billing/Billing.Api/InvoiceEndpoints.cs", InvoiceEndpoints);
        project.Write("src/Modules/Shipping/Shipping.Application/InvoiceIssuedConsumer.cs", Consumer);
        project.Write("src/Modules/Shipping/Shipping.Api/Deliveries.cs", Deliveries);
        project.Build();

        using var postgres = Container.Postgres(DatabasePassword);
        using var broker = transport switch
        {
            "rabbitmq" => Container.RabbitMq(),
            "kafka" => Container.Kafka(),
            "azure-service-bus" => Container.ServiceBus(),
            _ => null,
        };
        var environment = new Dictionary<string, string>
        {
            ["ConnectionStrings__database"] = $"Host=127.0.0.1;Port={postgres.Port};Database=postgres;Username=postgres;Password={DatabasePassword}",
        };
        switch (transport)
        {
            case "rabbitmq":
                environment["ConnectionStrings__messaging"] = $"amqp://guest:guest@127.0.0.1:{broker!.Port.ToString(CultureInfo.InvariantCulture)}";
                break;
            case "kafka":
                environment["ConnectionStrings__messaging"] = $"localhost:{broker!.Port.ToString(CultureInfo.InvariantCulture)}";
                break;
            case "azure-service-bus":
                environment["ConnectionStrings__messaging"] = Container.ServiceBusConnectionString(broker!.Port);
                environment["ConnectionStrings__messaging-management"] = Container.ServiceBusConnectionString(broker.ManagementPort!.Value);
                break;
        }

        var (migrateExitCode, migrateOutput) = project.DotNetCommand(environment, $"src/MigrationRunner/bin/Release/{GeneratedProject.TargetFramework}/MigrationRunner.dll");
        migrateExitCode.ShouldBe(0, migrateOutput);

        using var host = project.StartHost(new Dictionary<string, string>(environment)
        {
            ["Authentication__Authority"] = "http://127.0.0.1:1/realms/shop",
        });

        // A request that fails after it published, before its commit: neither its events nor its message are kept.
        var failed = Guid.CreateVersion7();
        using (var response = await host.PostAsync($"/billing/invoices/{failed}?fail=true"))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        }

        using (var response = await host.GetAsync($"/billing/invoices/{failed}"))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.NotFound, "The events of a request that never committed were stored.");
        }

        // A commit succeeds: its event is sent.
        var issued = Guid.CreateVersion7();
        using (var response = await host.PostAsync($"/billing/invoices/{issued}"))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        }

        var received = await ReceivedAsync(host, issued, attempts: 240);
        received.ShouldContain(issued.ToString(), Case.Sensitive, "The event of a committed request never arrived.");

        // A commit the event store refuses (the stream exists) rolls back the message published with it.
        using (var response = await host.PostAsync($"/billing/invoices/{issued}"))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.Conflict, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        }

        // A commit that fails and is retried on the same unit of work commits the staged events with the message, once.
        var retried = Guid.CreateVersion7();
        using (var response = await host.PostAsync($"/billing/invoices/{retried}?retry=true"))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        }

        using (var response = await host.GetAsync($"/billing/invoices/{retried}"))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent, "A retried commit lost the events its failed attempt had staged.");
        }

        received = await ReceivedAsync(host, retried, attempts: 240);
        received.ShouldContain(retried.ToString(), Case.Sensitive, "The event of a retried commit never arrived.");

        // The same without a message: the retry still stores the staged events.
        var retriedQuietly = Guid.CreateVersion7();
        using (var response = await host.PostAsync($"/billing/invoices/{retriedQuietly}?retry=true&publish=false"))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        }

        using (var response = await host.GetAsync($"/billing/invoices/{retriedQuietly}"))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent, "A retried commit without a message lost the events its failed attempt had staged.");
        }

        // Staged through another Application interface of the same store: the unit of work commits those events too.
        var recorded = Guid.CreateVersion7();
        using (var response = await host.PostAsync($"/billing/invoices/{recorded}?ledger=true"))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        }

        using (var response = await host.GetAsync($"/billing/invoices/{recorded}"))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent, "Events staged through another interface of the aggregate store were not committed.");
        }

        // An adapter the container did not create stages where no commit reads: the save fails instead of losing the events.
        var unregistered = Guid.CreateVersion7();
        using (var response = await host.PostAsync($"/billing/invoices/{unregistered}?unregistered=true&publish=false"))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError, "A save through an adapter the container did not create was accepted.");
        }

        using (var response = await host.GetAsync($"/billing/invoices/{unregistered}"))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.NotFound, "A save through an adapter the container did not create was stored.");
        }

        // Staged through a second adapter over the module's store, its own scoped instance: the unit of work commits those too.
        var archived = Guid.CreateVersion7();
        using (var response = await host.PostAsync($"/billing/invoices/{archived}?archive=true"))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        }

        using (var response = await host.GetAsync($"/billing/invoices/{archived}"))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent, "Events staged through a second adapter over the module's store were not committed.");
        }

        received = await ReceivedAsync(host, archived, attempts: 240);
        received.ShouldContain(archived.ToString(), Case.Sensitive, "The event published beside a second adapter's staged events never arrived.");

        // Saves of one stream through two adapters, interleaved before one commit: they commit in the order they were made.
        var interleaved = Guid.CreateVersion7();
        using (var response = await host.PostAsync($"/billing/invoices/{interleaved}?interleave=true&publish=false"))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        }

        using (var response = await host.GetAsync($"/billing/invoices/{interleaved}/amount"))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.OK, "Interleaved saves through two adapters were not committed.");
            (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldBe("44", "Interleaved saves through two adapters were committed out of order.");
        }

        // Long enough for a message that should not exist to arrive: delivery took well under this above.
        await Task.Delay(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        received = await ReceivedAsync(host, issued, attempts: 1);
        Occurrences(received, issued).ShouldBe(1, $"Received: {received}");
        Occurrences(received, retried).ShouldBe(1, $"Received: {received}");
        Occurrences(received, failed).ShouldBe(0, $"Received: {received}");
    }

    private static async Task<string> ReceivedAsync(RunningHost host, Guid invoice, int attempts)
    {
        var received = "[]";
        for (var attempt = 0; attempt < attempts; attempt++)
        {
            received = await (await host.GetAsync("/shipping/received")).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            if (received.Contains(invoice.ToString(), StringComparison.Ordinal))
            {
                break;
            }

            await Task.Delay(500, TestContext.Current.CancellationToken);
        }

        return received;
    }

    private static int Occurrences(string received, Guid invoice) =>
        received.Split(invoice.ToString(), StringSplitOptions.None).Length - 1;
}
