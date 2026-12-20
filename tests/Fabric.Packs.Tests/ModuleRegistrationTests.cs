using Fabric.Core.Generation;

namespace Fabric.Packs.Tests;

/// <summary>
/// ADR-0023 (#922): per module and layer the base writes a <c>static partial class &lt;Module&gt;&lt;Layer&gt;Module</c>
/// whose extension block chains the conventions that read the layer's assembly and then calls a partial hook, which a
/// project implements in a file it owns, <c>&lt;Module&gt;&lt;Layer&gt;Module.Services.cs</c>; <c>&lt;Module&gt;Module</c>
/// chains the layers. The same shape for every module style.
/// </summary>
public sealed class ModuleRegistrationTests
{
    private const string Application = "src/Modules/Billing/Billing.Application/BillingApplicationModule.cs";

    private const string Infrastructure = "src/Modules/Billing/Billing.Infrastructure/BillingInfrastructureModule.cs";

    private const string Api = "src/Modules/Billing/Billing.Api/BillingApiModule.cs";

    private const string Module = "src/Modules/Billing/Billing.Api/BillingModule.cs";

    /// <summary>saas-standard-react's modules are ddd, lean-crud's crud, industrial-event-driven-mfe's event-sourced.</summary>
    [Theory]
    [InlineData("saas-standard-react")]
    [InlineData("lean-crud")]
    [InlineData("industrial-event-driven-mfe")]
    public void Every_module_style_writes_a_fluent_module_per_layer_with_a_hook_and_chains_the_layers(string profile)
    {
        var files = WithBilling(profile);

        files[Application].ShouldContain("public static partial class BillingApplicationModule");
        files[Application].ShouldContain("extension(IServiceCollection services)");
        files[Application].ShouldContain("public IServiceCollection AddBillingApplication()");
        files[Application].ShouldContain("static partial void AddOwnServices(IServiceCollection services);");
        files[Infrastructure].ShouldContain("public static partial class BillingInfrastructureModule");
        files[Infrastructure].ShouldContain("public IServiceCollection AddBillingInfrastructure(IConfiguration configuration)");
        files[Infrastructure].ShouldContain("""
                static partial void AddOwnServices(
                    IServiceCollection services,
                    IConfiguration configuration);
            """);
        files[Api].ShouldContain("public static partial class BillingApiModule");
        files[Api].ShouldContain("public IServiceCollection AddBillingApi()");
        files[Api].ShouldContain("static partial void AddOwnServices(IServiceCollection services);");
        files[Module].ShouldContain("""
                    services
                        .AddBillingApplication()
                        .AddBillingInfrastructure(configuration)
                        .AddBillingApi();
            """);
    }

    [Theory]
    [InlineData("saas-standard-react")]
    [InlineData("lean-crud")]
    public void The_project_owns_the_hook_files_and_the_generic_registration_is_gone(string profile)
    {
        var files = WithBilling(profile);

        files.Keys.ShouldNotContain(path => path.EndsWith("Module.Services.cs", StringComparison.Ordinal));
        files.Keys.ShouldNotContain("src/BuildingBlocks/Modules/ModuleInfrastructure.cs");
        files.Values.ShouldNotContain(content => content.Contains("AddModuleInfrastructure", StringComparison.Ordinal));
    }

    /// <summary>Each layer chains the conventions that read its own assembly.</summary>
    [Theory]
    [InlineData("saas-standard-react", Application, ".AddModuleHandlers(Layer)")]
    [InlineData("saas-standard-react", Application, ".AddModuleDomainEventReactions(Layer)")]
    [InlineData("saas-standard-react", Infrastructure, ".AddModuleDbContextOf(Layer, configuration)")]
    [InlineData("saas-standard-react", Infrastructure, ".AddModuleAdapters(Layer)")]
    [InlineData("saas-standard-react", Infrastructure, ".AddModuleUnitOfWork(Layer)")]
    [InlineData("saas-standard-react", Api, ".AddModulePolicies(Layer)", "backend.authorization=roles")]
    [InlineData("industrial-event-driven-mfe", Infrastructure, ".AddModuleEventStore(Layer, configuration)")]
    [InlineData("saas-ai-react", Application, ".AddModuleAgentConversations(Layer)")]
    public void Each_convention_is_a_link_of_the_layer_whose_assembly_it_reads(string profile, string layer, string link, params string[] overrides)
    {
        WithBilling(profile, overrides)[layer].ShouldContain(link);
    }

    [Theory]
    [InlineData("saas-standard-react")]
    [InlineData("saas-standard-vue")]
    public void The_agent_guide_says_where_a_modules_own_registrations_go(string profile)
    {
        var guide = WithBilling(profile)["AGENTS.md"];

        guide.ShouldContain("<Module><Layer>Module.Services.cs");
        guide.ShouldContain("AddOwnServices");
    }

    /// <summary>
    /// The hook files build in Release with the analyzers as errors (StyleCop SA1649 takes <c>&lt;Type&gt;.Services.cs</c>),
    /// a service the Application hook registers is registered through the module, and the architecture rules pass.
    /// </summary>
    [Fact]
    public void A_module_that_implements_its_hooks_builds_and_registers_its_own_services()
    {
        using var project = new GeneratedProject("saas-standard-react");
        project.AddModule("billing");
        project.Write("src/Modules/Billing/Billing.Application/BillingGreeting.cs", """
            namespace Shop.Modules.Billing.Application;

            public sealed record BillingGreeting(string Text);
            """);
        project.Write("src/Modules/Billing/Billing.Application/BillingApplicationModule.Services.cs", """
            using Microsoft.Extensions.DependencyInjection;

            namespace Shop.Modules.Billing.Application;

            public static partial class BillingApplicationModule
            {
                static partial void AddOwnServices(IServiceCollection services) =>
                    services
                        .AddSingleton(new BillingGreeting("registered by the module's own hook"));
            }
            """);
        project.Write("src/Modules/Billing/Billing.Infrastructure/BillingInfrastructureModule.Services.cs", """
            using Microsoft.Extensions.Configuration;
            using Microsoft.Extensions.DependencyInjection;

            namespace Shop.Modules.Billing.Infrastructure;

            public static partial class BillingInfrastructureModule
            {
                static partial void AddOwnServices(
                    IServiceCollection services,
                    IConfiguration configuration) =>
                    services
                        .AddKeyedSingleton("billing-region", configuration["Billing:Region"] ?? "none");
            }
            """);
        project.Write("tests/Modules/Billing.Tests/OwnServicesTests.cs", """
            using Microsoft.Extensions.Configuration;
            using Microsoft.Extensions.DependencyInjection;
            using Shop.Modules.Billing.Api;
            using Shop.Modules.Billing.Application;

            namespace Shop.Modules.Billing.Tests;

            public sealed class OwnServicesTests
            {
                [Fact]
                public void The_module_registers_what_its_hooks_register()
                {
                    var configuration = new ConfigurationBuilder()
                        .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:database"] = "Host=localhost", ["Billing:Region"] = "north" })
                        .Build();
                    var services = new ServiceCollection();

                    new BillingModule().AddServices(services, configuration);

                    using var provider = services.BuildServiceProvider();
                    provider.GetRequiredService<BillingGreeting>().Text.ShouldBe("registered by the module's own hook");
                    provider.GetRequiredKeyedService<string>("billing-region").ShouldBe("north");
                }
            }
            """);
        project.Build();

        var (moduleExitCode, moduleOutput) = project.Test("tests/Modules/Billing.Tests/Billing.Tests.csproj");
        var (rulesExitCode, rulesOutput) = project.Test("tests/Architecture.Tests/Architecture.Tests.csproj");

        moduleExitCode.ShouldBe(0, moduleOutput);
        moduleOutput.ShouldContain("failed: 0");
        rulesExitCode.ShouldBe(0, rulesOutput);
        rulesOutput.ShouldContain("failed: 0");
    }

    /// <summary>A project whose module <c>billing</c> was added, as <c>fabric add-module</c> adds it.</summary>
    internal static Dictionary<string, string> WithBilling(string profile, params string[] overrides)
    {
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", profile, overrides);
        generated.Errors.ShouldBeEmpty();
        var files = generated.Files.ToDictionary(file => file.Path, file => file.Content);
        var record = FabricFile.Read(new StringReader(files[FabricFile.FileName]), FabricFile.FileName);
        var addition = Generator.AddModule(Repository.Catalog, Repository.GeneratorPacks, record, "billing", []);
        addition.Errors.ShouldBeEmpty();
        foreach (var file in addition.Created)
        {
            files[file.Path] = file.Content;
        }

        return files;
    }
}
