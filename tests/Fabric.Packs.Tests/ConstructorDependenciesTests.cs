namespace Fabric.Packs.Tests;

/// <summary>
/// ADR-0028 (#936): no service locator in generated code. A module's unit of work and DbContext and the metadata of the
/// events it publishes take what they depend on by constructor, for every messaging option, tenancy and event store;
/// <c>NoServices</c> is gone. The rule <c>ServicesComeThroughTheConstructor</c> finds a provider outside <c>Wiring/</c>,
/// <c>Program.cs</c> and the types marked <c>[ResolvesAtRunTime]</c>, never excusing a module's own projects, and ships
/// report-only for one minor release (ADR-0021).
/// </summary>
public sealed class ConstructorDependenciesTests
{
    private const string Rule = "ServicesComeThroughTheConstructor";

    private const string ArchitectureTests = "tests/Architecture.Tests/Architecture.Tests.csproj";

    private static readonly string[] Locators =
    [
        "IServiceProvider",
        "IServiceScopeFactory",
        "GetRequiredService",
        "GetService(",
        "GetService<",
        "RequestServices",
    ];

    /// <summary>Each row is a profile, overrides of its choices and overrides of the module's, separated by spaces.</summary>
    [Theory]
    [InlineData("lean-crud", "", "")]
    [InlineData("saas-standard-react", "", "")]
    [InlineData("saas-standard-react", "backend.tenancy=schema-per-tenant", "")]
    [InlineData("saas-standard-react", "backend.mediator=wolverine backend.auth=entra-id", "")]
    [InlineData("saas-standard-react", "backend.tenancy=none backend.bus.transport=none", "module.style=event-sourced module.event-store=marten")]
    [InlineData("industrial-event-driven-mfe", "", "")]
    [InlineData("industrial-event-driven-mfe", "module.event-store=kurrentdb module.cqrs=logical", "")]
    [InlineData("saas-ai-react", "backend.mcp=server,client", "")]
    [InlineData("saas-ai-react", "backend.tenancy=schema-per-tenant frontend.dashboards=", "")]
    [InlineData("saas-services-vue", "", "")]
    public void No_generated_file_outside_wiring_names_a_service_provider_unless_its_type_is_marked(
        string profile,
        string overrides,
        string moduleOverrides)
    {
        using var project = new GeneratedProject(profile, Split(overrides));
        project.Regenerate(("billing", Split(moduleOverrides)));
        var source = Path.Combine(project.ProjectDirectory, "src");

        File.Exists(Path.Combine(source, "BuildingBlocks", "Persistence", "NoServices.cs")).ShouldBeFalse();
        List<string> locating = [];
        foreach (var path in Directory.EnumerateFiles(source, "*.cs", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(source, path).Replace('\\', '/'))
            .Where(path => !path.StartsWith("AppHost/", StringComparison.Ordinal)
                && !path.Contains("/Wiring/", StringComparison.Ordinal)
                && !path.EndsWith("/Program.cs", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal))
        {
            var text = File.ReadAllText(Path.Combine(source, path));
            var marked = text.Contains("[ResolvesAtRunTime(\"", StringComparison.Ordinal)
                && !path.StartsWith("Modules/", StringComparison.Ordinal);
            // EF Core's own accessor on a context's Database is not the application's provider (ADR-0028).
            // Nor is IChatClient's own member of that name, which a chat client has to declare.
            var read = text
                .Replace("Database.GetService<", "Database.Accessor<", StringComparison.Ordinal)
                .Replace("public object? GetService(", "public object? Member(", StringComparison.Ordinal);
            locating.AddRange(Locators
                .Where(locator => !marked && read.Contains(locator, StringComparison.Ordinal))
                .Select(locator => $"{path}: {locator}"));
            var holdsAProvider = text.Contains("IServiceProvider ", StringComparison.Ordinal) || text.Contains("(IServiceProvider", StringComparison.Ordinal);
            if (marked && holdsAProvider)
            {
                locating.Add($"{path}: a marked type still holds an IServiceProvider");
            }
        }

        locating.ShouldBeEmpty();
    }

    [Fact]
    public void A_module_s_context_takes_the_one_dependencies_type_whatever_the_project_chose()
    {
        const string expected = """
            public sealed class BillingDbContext(
                DbContextOptions<BillingDbContext> options,
                ModuleDbContextDependencies dependencies)
                : ModuleDbContext(
                    options,
                    dependencies,
                    Schema)
            """;
        List<string> contexts = [];
        foreach (var (profile, overrides) in new[]
        {
            ("lean-crud", string.Empty),
            ("saas-standard-react", string.Empty),
            ("saas-standard-react", "backend.tenancy=schema-per-tenant"),
            ("saas-services-vue", string.Empty),
        })
        {
            using var project = new GeneratedProject(profile, Split(overrides));
            project.AddModule("billing");
            var context = Read(project, "src/Modules/Billing/Billing.Infrastructure/Persistence/BillingDbContext.cs");
            context.ShouldContain(expected, customMessage: profile);
            contexts.Add(context);
            Read(project, "src/Modules/Billing/Billing.Infrastructure/Persistence/BillingDbContextFactory.cs")
                .ShouldContain("ModuleDbContextDependencies.ForDesignTime()", customMessage: profile);
        }

        // The file a module owns is the same for every choice that gives a context a dependency, so changing one leaves it alone.
        contexts.Distinct(StringComparer.Ordinal).ShouldHaveSingleItem();
    }

    [Fact]
    public void The_dependencies_of_a_context_are_what_the_chosen_packs_contribute()
    {
        using var crud = new GeneratedProject("lean-crud");
        Read(crud, "src/BuildingBlocks/Persistence/ModuleDbContextDependencies.cs")
            .ShouldContain("public sealed record ModuleDbContextDependencies()");

        using var column = new GeneratedProject("saas-standard-react");
        var dependencies = Read(column, "src/BuildingBlocks/Persistence/ModuleDbContextDependencies.cs");
        dependencies.ShouldContain("Shop.BuildingBlocks.Tenancy.ITenantContext Tenants");
        dependencies.ShouldContain("Shop.BuildingBlocks.DomainEvents.DomainEventDispatch DomainEvents");
        Read(column, "src/BuildingBlocks/Persistence/ModuleDbContext.cs").ShouldContain("Dependencies.DomainEvents");

        using var schemas = new GeneratedProject("saas-standard-react", "backend.tenancy=schema-per-tenant");
        dependencies = Read(schemas, "src/BuildingBlocks/Persistence/ModuleDbContextDependencies.cs");
        dependencies.ShouldContain("Shop.BuildingBlocks.Tenancy.ITenantContext Tenants");
        dependencies.ShouldContain("Microsoft.Extensions.Configuration.IConfiguration Configuration");
    }

    [Fact]
    public void A_unit_of_work_takes_its_context_or_outbox_and_the_event_metadata_by_constructor()
    {
        using var wolverine = new GeneratedProject("saas-standard-react");
        wolverine.AddModule("billing");
        Read(wolverine, "src/Modules/Billing/Billing.Infrastructure/BillingUnitOfWork.cs").ShouldContain("""
            public sealed class BillingUnitOfWork(
                IDbContextOutbox<BillingDbContext> outbox,
                IntegrationEventMetadata metadata)
                : ModuleUnitOfWork<BillingDbContext>(
                    outbox,
                    metadata),
                IBillingUnitOfWork;
            """);
        var metadata = Read(wolverine, "src/BuildingBlocks/Messaging/IntegrationEventMetadata.cs");
        metadata.ShouldContain("public sealed class IntegrationEventMetadata(");
        metadata.ShouldContain("TimeProvider time,");
        metadata.ShouldContain("ITenantContext tenants)");
        metadata.ShouldContain("public IntegrationEvent Fill(IntegrationEvent integrationEvent)");

        using var inProcess = new GeneratedProject("lean-crud");
        inProcess.AddModule("billing");
        Read(inProcess, "src/Modules/Billing/Billing.Infrastructure/BillingUnitOfWork.cs").ShouldContain("""
            public sealed class BillingUnitOfWork(
                BillingDbContext context,
                IntegrationEventMetadata metadata,
                OutboxSignal signal)
                : ModuleUnitOfWork<BillingDbContext>(
                    context,
                    metadata,
                    signal),
                IBillingUnitOfWork;
            """);
        Read(inProcess, "src/BuildingBlocks/Messaging/IntegrationEventMetadata.cs")
            .ShouldContain("public sealed class IntegrationEventMetadata(TimeProvider time)");

        using var marten = new GeneratedProject("industrial-event-driven-mfe");
        marten.AddModule("billing");
        Read(marten, "src/Modules/Billing/Billing.Infrastructure/EventStore/BillingUnitOfWork.cs").ShouldContain("""
            public sealed class BillingUnitOfWork(
                BillingDbContext context,
                IBillingAggregateStore aggregates,
                IntegrationEventMetadata metadata,
                IWolverineRuntime runtime)
                : MartenUnitOfWork<BillingDbContext>(
                    context,
                    aggregates,
                    metadata,
                    runtime),
                IBillingUnitOfWork;
            """);
    }

    /// <summary>
    /// Every dependency is registered where a module's services are: the module's own test builds its container with
    /// ValidateOnBuild, so a unit of work or context whose constructor asks for something nobody registered fails there, and
    /// no longer at its first use. The design-time factory builds a context without the application, and the rule holds.
    /// </summary>
    [Theory]
    [InlineData("saas-standard-react", "")]
    [InlineData("lean-crud", "")]
    [InlineData("saas-standard-react", "backend.tenancy=schema-per-tenant backend.mediator=wolverine")]
    public void A_generated_project_builds_meets_the_rule_and_resolves_every_module_service(
        string profile,
        string overrides)
    {
        using var project = new GeneratedProject(profile, Split(overrides));
        project.AddModule("billing");
        File.Exists(Path.Combine(project.ProjectDirectory, "tests", "Architecture.Tests", "Rules", $"{Rule}.cs")).ShouldBeTrue();
        project.Write("tests/Modules/Billing.Tests/DesignTimeContextTests.cs", """
            using Microsoft.EntityFrameworkCore;
            using Shop.Modules.Billing.Infrastructure.Persistence;

            namespace Shop.Modules.Billing.Tests;

            public class DesignTimeContextTests
            {
                [Fact]
                public void The_design_time_factory_builds_the_context_and_its_model_without_the_application()
                {
                    using var context = new BillingDbContextFactory().CreateDbContext([]);

                    context.Model.GetDefaultSchema().ShouldBe(BillingDbContext.Schema);
                }
            }

            """);
        project.Build();

        var (moduleExitCode, moduleOutput) = project.Test("tests/Modules/Billing.Tests/Billing.Tests.csproj");
        moduleExitCode.ShouldBe(0, moduleOutput);
        moduleOutput.ShouldContain("failed: 0");

        var (exitCode, output) = project.Test(ArchitectureTests);
        exitCode.ShouldBe(0, output);
        output.ShouldContain("failed: 0");
        output.ShouldContain("skipped: 0");
    }

    [Fact]
    public void The_rule_reports_a_provider_outside_wiring_and_fails_on_it_from_the_release_that_enforces_it()
    {
        using var project = new GeneratedProject("saas-standard-react");
        project.AddModule("billing");
        project.Write("src/Modules/Billing/Billing.Infrastructure/LocatingStore.cs", """
            using Microsoft.Extensions.DependencyInjection;

            namespace Shop.Modules.Billing.Infrastructure;

            public sealed class LocatingStore(IServiceProvider services)
            {
                public TimeProvider Time => services.GetRequiredService<TimeProvider>();
            }

            """);
        project.Write("src/Modules/Billing/Billing.Infrastructure/MarkedStore.cs", """
            using Microsoft.Extensions.DependencyInjection;
            using Shop.BuildingBlocks;

            namespace Shop.Modules.Billing.Infrastructure;

            [ResolvesAtRunTime("a module may not excuse itself")]
            public sealed class MarkedStore(IServiceScopeFactory scopes)
            {
                public IServiceScopeFactory Scopes { get; } = scopes;
            }

            """);
        project.Write("src/Modules/Billing/Billing.Infrastructure/SchemaNames.cs", """
            using Microsoft.EntityFrameworkCore;
            using Microsoft.EntityFrameworkCore.Infrastructure;
            using Microsoft.EntityFrameworkCore.Storage;
            using Shop.Modules.Billing.Infrastructure.Persistence;

            namespace Shop.Modules.Billing.Infrastructure;

            public sealed class SchemaNames(BillingDbContext context)
            {
                public string Quoted(string name) => context.Database.GetService<ISqlGenerationHelper>().DelimitIdentifier(name);
            }

            """);
        project.Write("src/BuildingBlocks/Messaging/UnmarkedWorker.cs", """
            using Microsoft.Extensions.DependencyInjection;

            namespace Shop.BuildingBlocks.Messaging;

            public sealed class UnmarkedWorker(IServiceScopeFactory scopes)
            {
                public void Work()
                {
                    using var scope = scopes.CreateScope();
                    scope.ServiceProvider.GetService<TimeProvider>();
                }
            }

            """);
        project.Write("src/BuildingBlocks/Messaging/MarkedWorker.cs", """
            using Microsoft.Extensions.DependencyInjection;

            namespace Shop.BuildingBlocks.Messaging;

            [ResolvesAtRunTime("each run of the worker needs a scope of its own")]
            public sealed class MarkedWorker(IServiceScopeFactory scopes)
            {
                public void Work()
                {
                    using var scope = scopes.CreateScope();
                    scope.ServiceProvider.GetRequiredService<TimeProvider>();
                }
            }

            """);
        project.Write("src/BuildingBlocks/Messaging/BlankWorker.cs", """
            using Microsoft.Extensions.DependencyInjection;

            namespace Shop.BuildingBlocks.Messaging;

            [ResolvesAtRunTime(" ")]
            public sealed class BlankWorker(IServiceScopeFactory scopes)
            {
                public IServiceScopeFactory Scopes { get; } = scopes;
            }

            """);
        project.Write("src/BuildingBlocks/Messaging/ProviderWorker.cs", """
            namespace Shop.BuildingBlocks.Messaging;

            [ResolvesAtRunTime("the type is known only at run time")]
            public sealed class ProviderWorker(IServiceProvider services)
            {
                public object? Find(Type service) => services.GetService(service);
            }

            """);
        project.Write("src/BuildingBlocks/Messaging/Wiring/ProbeRegistration.cs", """
            using Shop.BuildingBlocks.Messaging;

            namespace Microsoft.Extensions.DependencyInjection;

            public static class ProbeRegistration
            {
                extension(IServiceCollection services)
                {
                    public IServiceCollection AddProbes() =>
                        services.AddScoped(provider => new MarkedWorker(provider.GetRequiredService<IServiceScopeFactory>()));
                }
            }

            """);
        project.Build();

        RecordGenerator(project, "generator: 0.12.0");
        var (exitCode, output) = project.Test(ArchitectureTests);

        exitCode.ShouldBe(0, output);
        output.ShouldContain($"skipped Shop.Architecture.Tests.ArchitectureRulesTests.Rule_holds(rule: \"{Rule}\")", customMessage: output);
        output.ShouldContain("Report-only until fabric 0.13.0", customMessage: output);
        string[] findings =
        [
            "src/Modules/Billing/Billing.Infrastructure/LocatingStore.cs:5: IServiceProvider",
            "src/Modules/Billing/Billing.Infrastructure/LocatingStore.cs:7: GetRequiredService",
            "src/Modules/Billing/Billing.Infrastructure/MarkedStore.cs:6: [ResolvesAtRunTime] marks MarkedStore",
            "src/Modules/Billing/Billing.Infrastructure/MarkedStore.cs:7: IServiceScopeFactory",
            "src/BuildingBlocks/Messaging/UnmarkedWorker.cs:5: IServiceScopeFactory",
            "src/BuildingBlocks/Messaging/UnmarkedWorker.cs:10: GetService",
            "src/BuildingBlocks/Messaging/BlankWorker.cs:5: [ResolvesAtRunTime] on BlankWorker gives no reason",
            "src/BuildingBlocks/Messaging/ProviderWorker.cs:4: ProviderWorker holds an IServiceProvider",
        ];
        foreach (var finding in findings)
        {
            output.ShouldContain(finding, customMessage: output);
        }

        output.ShouldNotContain("SchemaNames.cs", customMessage: output);
        // With its folder: UnmarkedWorker.cs, which is reported, ends in the same letters.
        output.ShouldNotContain("Messaging/MarkedWorker.cs", customMessage: output);
        output.ShouldNotContain("ProbeRegistration.cs", customMessage: output);

        RecordGenerator(project, "generator: 0.13.0");
        var (enforcedExitCode, enforced) = project.Test(ArchitectureTests);

        enforcedExitCode.ShouldNotBe(0, enforced);
        enforced.ShouldContain($"failed Shop.Architecture.Tests.ArchitectureRulesTests.Rule_holds(rule: \"{Rule}\")", customMessage: enforced);
        enforced.ShouldContain(findings[0], customMessage: enforced);
    }

    [Fact]
    public void The_rule_is_report_only_until_the_next_minor_release()
    {
        var gate = Repository.Packs.Packs["base.core"].Gates
            .Where(gate => gate.File == $"templates/tests/{Rule}.cs.sbn")
            .ShouldHaveSingleItem();

        gate.EnforcedFrom.ShouldBe("0.13.0");
    }

    private static string[] Split(string overrides) => overrides.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    private static string Read(
        GeneratedProject project,
        string path) =>
        File.ReadAllText(Path.Combine(project.ProjectDirectory, path)).ReplaceLineEndings("\n");

    private static void RecordGenerator(
        GeneratedProject project,
        string line)
    {
        var path = Path.Combine(project.ProjectDirectory, "fabric.yaml");
        var lines = File.ReadAllLines(path);
        lines.Count(recorded => recorded.StartsWith("generator:", StringComparison.Ordinal)).ShouldBe(1);
        File.WriteAllLines(path, lines.Select(recorded => recorded.StartsWith("generator:", StringComparison.Ordinal) ? line : recorded));
    }
}
