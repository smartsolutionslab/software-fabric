using System.Text.Json.Nodes;
using Fabric.Core.Generation;

namespace Fabric.Packs.Tests;

/// <summary>
/// Every module a project adds starts with one sample record (#734, the owner's decision (b)): a <c>Sample</c> with a
/// name, created by <c>POST /&lt;module&gt;/samples</c>, listed a page at a time by <c>GET /&lt;module&gt;/samples</c> and
/// read back by <c>GET /&lt;module&gt;/samples/{id}</c>, built the way the module's style builds anything. It is there to
/// be renamed or deleted, and AGENTS.md says how.
/// </summary>
public sealed class ModuleSampleTests
{
    private const string Module = "src/Modules/Billing/";
    private const string Domain = Module + "Billing.Domain/Samples/";
    private const string Application = Module + "Billing.Application/";
    private const string Infrastructure = Module + "Billing.Infrastructure/";
    private const string Migration = Infrastructure + "Migrations/20261118000000_CreateSamples.cs";
    private const string Snapshot = Infrastructure + "Migrations/BillingModelSnapshot.cs";
    private const string Endpoints = Module + "Billing.Api/Endpoints/SampleEndpoints.cs";

    /// <summary>
    /// The use cases, endpoints and tests every style gives a module: only what is behind them differs. The create
    /// command answers the new sample's id, under strict depth as the module's identifier, elsewhere as a <c>Guid</c>.
    /// </summary>
    [Theory]
    [InlineData("saas-standard-react", "Guid")]
    [InlineData("saas-strict-react", "SampleIdentifier")]
    [InlineData("lean-crud", "Guid")]
    [InlineData("industrial-event-driven-mfe", "Guid")]
    [InlineData("industrial-event-driven-mfe", "Guid", "module.cqrs=logical")]
    [InlineData("industrial-event-driven-mfe", "Guid", "module.event-store=kurrentdb", "module.cqrs=logical")]
    public void Every_module_style_gives_a_new_module_a_sample_its_create_command_its_paged_list_and_its_endpoints(string profile, string answered, params string[] overrides)
    {
        var files = WithBilling(profile, overrides);

        files.Keys.ShouldContain(Domain + "Sample.cs");
        files[Application + "Commands/CreateSample/CreateSample.cs"].ShouldContain("public sealed record CreateSample(");
        files[Application + "Commands/CreateSample/CreateSampleHandler.cs"].ShouldContain($"ICommandHandler<CreateSample, Result<{answered}, ApiError>>");
        files[Application + "Queries/ListSamples/ListSamples.cs"].ShouldContain("public sealed record ListSamples(\n    Page Page,\n    PageSize PageSize) : IQuery<Result<PagedResult<BillingSampleDto>, ApiError>>;");
        files[Application + "Queries/GetSample/GetSampleHandler.cs"].ShouldContain("SampleFailures.NotFound(");
        files[Application + "DTOs/SampleMappings.cs"].ShouldContain("public BillingSampleDto ToDto()");
        files[Endpoints].ShouldContain("endpoints.MapPost(\n            \"/samples\",\n");
        files[Endpoints].ShouldContain("endpoints.MapGet(\n            \"/samples\",\n            async (Page? page, PageSize? pageSize, ");
        files[Endpoints].ShouldContain($"endpoints.MapGet(\n            \"/samples/{(profile == "lean-crud" ? "{id:guid}" : "{id}")}\",\n");
        files[Endpoints].ShouldContain(answered == "Guid"
            ? ".ToCreatedHttpResult(Location)"
            : ".ToCreatedHttpResult(\n                    id => id.Value,\n                    Location)");
        files.Keys.ShouldContain("tests/Modules/Billing.Tests/Samples/CreateSampleTests.cs");
        files.Keys.ShouldContain("tests/Modules/Billing.Tests/Samples/ListSamplesTests.cs");
        files.Keys.ShouldContain("tests/Integration.Tests/BillingSamplesTests.cs");
    }

    [Theory]
    [InlineData("saas-standard-react", "light")]
    [InlineData("saas-strict-react", "strict")]
    public void Under_ddd_a_sample_is_an_aggregate_root_with_a_typed_id_whose_creation_raises_an_event_nothing_reacts_to_yet(string profile, string depth)
    {
        var files = WithBilling(profile);

        files[Domain + "Sample.cs"].ShouldContain("public sealed class Sample : AggregateRoot<SampleIdentifier>");
        files[Domain + "Sample.cs"].ShouldNotContain("{ get; set; }");
        files[Domain + "Events/SampleCreated.cs"].ShouldContain("[DeliberatelyUnhandled(");
        files[Application + "Commands/CreateSample/CreateSampleHandler.cs"].ShouldContain("IBillingUnitOfWork");
        files[Application + "ISampleStore.cs"].ShouldContain("public interface ISampleStore");
        files[Infrastructure + "SampleStore.cs"].ShouldContain("public sealed class SampleStore(BillingDbContext context) : ISampleStore");
        if (depth == "strict")
        {
            files[Domain + "SampleIdentifier.cs"].ShouldContain("public sealed record SampleIdentifier : IValueObject<Guid>");
            files[Domain + "SampleName.cs"].ShouldContain("public sealed record SampleName : IValueObject<string>");
        }
        else
        {
            files[Domain + "SampleIdentifier.cs"].ShouldContain("public sealed record SampleIdentifier\n");
            files[Domain + "SampleName.cs"].ShouldContain("public sealed record SampleName\n");
        }
    }

    [Fact]
    public void Under_crud_a_sample_is_a_plain_entity_and_the_use_case_checks_its_name()
    {
        var files = WithBilling("lean-crud");

        files[Domain + "Sample.cs"].ShouldContain("public sealed class Sample\n");
        files.Keys.ShouldNotContain(Domain + "SampleIdentifier.cs");
        files[Application + "Commands/CreateSample/CreateSampleHandler.cs"].ShouldContain("SampleFailures.InvalidName(");
    }

    /// <summary>Physical CQRS: the query reads a Marten projection of the sample's events, never the aggregate.</summary>
    [Fact]
    public void Under_event_sourced_with_physical_cqrs_the_list_reads_a_projection_of_the_samples_events()
    {
        var files = WithBilling("industrial-event-driven-mfe");

        files[Domain + "Sample.cs"].ShouldContain("public sealed class Sample : EventSourcedAggregate<SampleIdentifier>");
        files[Domain + "Sample.cs"].ShouldContain("private void Apply(SampleCreated created)");
        files[Application + "ReadModels/SampleSummary.cs"].ShouldContain("public sealed class SampleSummary");
        files[Infrastructure + "Projections/SampleSummaryProjection.cs"].ShouldContain("SingleStreamProjection<SampleSummary, Guid>");
        files[Application + "Queries/ListSamples/ListSamplesHandler.cs"].ShouldContain("IBillingReadModels");
        files.Keys.ShouldNotContain(Migration);
    }

    /// <summary>
    /// Logical CQRS: as the dashboards module does (#608), the command writes the samples' table right after it stores
    /// the sample's events, on Marten and on KurrentDB, and the queries read that table.
    /// </summary>
    [Theory]
    [InlineData("marten")]
    [InlineData("kurrentdb")]
    public void Under_event_sourced_with_logical_cqrs_the_command_writes_a_table_the_queries_read(string store)
    {
        var files = WithBilling("industrial-event-driven-mfe", $"module.event-store={store}", "module.cqrs=logical");

        var handler = files[Application + "Commands/CreateSample/CreateSampleHandler.cs"];
        handler.IndexOf("samples.SaveAsync(sample, cancellationToken)", StringComparison.Ordinal)
            .ShouldBeLessThan(handler.IndexOf("summaries.RecordAsync(sample, cancellationToken)", StringComparison.Ordinal));
        files[Migration].ShouldContain("name: \"sample_summaries\"");
        files.Keys.ShouldNotContain(Infrastructure + "Projections/SampleSummaryProjection.cs");
    }

    /// <summary>
    /// On Marten the sample's events and its messages commit together (#924): SaveAsync only stages, so the command ends
    /// with the unit of work's commit under physical CQRS too, and the module's unit of work is the event store's.
    /// </summary>
    [Theory]
    [InlineData("industrial-event-driven-mfe")]
    [InlineData("industrial-event-driven-mfe", "module.cqrs=logical")]
    [InlineData("industrial-event-driven-mfe", "backend.bus.transport=none")]
    [InlineData("industrial-event-driven-mfe", "backend.bus.transport=rabbitmq")]
    public void On_marten_the_samples_command_ends_with_the_unit_of_works_commit_which_is_the_event_stores(string profile, params string[] overrides)
    {
        var files = WithBilling(profile, overrides);

        var handler = files[Application + "Commands/CreateSample/CreateSampleHandler.cs"];
        handler.ShouldContain("IBillingUnitOfWork unitOfWork");
        handler.IndexOf("samples.SaveAsync(sample, cancellationToken)", StringComparison.Ordinal)
            .ShouldBeLessThan(handler.IndexOf("unitOfWork.CommitAsync(cancellationToken)", StringComparison.Ordinal));
        files.Keys.ShouldNotContain(Infrastructure + "BillingUnitOfWork.cs");
        files[Infrastructure + "EventStore/BillingUnitOfWork.cs"].ShouldContain(": MartenUnitOfWork<BillingDbContext>(");
        files[Infrastructure + "EventStore/IBillingEventStore.cs"].ShouldContain("public interface IBillingEventStore : IDocumentStore;");
        files["AGENTS.md"].ShouldNotContain("Save the aggregate before publishing");
    }

    /// <summary>
    /// On Marten <c>SaveAsync</c> and <c>PublishAsync</c> only stage (#924), so a use case that calls either without the
    /// unit of work's commit stores nothing in production, although an in-memory store in its tests keeps the save: the
    /// generated project's architecture tests fail it, naming the type, in the Application project and in the Api. A call
    /// counts however it is written: null-conditional, as a method group, in a local function or in another declaration
    /// of a partial type ("CommittedAnnouncer" covers the committing ones).
    /// </summary>
    [Fact]
    public void On_marten_a_handler_that_stages_without_committing_fails_the_architecture_tests_naming_it()
    {
        using var project = new GeneratedProject("industrial-event-driven-mfe");
        project.AddModule("billing");
        var handler = Path.Combine(project.ProjectDirectory, "src", "Modules", "Billing", "Billing.Application", "Commands", "CreateSample", "CreateSampleHandler.cs");
        var source = File.ReadAllText(handler);
        source.ShouldContain("        await unitOfWork.CommitAsync(cancellationToken);\n");
        project.Write(Application + "Commands/CreateSample/CreateSampleHandler.cs", source.Replace("        await unitOfWork.CommitAsync(cancellationToken);\n", "        _ = unitOfWork;\n", StringComparison.Ordinal));
        project.Write(Application + "SampleAnnouncer.cs", """
            namespace Shop.Modules.Billing.Application;

            public sealed class SampleAnnouncer(IBillingUnitOfWork unitOfWork)
            {
                public Task AnnounceAsync(Shop.Contracts.IntegrationEvent announcement) => unitOfWork.PublishAsync(announcement);
            }
            """);
        project.Write(Application + "CommittedAnnouncer.cs", """
            namespace Shop.Modules.Billing.Application;

            public sealed partial class CommittedAnnouncer(IBillingUnitOfWork unitOfWork)
            {
                public async Task AnnounceAsync(Shop.Contracts.IntegrationEvent announcement)
                {
                    await unitOfWork.PublishAsync(announcement);
                    await FinishAsync(CancellationToken.None);
                }
            }
            """);
        project.Write(Application + "CommittedAnnouncer.Commit.cs", """
            namespace Shop.Modules.Billing.Application;

            public sealed partial class CommittedAnnouncer
            {
                private Task FinishAsync(CancellationToken cancellationToken) => unitOfWork.CommitAsync(cancellationToken);
            }
            """);
        project.Write(Application + "OptionalAnnouncer.cs", """
            namespace Shop.Modules.Billing.Application;

            public sealed class OptionalAnnouncer(IBillingUnitOfWork? unitOfWork)
            {
                public Task AnnounceAsync(Shop.Contracts.IntegrationEvent announcement) =>
                    unitOfWork?.PublishAsync(announcement) ?? Task.CompletedTask;
            }
            """);
        project.Write(Application + "OptionallyCommittedAnnouncer.cs", """
            namespace Shop.Modules.Billing.Application;

            public sealed class OptionallyCommittedAnnouncer(IBillingUnitOfWork unitOfWork)
            {
                public async Task AnnounceAsync(Shop.Contracts.IntegrationEvent announcement)
                {
                    await unitOfWork.PublishAsync(announcement);
                    await (Committer()?.CommitAsync(CancellationToken.None) ?? Task.CompletedTask);
                }

                private IBillingUnitOfWork? Committer() => unitOfWork;
            }
            """);
        project.Write(Application + "DeferredAnnouncer.cs", """
            namespace Shop.Modules.Billing.Application;

            public sealed class DeferredAnnouncer(IBillingUnitOfWork unitOfWork)
            {
                public Func<Shop.Contracts.IntegrationEvent, Task> Announce => unitOfWork.PublishAsync;
            }
            """);
        project.Write(Application + "LocallyCommittedAnnouncer.cs", """
            namespace Shop.Modules.Billing.Application;

            public sealed class LocallyCommittedAnnouncer(IBillingUnitOfWork unitOfWork)
            {
                public async Task AnnounceAsync(Shop.Contracts.IntegrationEvent announcement)
                {
                    await unitOfWork.PublishAsync(announcement);
                    await FinishAsync();

                    Task FinishAsync() => unitOfWork.CommitAsync(CancellationToken.None);
                }
            }
            """);
        project.Write(Module + "Billing.Api/AnnouncingEndpointHelper.cs", """
            using Shop.Modules.Billing.Application;

            namespace Shop.Modules.Billing.Api;

            public sealed class AnnouncingEndpointHelper(IBillingUnitOfWork unitOfWork)
            {
                public Task AnnounceAsync(Shop.Contracts.IntegrationEvent announcement) => unitOfWork.PublishAsync(announcement);
            }
            """);
        project.Build();

        var (exitCode, output) = project.Test("tests/Architecture.Tests/Architecture.Tests.csproj");

        exitCode.ShouldNotBe(0, output);
        output.ShouldContain("Rule_holds(rule: \"MartenWritesAreCommitted\")", customMessage: output);
        output.ShouldContain("src/Modules/Billing/Billing.Application/Commands/CreateSample/CreateSampleHandler.cs: CreateSampleHandler calls SaveAsync but never CommitAsync", customMessage: output);
        output.ShouldContain("src/Modules/Billing/Billing.Application/SampleAnnouncer.cs: SampleAnnouncer calls PublishAsync but never CommitAsync", customMessage: output);
        output.ShouldNotContain("CommittedAnnouncer", customMessage: output);
        output.ShouldContain("src/Modules/Billing/Billing.Application/OptionalAnnouncer.cs: OptionalAnnouncer calls PublishAsync but never CommitAsync", customMessage: output);
        output.ShouldContain("src/Modules/Billing/Billing.Application/DeferredAnnouncer.cs: DeferredAnnouncer calls PublishAsync but never CommitAsync", customMessage: output);
        output.ShouldContain("src/Modules/Billing/Billing.Api/AnnouncingEndpointHelper.cs: AnnouncingEndpointHelper calls PublishAsync but never CommitAsync", customMessage: output);
    }

    /// <summary>
    /// An aggregate store over a module's Marten store that does not stage through <c>MartenAggregateStore</c> would store
    /// outside the unit of work's transaction, or stage where no commit reads: the host refuses to start, naming it.
    /// </summary>
    [Fact]
    public async Task On_marten_an_aggregate_store_that_does_not_stage_with_the_unit_of_work_stops_the_host_naming_it()
    {
        using var project = new GeneratedProject(
            "lean-crud",
            "module.style=event-sourced",
            "module.event-store=marten",
            "module.cqrs=logical",
            "backend.bus.transport=none");
        project.AddModule("billing");
        project.Write(Infrastructure + "EventStore/DirectArchiveStore.cs", """
            using Marten;
            using Shop.BuildingBlocks.EventSourcing;

            namespace Shop.Modules.Billing.Infrastructure.EventStore;

            public sealed class DirectArchiveStore(IBillingEventStore store) : IAggregateStore
            {
                public Task<Option<TAggregate>> LoadAsync<TAggregate>(
                    IAggregateIdentifier id,
                    CancellationToken cancellationToken)
                    where TAggregate : class, IEventSourced => Task.FromResult(Option<TAggregate>.None);

                public async Task SaveAsync(
                    IEventSourced aggregate,
                    CancellationToken cancellationToken)
                {
                    await using var session = store.LightweightSession();
                    session.Events.Append(aggregate.Id.Value, [.. aggregate.PendingEvents]);
                    await session.SaveChangesAsync(cancellationToken);
                }
            }
            """);
        project.Build();

        using var host = project.StartHost(new Dictionary<string, string>
        {
            ["ConnectionStrings__database"] = "Host=127.0.0.1;Port=1;Database=postgres;Username=postgres;Password=unused",
            ["Authentication__Authority"] = "http://127.0.0.1:1/realms/shop",
        });

        var stopped = await Should.ThrowAsync<InvalidOperationException>(() => host.GetAsync("/alive"));
        stopped.Message.ShouldContain("DirectArchiveStore implements IAggregateStore over the module's Marten store without deriving from MartenAggregateStore", customMessage: stopped.Message);
    }

    /// <summary>
    /// The aggregate store's contract is one interface for every module, whichever event store each module has, so it says
    /// when <c>SaveAsync</c> stores the events and when a concurrent save fails it on both.
    /// </summary>
    [Theory]
    [InlineData("marten")]
    [InlineData("kurrentdb")]
    public void The_aggregate_stores_contract_says_when_saveasync_stores_on_each_event_store(string store)
    {
        var files = WithBilling("industrial-event-driven-mfe", $"module.event-store={store}", "module.cqrs=logical");

        var contract = files["src/BuildingBlocks.EventSourcing/IAggregateStore.cs"];
        contract.ShouldContain("On Marten it only stages them: the module's unit of work stores them in");
        contract.ShouldContain("CommitAsync, which fails if another save appended to the stream since the aggregate was loaded.");
        contract.ShouldContain("On KurrentDB it");
        contract.ShouldContain("appends them to the stream at once, and fails then if another save appended to it since it was loaded.");
        contract.ShouldNotContain("Appends the aggregate's pending events to its stream; fails");
    }

    /// <summary>KurrentDB has no transaction to share: its SaveAsync stores at once, and its module keeps the bus's unit of work.</summary>
    [Fact]
    public void On_kurrentdb_the_module_keeps_the_buses_unit_of_work_and_the_docs_say_saveasync_stores_at_once()
    {
        var files = WithBilling("industrial-event-driven-mfe", "module.event-store=kurrentdb", "module.cqrs=logical");

        files.Keys.ShouldContain(Infrastructure + "BillingUnitOfWork.cs");
        files.Keys.ShouldNotContain(Infrastructure + "EventStore/BillingUnitOfWork.cs");
        files["AGENTS.md"].ShouldContain("`SaveAsync` stores the events at once");
    }

    [Theory]
    [InlineData("saas-standard-react", true)]
    [InlineData("lean-crud", false)]
    public void The_migration_creates_the_samples_table_in_the_modules_schema_with_the_tenant_column_only_under_tenancy_column(string profile, bool tenantColumn)
    {
        var files = WithBilling(profile);

        files[Migration].ShouldContain("name: \"samples\",\n            schema: \"billing\"");
        files[Migration].ShouldContain("type: \"character varying(100)\"");
        files[Migration].Contains("TenantId", StringComparison.Ordinal).ShouldBe(tenantColumn);
        files[Snapshot].ShouldContain("partial class BillingModelSnapshot : ModelSnapshot");
    }

    /// <summary>A module's schema is its name with underscores for hyphens, as its DbContext names it; the route keeps the hyphen.</summary>
    [Fact]
    public void A_hyphenated_modules_sample_table_is_in_the_schema_its_context_uses()
    {
        var addition = Generator.AddModule(Repository.Catalog, Repository.GeneratorPacks, Record("saas-standard-react", []), "order-handling", []);
        addition.Errors.ShouldBeEmpty();
        var files = addition.Created.ToDictionary(file => file.Path, file => file.Content);
        const string Migrations = "src/Modules/OrderHandling/OrderHandling.Infrastructure/Migrations/";

        files[Migrations + "20261118000000_CreateSamples.cs"].ShouldContain("schema: \"order_handling\"");
        files[Migrations + "20261118000000_CreateSamples.cs"].ShouldNotContain("\"order-handling\"");
        files[Migrations + "OrderHandlingModelSnapshot.cs"].ShouldContain(".HasDefaultSchema(\"order_handling\")");
        addition.OpenApi!.Paths.Select(path => path.Key).ShouldContain("/order-handling/samples");
    }

    [Fact]
    public void On_sql_server_the_migration_uses_sql_servers_column_types()
    {
        var files = WithBilling("lean-crud", "backend.database=sqlserver");

        files[Migration].ShouldContain("type: \"uniqueidentifier\"");
        files[Migration].ShouldContain("type: \"nvarchar(100)\"");
        files[Snapshot].ShouldContain("SqlServerModelBuilderExtensions");
    }

    [Fact]
    public void With_authorization_creating_a_sample_needs_the_modules_manage_policy_and_listing_one_only_a_signed_in_user()
    {
        var files = WithBilling("saas-standard-react", "backend.authorization=roles");

        files[Endpoints].ShouldContain(".RequireAuthorization(BillingPolicyNames.Manage)");
        files["tests/Integration.Tests/BillingSamplesTests.cs"].ShouldContain("\"visitor\"");
        WithBilling("saas-standard-react")[Endpoints].ShouldNotContain("RequireAuthorization");
    }

    /// <summary>The modules a pack brings come with use cases of their own; the sample is for the modules a project adds.</summary>
    [Theory]
    [InlineData("dashboards")]
    [InlineData("assistant")]
    public void A_module_a_pack_brings_has_its_own_use_cases_and_no_sample(string module)
    {
        var files = Generate("saas-ai-react");
        var name = char.ToUpperInvariant(module[0]) + module[1..];

        files.Keys.ShouldContain($"src/Modules/{name}/{name}.Api/{name}Module.cs");
        files.Keys.Where(path => path.Contains($"/{name}", StringComparison.Ordinal) && path.Contains("Sample", StringComparison.Ordinal)).ShouldBeEmpty();
        Paths(files).ShouldNotContain($"/{module}/samples");
    }

    /// <summary>The frontend's copy of the OpenAPI document, and so its generated client, describes every module's sample.</summary>
    [Theory]
    [InlineData("saas-standard-react")]
    [InlineData("saas-standard-vue")]
    [InlineData("lean-crud")]
    [InlineData("industrial-event-driven-mfe")]
    public void A_new_modules_sample_endpoints_and_schemas_go_into_the_frontends_openapi_document(string profile)
    {
        var addition = Generator.AddModule(Repository.Catalog, Repository.GeneratorPacks, Record(profile, []), "billing", []);

        addition.Errors.ShouldBeEmpty();
        addition.OpenApi.ShouldNotBeNull();
        addition.OpenApi.Paths.Select(path => path.Key).ShouldBe(["/billing/samples", "/billing/samples/{id}"]);
        addition.OpenApi.Schemas.Select(schema => schema.Key).ShouldBe(["CreateBillingSampleRequest", "PagedResultOfBillingSampleDto", "BillingSampleDto"], ignoreOrder: true);
        var samples = addition.OpenApi.Paths[0].Value;
        samples["get"].ShouldNotBeNull();
        samples["post"]!["responses"]!["201"].ShouldNotBeNull();
    }

    [Fact]
    public void Without_an_identity_provider_the_document_still_describes_the_samples()
    {
        var addition = Generator.AddModule(Repository.Catalog, Repository.GeneratorPacks, Record("lean-crud", ["backend.auth=none"]), "billing", []);

        addition.Errors.ShouldBeEmpty();
        addition.OpenApi.ShouldNotBeNull();
        addition.OpenApi.Paths.Select(path => path.Key).ShouldBe(["/billing/samples", "/billing/samples/{id}"]);
    }

    [Fact]
    public void Agents_md_says_the_sample_is_there_to_be_renamed_or_deleted_and_how()
    {
        var agents = Generate("saas-standard-react")["AGENTS.md"];

        agents.ShouldContain("## Module sample");
        agents.ShouldContain("`Sample`");
        agents.ShouldContain("`20261118000000_CreateSamples`");
    }

    private static Dictionary<string, string> WithBilling(string profile, params string[] overrides)
    {
        var record = Record(profile, overrides);
        var addition = Generator.AddModule(Repository.Catalog, Repository.GeneratorPacks, record, "billing", []);
        addition.Errors.ShouldBeEmpty();
        var files = Generate(profile, overrides);
        foreach (var file in addition.Created)
        {
            files[file.Path] = file.Content;
        }

        return files;
    }

    private static FabricRecord Record(string profile, string[] overrides) =>
        FabricFile.Read(new StringReader(Generate(profile, overrides)[FabricFile.FileName]), FabricFile.FileName);

    private static Dictionary<string, string> Generate(string profile, params string[] overrides)
    {
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", profile, overrides);
        generated.Errors.ShouldBeEmpty();
        return generated.Files.ToDictionary(file => file.Path, file => file.Content);
    }

    private static List<string> Paths(Dictionary<string, string> files) =>
        [.. JsonNode.Parse(files["web/app/openapi.json"])!["paths"]!.AsObject().Select(path => path.Key)];
}
