namespace Fabric.Cli.Tests;

/// <summary>
/// ADR-0028 (#936), ADR-0016 D6: the upgrade that takes the service provider out of a module's unit of work and DbContext
/// conflicts only where the project edited a generated file. The old generator is this build with the real packs, except
/// that the two per-module templates are the ones of the release before: a unit of work and a context that take an
/// <c>IServiceProvider</c>. The project gave billing's unit of work a dependency of its own and left everything else alone.
/// </summary>
public sealed class ConstructorDependenciesUpgradeTests : IDisposable
{
    private const string OldVersion = "0.11.0";

    private const string OldUnitOfWork = """
        using {{ namespace }}.BuildingBlocks.Messaging;
        using {{ namespace }}.Modules.{{ module.namespace }}.Application;
        using {{ namespace }}.Modules.{{ module.namespace }}.Infrastructure.Persistence;

        namespace {{ namespace }}.Modules.{{ module.namespace }}.Infrastructure;

        public sealed class {{ module.namespace }}UnitOfWork(IServiceProvider services)
            : ModuleUnitOfWork<{{ module.namespace }}DbContext>(services), I{{ module.namespace }}UnitOfWork;

        """;

    private const string OldContext = """
        using {{ namespace }}.BuildingBlocks.Persistence;
        using Microsoft.EntityFrameworkCore;

        namespace {{ namespace }}.Modules.{{ module.namespace }}.Infrastructure.Persistence;

        public sealed class {{ module.namespace }}DbContext(
            DbContextOptions<{{ module.namespace }}DbContext> options,
            IServiceProvider services)
            : ModuleDbContext(options, services, Schema)
        {
            /// <summary>The module's tables and its migrations history live in this schema.</summary>
            public const string Schema = "{{ module.name | string.replace "-" "_" }}";
        }

        """;

    private const string BillingUnitOfWork = "src/Modules/Billing/Billing.Infrastructure/BillingUnitOfWork.cs";

    private const string OrdersUnitOfWork = "src/Modules/Orders/Orders.Infrastructure/OrdersUnitOfWork.cs";

    private const string BillingContext = "src/Modules/Billing/Billing.Infrastructure/Persistence/BillingDbContext.cs";

    private const string OrdersContext = "src/Modules/Orders/Orders.Infrastructure/Persistence/OrdersDbContext.cs";

    private readonly string root = Directory.CreateTempSubdirectory("fabric-upgrade-constructors-").FullName;

    private readonly string project;

    private readonly string oldFabric;

    public ConstructorDependenciesUpgradeTests()
    {
        project = Path.Combine(root, "shop");
        var oldPacks = Path.Combine(root, "packs");
        CopyDirectory(Paths.RepositoryPacks, oldPacks);
        File.WriteAllText(
            Path.Combine(oldPacks, "backend", "bus", "library", "wolverine", "templates", "ModuleUnitOfWork.cs.sbn"),
            OldUnitOfWork);
        File.WriteAllText(
            Path.Combine(oldPacks, "backend", "data-access", "ef-core", "templates", "ModuleContext.cs.sbn"),
            OldContext);

        oldFabric = OldFabric.Create(root, OldVersion, Paths.RepositoryCatalog, oldPacks);
        Run(oldFabric, ["new", project, "--profile", "saas-standard-react"]);
        Run(oldFabric, ["add-module", "billing", "--project", project]);
        Run(oldFabric, ["add-module", "orders", "--project", project]);
        Git.Run(project, "init", "-q");
        Git.Commit(project, "generate with fabric 0.11.0");
    }

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Fact]
    public void A_unit_of_work_the_project_gave_a_dependency_conflicts_and_nothing_else_does()
    {
        var path = Path.Combine(project, BillingUnitOfWork);
        var generated = File.ReadAllText(path);
        generated.ShouldContain("BillingUnitOfWork(IServiceProvider services)");
        File.WriteAllText(path, generated.Replace(
            "BillingUnitOfWork(IServiceProvider services)",
            "BillingUnitOfWork(IServiceProvider services, TimeProvider time)",
            StringComparison.Ordinal));
        Git.Commit(project, "give billing's unit of work the clock");

        var run = CliRun.Of("upgrade", "--project", project, "--from", oldFabric, "--catalog", Paths.RepositoryCatalog, "--packs", Paths.RepositoryPacks);

        var unmerged = Git.Run(project, "diff", "--name-only", "--diff-filter=U")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        unmerged.ShouldBe([BillingUnitOfWork], run.Output + run.Error);
        var conflict = File.ReadAllText(path);
        conflict.ShouldContain("BillingUnitOfWork(IServiceProvider services, TimeProvider time)");
        conflict.ShouldContain("IDbContextOutbox<BillingDbContext> outbox,");

        // What the project left as generated is taken from the new release as it is.
        run.Output.ShouldContain($"  M {OrdersUnitOfWork}");
        run.Output.ShouldContain($"  M {BillingContext}");
        run.Output.ShouldContain($"  M {OrdersContext}");
        var orders = File.ReadAllText(Path.Combine(project, OrdersUnitOfWork));
        orders.ShouldNotContain("IServiceProvider");
        orders.ShouldContain("IntegrationEventMetadata metadata)");
        foreach (var context in new[] { BillingContext, OrdersContext })
        {
            var text = File.ReadAllText(Path.Combine(project, context));
            text.ShouldNotContain("IServiceProvider");
            text.ShouldContain("ModuleDbContextDependencies dependencies)");
        }

        File.Exists(Path.Combine(project, "src", "BuildingBlocks", "Persistence", "NoServices.cs")).ShouldBeFalse();
    }

    private static void Run(
        string fabric,
        string[] arguments)
    {
        var (exitCode, output, error) = Programs.Run(fabric, Path.GetDirectoryName(fabric)!, arguments);
        exitCode.ShouldBe(0, output + error);
    }

    private static void CopyDirectory(
        string source,
        string target)
    {
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }
    }
}
