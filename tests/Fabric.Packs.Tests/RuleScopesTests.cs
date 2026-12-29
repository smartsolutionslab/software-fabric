using System.Text.RegularExpressions;

namespace Fabric.Packs.Tests;

/// <summary>
/// An architecture rule that looks at nothing passes without checking anything: a renamed assembly or a moved folder
/// switches it off in silence. So every rule declares its scope, a rule whose scope is empty is reported unless it says
/// why it may be, and what fabric generates leaves no rule without one (#926, the owner's decision 2).
/// </summary>
public sealed partial class RuleScopesTests
{
    private const string Rule = "EveryRuleLooksAtSomething";

    private const string Tests = "tests/Architecture.Tests/Architecture.Tests.csproj";

    private static readonly string Packs = Path.Combine(Repository.Root, "packs");

    [Fact]
    public void Every_rule_a_pack_writes_declares_its_scope()
    {
        List<string> without = [.. Directory
            .EnumerateFiles(Packs, "*.cs.sbn", SearchOption.AllDirectories)
            .Where(path => RuleClass().IsMatch(File.ReadAllText(path)))
            .Where(path => !File.ReadAllText(path).Contains("public RuleScope Scope(ArchitectureModel model)", StringComparison.Ordinal))
            .Select(path => Path.GetRelativePath(Packs, path))
            .Order(StringComparer.Ordinal)];

        without.ShouldBeEmpty();
    }

    /// <summary>What fabric writes meets the rule, before a project has a module and after: no rule is left out, and none is skipped.</summary>
    [Theory]
    [InlineData("saas-strict-react", false)]
    [InlineData("saas-strict-react", true)]
    [InlineData("saas-ai-react", true)]
    [InlineData("saas-services-vue", false)]
    [InlineData("saas-services-vue", true)]
    [InlineData("lean-crud", true)]
    [InlineData("industrial-event-driven-mfe", true)]
    public void Every_rule_of_a_generated_project_looks_at_something(string profile, bool withModule)
    {
        using var project = new GeneratedProject(profile);
        if (withModule)
        {
            project.AddModule("billing");
        }

        project.Build("tests/Architecture.Tests");
        var (exitCode, output) = project.Test(Tests);

        File.Exists(Path.Combine(project.ProjectDirectory, "tests/Architecture.Tests/Rules", $"{Rule}.cs")).ShouldBeTrue();
        exitCode.ShouldBe(0, output);
        output.ShouldContain("skipped: 0", customMessage: output);
    }

    /// <summary>
    /// A renamed assembly is what takes a module out of every rule's sight. The rules that look at it are named, each with
    /// what is missing, and so are the project's own rules: one that finds nothing to look at and one that declares
    /// nothing, but not one that says why its scope may be empty. They are listed until 0.15.0 and fail from it (ADR-0021).
    /// </summary>
    [Fact]
    public void A_rule_that_looks_at_nothing_is_named_and_fails_from_the_release_after_this_one()
    {
        using var project = new GeneratedProject("saas-strict-react");
        project.AddModule("billing");
        const string Domain = "src/Modules/Billing/Billing.Domain/Billing.Domain.csproj";
        var domain = File.ReadAllText(Path.Combine(project.ProjectDirectory, Domain));
        domain.ShouldContain("</Project>");
        project.Write(Domain, domain.Replace(
            "</Project>",
            "  <PropertyGroup>\n    <AssemblyName>Shop.Billing.Domain</AssemblyName>\n  </PropertyGroup>\n</Project>",
            StringComparison.Ordinal));
        project.WriteTypes("tests/Architecture.Tests/Rules", """
            namespace Shop.Architecture.Tests.Rules;

            public sealed class OwnRuleOfAMovedFolder : IArchitectureRule
            {
                public string Description => "Looks at a folder that is gone.";

                public RuleScope Scope(ArchitectureModel model) =>
                    RuleScope.Of(
                        "the sources under src/Moved",
                        Sources.All.Where(tree => tree.FilePath.StartsWith("src/Moved/", StringComparison.Ordinal)));

                public IEnumerable<string> Violations(ArchitectureModel model) => [];
            }

            public sealed class OwnRuleOfAMissingFolder : IArchitectureRule
            {
                public string Description => "Reads a folder that is gone.";

                public RuleScope Scope(ArchitectureModel model) =>
                    RuleScope.Of("the plans", Directory.EnumerateFiles(Path.Combine(Repository.Root, "docs/plans")));

                public IEnumerable<string> Violations(ArchitectureModel model) => [];
            }

            public sealed class OwnRuleOfSagas : IArchitectureRule
            {
                public string Description => "Looks at sagas, of which there are none yet.";

                public RuleScope Scope(ArchitectureModel model) => RuleScope.MayBeEmpty("the project has no sagas yet");

                public RuleProbe Probe => RuleProbe.Planting("src/Modules/Planted/PlantedSaga.cs", "class PlantedSaga;");

                public IEnumerable<string> Violations(ArchitectureModel model) =>
                    model.Sources.Select(tree => tree.FilePath).Where(path => path.EndsWith("Saga.cs", StringComparison.Ordinal));
            }

            public sealed class OwnRuleWithoutAScope : IArchitectureRule
            {
                public string Description => "Was written before rules declared a scope.";

                public IEnumerable<string> Violations(ArchitectureModel model) => [];
            }
            """);
        project.Build("tests/Architecture.Tests");
        RecordGenerator(project, "0.14.0");

        var (reported, report) = project.Test(Tests);

        reported.ShouldBe(0, report);
        report.ShouldContain("Report-only until fabric 0.15.0", customMessage: report);
        Findings(report).ShouldContain("BillingDomainIsPure looks at nothing of src/Modules/Billing/Billing.Domain: the tests load no Shop.Modules.Billing.Domain (a project that is part of no module belongs outside src/Modules).");
        Findings(report).ShouldContain("DomainErrorsCarryNoHttp looks at nothing of src/Modules/Billing/Billing.Domain: the tests load no Shop.Modules.Billing.Domain (a project that is part of no module belongs outside src/Modules).");
        Findings(report).ShouldContain("OwnRuleOfAMovedFolder looks at nothing: it found none of the sources under src/Moved.");
        Findings(report).ShouldContain("OwnRuleOfAMissingFolder has a scope that could not be read: Could not find a part of the path 'docs/plans'.");
        Findings(report).ShouldContain(finding => finding.StartsWith("OwnRuleWithoutAScope declares no scope: ", StringComparison.Ordinal));
        Findings(report).ShouldNotContain(finding => finding.StartsWith("OwnRuleOfSagas", StringComparison.Ordinal));
        Findings(report).ShouldNotContain(finding => finding.StartsWith("ServicesComeThroughTheConstructor", StringComparison.Ordinal));

        RecordGenerator(project, "0.15.0");
        var (enforced, failure) = project.Test(Tests);

        enforced.ShouldNotBe(0, failure);
        failure.ShouldContain($"\"{Rule}\"", customMessage: failure);
        failure.ShouldContain("OwnRuleWithoutAScope declares no scope", customMessage: failure);
    }

    /// <summary>
    /// A module's layer is found by the name of its project, so a project file with another name takes the layer out of
    /// the sight of every rule about it, although its assembly is loaded: each is named. So are the rules that read the
    /// host's endpoints, when a module's are not mapped, and every rule about modules when src/Modules is gone.
    /// </summary>
    [Fact]
    public void An_unmapped_module_a_renamed_layer_and_a_moved_modules_folder_are_named()
    {
        using var project = new GeneratedProject("saas-strict-react");
        project.AddModule("billing");
        project.AddModule("shipping");
        Replace(
            project,
            "src/Modules/Shipping/Shipping.Api/ShippingModule.cs",
            "endpoints.MapGroup(\"/shipping\").MapModuleEndpoints<ShippingModule>();",
            "endpoints.MapGroup(\"/shipping\");");
        project.Build("tests/Architecture.Tests");
        RecordGenerator(project, "0.14.0");

        var (passed, unmapped) = project.Test(Tests);

        passed.ShouldBe(0, unmapped);
        Findings(unmapped).ShouldBe(
            ["EveryEndpointDeclaresItsAuthorization looks at nothing of src/Modules/Shipping: none of its endpoints is in a host's endpoint table, neither in Development nor in Production; one mapped only under a condition counts as missing, so map it always and answer 404 while its condition does not hold."],
            customMessage: unmapped);

        Move(project, "src/Modules/Billing/Billing.Application", "src/Modules/Billing/Billing.UseCases");
        Move(project, "src/Modules/Billing/Billing.UseCases/Billing.Application.csproj", "src/Modules/Billing/Billing.UseCases/Billing.UseCases.csproj");
        Replace(project, "src/Modules/Directory.Build.props", "'$(ModuleLayer)' == 'Application'", "'$(ModuleLayer)' == 'Application' Or '$(ModuleLayer)' == 'UseCases'");
        Replace(
            project,
            "src/Modules/Billing/Billing.UseCases/Billing.UseCases.csproj",
            "</Project>",
            "  <PropertyGroup>\n    <RootNamespace>Shop.Modules.Billing.Application</RootNamespace>\n  </PropertyGroup>\n</Project>");
        const string Application = "$(ModuleDirectory)/$(ModuleName).Application/$(ModuleName).Application.csproj";
        const string UseCases = "$(ModuleDirectory)/$(ModuleName).UseCases/$(ModuleName).UseCases.csproj";
        Replace(
            project,
            "src/Modules/Directory.Build.props",
            $"<ProjectReference Include=\"{Application}\" />",
            $"<ProjectReference Include=\"{Application}\" Condition=\"Exists('{Application}')\" />\n    <ProjectReference Include=\"{UseCases}\" Condition=\"Exists('{UseCases}')\" />");
        project.Build("tests/Architecture.Tests");

        // The host looks for a module's Application by name too and does not start; what counts here is what the scopes say.
        var (_, report) = project.Test(Tests);

        const string Renamed = "looks at nothing of src/Modules/Billing/Billing.Application/Billing.Application.csproj: there is no such project, and the rule finds the module's layer by that name.";
        foreach (var rule in new[] { "HandlersReturnResults", "EveryRequestHasOneHandler", "NoNullableReturns", "EveryDomainEventHasAReaction" })
        {
            Findings(report).ShouldContain($"{rule} {Renamed}", customMessage: report);
        }

        Move(project, "src/Modules", "src/Moved");
        var (_, moved) = project.Test(Tests);

        foreach (var rule in new[] { "HandlersReturnResults", "ModulesDoNotReferenceEachOther", "EveryEndpointDeclaresItsAuthorization", "BillingDomainIsPure" })
        {
            Findings(moved).ShouldContain($"{rule} looks at nothing: there is no src/Modules, which is there before the first module.", customMessage: moved);
        }
    }

    /// <summary>
    /// An endpoint belongs to its module whatever its handler is: a <c>RequestDelegate</c> leaves no method in the
    /// endpoint's metadata, and a method may be another assembly's. The rules check such an endpoint like any other. One
    /// environment that maps an endpoint is enough.
    /// </summary>
    [Fact]
    public void An_endpoint_whose_handler_is_not_a_method_of_the_module_is_the_modules_and_is_checked()
    {
        using var project = new GeneratedProject("saas-ai-react", "backend.authorization=roles");
        File.Exists(Path.Combine(project.ProjectDirectory, "tests/Architecture.Tests/Rules/TenantScopeBeginsOnlyOutsideRequests.cs")).ShouldBeTrue();
        project.AddModule("billing");
        project.AddModule("shipping");
        project.AddModule("orders");
        OnlyEndpoint(project, "Billing", """
            endpoints.MapGet("/label", Label).RequireAuthorization("billing.nobody");
            """);
        OnlyEndpoint(project, "Shipping", "endpoints.MapGet(\"/version\", (Func<string>)Path.GetTempPath).RequireAuthorization();");
        OnlyEndpoint(project, "Orders", """
            if (endpoints.ServiceProvider.GetRequiredService<IHostEnvironment>().IsProduction())
                    {
                        endpoints.MapGet("/orders", Label).RequireAuthorization();
                    }
            """);
        project.Build("tests/Architecture.Tests");
        RecordGenerator(project, "0.14.0");

        var (exitCode, output) = project.Test(Tests);

        exitCode.ShouldNotBe(0, output);
        output.ShouldContain("GET /billing/label requires the policy billing.nobody, which the module Billing does not register.", customMessage: output);
        Findings(output).ShouldBeEmpty(output);

        // The scopes read the project's files, so a layer is gone for them once its project file is.
        Move(project, "src/Modules/Orders/Orders.Application/Orders.Application.csproj", "src/Modules/Orders/Orders.Application/Orders.UseCases.csproj");
        Move(project, "src/Modules/Orders/Orders.Api/Orders.Api.csproj", "src/Modules/Orders/Orders.Api/Orders.Web.csproj");
        var (_, renamed) = project.Test(Tests);

        foreach (var (rule, layer) in new[]
        {
            ("ProviderSdksStayOutOfDomainAndApplication", "Application"),
            ("TenantScopeBeginsOnlyOutsideRequests", "Api"),
            ("EndpointsAndConsumersMakeNoValueObjects", "Api"),
            ("EveryModuleServiceIsRegisteredOnce", "Application"),
            ("EveryModuleServiceIsRegisteredOnce", "Api"),
        })
        {
            Findings(renamed).ShouldContain(
                finding => finding.StartsWith($"{rule} ", StringComparison.Ordinal)
                    && finding.Contains($" of src/Modules/Orders/Orders.{layer}/Orders.{layer}.csproj: there is no such project", StringComparison.Ordinal),
                renamed);
        }
    }

    /// <summary>With services, a module without its host under src/Services is a finding: the rules that read the hosts miss it.</summary>
    [Fact]
    public void A_service_host_that_moved_is_named()
    {
        using var project = new GeneratedProject("saas-services-vue");
        project.AddModule("billing");
        Move(project, "src/Services", "src/Hosts");
        project.Build("tests/Architecture.Tests");
        RecordGenerator(project, "0.14.0");

        var (exitCode, report) = project.Test(Tests);

        exitCode.ShouldBe(0, report);
        foreach (var rule in new[] { "EveryEndpointDeclaresItsAuthorization", "SingletonsLiveOnTheEdge", "ServicesDoNotReferenceEachOther" })
        {
            Findings(report).ShouldContain(
                finding => finding.StartsWith($"{rule} looks at nothing of src/Services/Billing/Host/Host.csproj: the module has no such service host", StringComparison.Ordinal),
                report);
        }
    }

    /// <summary>The rule about Marten's writes knows a module on Marten by the file of its store's interface, so a module whose file moved is a finding.</summary>
    [Fact]
    public void A_moved_event_store_interface_is_named_by_the_rule_that_finds_the_module_by_it()
    {
        using var project = new GeneratedProject("industrial-event-driven-mfe");
        project.AddModule("billing");
        Move(
            project,
            "src/Modules/Billing/Billing.Infrastructure/EventStore/IBillingEventStore.cs",
            "src/Modules/Billing/Billing.Infrastructure/Persistence/IBillingEventStore.cs");
        Replace(
            project,
            "src/Modules/Billing/Billing.Infrastructure/Persistence/IBillingEventStore.cs",
            "namespace Shop.Modules.Billing.Infrastructure.EventStore;",
            "namespace Shop.Modules.Billing.Infrastructure.Persistence;");
        project.Write("src/Modules/Billing/Billing.Infrastructure/GlobalUsings.cs", "global using Shop.Modules.Billing.Infrastructure.Persistence;\n");
        project.Build("tests/Architecture.Tests");
        RecordGenerator(project, "0.14.0");

        var (_, report) = project.Test(Tests);

        Findings(report).ShouldContain(
            "MartenWritesAreCommitted looks at nothing of src/Modules/Billing: it uses Marten, but has no src/Modules/Billing/Billing.Infrastructure/EventStore/IBillingEventStore.cs, by which the rule finds it.",
            customMessage: report);
    }

    /// <summary>The module maps one endpoint class, whose <c>Map</c> is <paramref name="body"/>, and nothing else.</summary>
    private static void OnlyEndpoint(
        GeneratedProject project,
        string module,
        string body)
    {
        var endpoints = $"src/Modules/{module}/{module}.Api/Endpoints";
        Directory.Delete(Path.Combine(project.ProjectDirectory, endpoints), recursive: true);
        project.Write($"{endpoints}/Labels.cs", $$"""
            using Microsoft.AspNetCore.Builder;
            using Microsoft.AspNetCore.Http;
            using Microsoft.AspNetCore.Routing;
            using Microsoft.Extensions.DependencyInjection;
            using Microsoft.Extensions.Hosting;
            using Shop.BuildingBlocks.Api;

            namespace Shop.Modules.{{module}}.Api.Endpoints;

            public sealed class Labels : IEndpoint
            {
                public void Map(IEndpointRouteBuilder endpoints)
                {
                    {{body}}
                }

                private static Task Label(HttpContext context) => context.Response.WriteAsync("label");
            }
            """);
    }

    /// <summary>The project as the given fabric wrote it, so what is report-only does not depend on this build's version.</summary>
    private static void RecordGenerator(GeneratedProject project, string version)
    {
        var fabricYaml = File.ReadAllText(Path.Combine(project.ProjectDirectory, "fabric.yaml"));
        project.Write("fabric.yaml", Generator().Replace(fabricYaml, $"generator: {version}"));
    }

    private static void Move(
        GeneratedProject project,
        string from,
        string to)
    {
        var target = Path.Combine(project.ProjectDirectory, to);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        Directory.Move(Path.Combine(project.ProjectDirectory, from), target);
    }

    private static void Replace(
        GeneratedProject project,
        string file,
        string old,
        string replacement)
    {
        var content = File.ReadAllText(Path.Combine(project.ProjectDirectory, file));
        content.ShouldContain(old, Case.Sensitive, file);
        project.Write(file, content.Replace(old, replacement, StringComparison.Ordinal));
    }

    private static List<string> Findings(string output) =>
        [.. output.Split('\n').Select(line => line.Trim()).Where(line => line.StartsWith("- ", StringComparison.Ordinal)).Select(line => line[2..])];

    [GeneratedRegex(@"\bclass\b[^{;]*:\s*IArchitectureRule\b")]
    private static partial Regex RuleClass();

    [GeneratedRegex("^generator: .*$", RegexOptions.Multiline)]
    private static partial Regex Generator();
}
