namespace Fabric.Cli.Tests;

/// <summary>
/// ADR-0023 (#922), ADR-0016 D6: a project that implements a module layer's hook in the file it owns upgrades without a
/// conflict when the layer's convention chain changes. The old generator is this build with the real packs minus the
/// hand-rolled mediator's link of the Application chain, so the upgrade adds <c>.AddModuleHandlers(Layer)</c> to the
/// generated <c>BillingApplicationModule.cs</c> beside the project's <c>BillingApplicationModule.Services.cs</c>.
/// </summary>
public sealed class ModuleHookUpgradeTests : IDisposable
{
    private const string OldVersion = "0.1.0";

    private const string Layer = "src/Modules/Billing/Billing.Application/BillingApplicationModule.cs";

    private const string Hook = "src/Modules/Billing/Billing.Application/BillingApplicationModule.Services.cs";

    private const string HookSource = """
        using Microsoft.Extensions.DependencyInjection;

        namespace Shop.Modules.Billing.Application;

        public static partial class BillingApplicationModule
        {
            static partial void AddOwnServices(IServiceCollection services) =>
                services
                    .AddSingleton(TimeProvider.System);
        }

        """;

    private readonly string root = Directory.CreateTempSubdirectory("fabric-upgrade-hook-").FullName;

    private readonly string project;

    private readonly string oldFabric;

    public ModuleHookUpgradeTests()
    {
        project = Path.Combine(root, "shop");
        var oldPacks = Path.Combine(root, "packs");
        CopyDirectory(Paths.RepositoryPacks, oldPacks);
        var mediator = Path.Combine(oldPacks, "backend", "mediator", "hand-rolled", "pack.yaml");
        var lines = File.ReadAllLines(mediator);
        List<string> withoutHandlers = [.. lines.Where(line => !line.Contains("slot: modules.application", StringComparison.Ordinal))];
        withoutHandlers.Count.ShouldBeLessThan(lines.Length);
        File.WriteAllLines(mediator, withoutHandlers);

        oldFabric = OldFabric.Create(root, OldVersion, Paths.RepositoryCatalog, oldPacks);
        Run(oldFabric, ["new", project, "--profile", "saas-standard-react"]);
        Run(oldFabric, ["add-module", "billing", "--project", project]);
        Git.Run(project, "init", "-q");
        Git.Commit(project, "generate with fabric 0.1.0");
    }

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Fact]
    public void A_module_hook_the_project_implements_upgrades_without_conflict_when_the_convention_chain_changes()
    {
        File.ReadAllText(Path.Combine(project, Layer)).ShouldNotContain("AddModuleHandlers");
        File.Exists(Path.Combine(project, Hook)).ShouldBeFalse();
        File.WriteAllText(Path.Combine(project, Hook), HookSource);
        Git.Commit(project, "register the module's own services");

        var run = CliRun.Of("upgrade", "--project", project, "--from", oldFabric, "--catalog", Paths.RepositoryCatalog, "--packs", Paths.RepositoryPacks);

        run.ExitCode.ShouldBe(0, run.Error);
        Git.Run(project, "ls-files", "-u").ShouldBeEmpty();
        run.Output.ShouldNotContain("conflict");
        run.Output.ShouldContain($"  M {Layer}");
        File.ReadAllText(Path.Combine(project, Layer)).ShouldContain(".AddModuleHandlers(Layer)");
        File.ReadAllText(Path.Combine(project, Hook)).ShouldBe(HookSource);
    }

    private static void Run(string fabric, string[] arguments)
    {
        var (exitCode, output, error) = Programs.Run(fabric, Path.GetDirectoryName(fabric)!, arguments);
        exitCode.ShouldBe(0, output + error);
    }

    private static void CopyDirectory(string source, string target)
    {
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }
    }
}
