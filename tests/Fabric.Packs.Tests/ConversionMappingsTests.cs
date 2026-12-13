using Fabric.Core.Generation;

namespace Fabric.Packs.Tests;

/// <summary>
/// ADR-0027: a conversion, in either direction, is an extension member of a <c>*Mappings</c> class named after the type
/// it produces. The samples show it (a request becomes its command through <c>&lt;Request&gt;Mappings</c> in the Api
/// project), an endpoint or consumer that calls a value object's factory itself is a finding, and so is any type
/// outside <c>*Mappings</c> that builds a DTO. Both rules are report-only until fabric 0.13.0 (ADR-0021).
/// </summary>
public sealed class ConversionMappingsTests
{
    private const string Api = "src/Modules/Billing/Billing.Api/Endpoints/";
    private const string Application = "src/Modules/Billing/Billing.Application/";
    private const string ArchitectureTests = "tests/Architecture.Tests/Architecture.Tests.csproj";
    private const string FactoryRule = "EndpointsAndConsumersMakeNoValueObjects";
    private const string DtoRule = "BillingOnlyMappingsBuildDtos";

    private const string FactoryProbes = """
        using Microsoft.AspNetCore.Builder;
        using Microsoft.AspNetCore.Routing;
        using Shop.BuildingBlocks.Api;
        using Shop.Modules.Billing.Application.Commands.CreateSample;
        using Shop.Modules.Billing.Domain.Samples;

        namespace Shop.Modules.Billing.Api.Endpoints;

        public sealed record ImportSampleRequest(string Title);

        public static class ImportSampleRequestMappings
        {
            extension(ImportSampleRequest request)
            {
                public CreateSample ToCreateSample() => new(SampleName.From(request.Title));
            }
        }

        public static class SampleRouteMappings
        {
            extension(Guid id)
            {
                public SampleId ToSampleId() => SampleId.From(id);
            }
        }

        public sealed class MappedSampleEndpoints : IEndpoint
        {
            public void Map(IEndpointRouteBuilder endpoints) =>
                endpoints.MapPost(
                    "/samples/imported/{id:guid}",
                    (Guid id, ImportSampleRequest request) =>
                        $"{id.ToSampleId().Value}: {request.ToCreateSample().Name.Value}").RequireAuthorization();
        }

        public sealed class InlineSampleEndpoints : IEndpoint
        {
            public void Map(IEndpointRouteBuilder endpoints) =>
                endpoints.MapPost(
                    "/samples/inline",
                    (ImportSampleRequest request) =>
                        new CreateSample(SampleName.From(request.Title)).Name.Value).RequireAuthorization();
        }

        public sealed class TryingSampleEndpoints : IEndpoint
        {
            public void Map(IEndpointRouteBuilder endpoints) =>
                endpoints.MapGet(
                    "/samples/names/{name}",
                    (string name) => SampleName.TryFrom(name, out _)).RequireAuthorization();
        }

        public sealed record ConvertingSampleRequest(string Title)
        {
            public SampleName ToSampleName() => SampleName.From(Title);
        }
        """;

    private const string LooseEndpoint = """
        using Microsoft.AspNetCore.Builder;
        using Microsoft.AspNetCore.Routing;
        using Shop.BuildingBlocks.Api;
        using Shop.Modules.Billing.Domain.Samples;

        namespace Shop.Modules.Billing.Api;

        public sealed class LooseSampleEndpoints : IEndpoint
        {
            public void Map(IEndpointRouteBuilder endpoints) =>
                endpoints.MapGet(
                    "/samples/ids/{id:guid}",
                    (Guid id) => SampleId.From(id).Value).RequireAuthorization();
        }
        """;

    private const string ConsumerProbes = """
        using Shop.Contracts.Billing;
        using Shop.Modules.Billing.Domain.Samples;

        namespace Shop.Modules.Billing.Application.Consumers;

        public static class SampleRenamedV1Mappings
        {
            extension(SampleRenamedV1 message)
            {
                public SampleName ToSampleName() => SampleName.From(message.Name);
            }
        }

        public static class SampleRenamedConsumer
        {
            public static void Handle(SampleRenamedV1 message)
            {
                Ensure.That(message).IsNotNull();

                _ = message.ToSampleName();
            }
        }

        public static class SampleRetitledConsumer
        {
            public static void Handle(SampleRenamedV1 message)
            {
                Ensure.That(message).IsNotNull();

                _ = SampleName.From(message.Name);
            }
        }
        """;

    private const string DtoProbes = """
        using System.Linq.Expressions;

        namespace Shop.Modules.Billing.Application.DTOs;

        public sealed record InvoiceRow(
            string Number,
            decimal Total);

        public record InvoiceDto(
            string Number,
            decimal Total);

        public sealed record DetailedInvoiceDto(
            string Number,
            decimal Total,
            string Note) : InvoiceDto(Number, Total);

        public static class InvoiceRowMappings
        {
            extension(InvoiceRow row)
            {
                public InvoiceDto ToInvoiceDto() => ToInvoiceDtoExpression().Compile()(row);

                public DetailedInvoiceDto ToDetailedInvoiceDto(string note) => new(row.Number, row.Total, note);
            }

            public static Expression<Func<InvoiceRow, InvoiceDto>> ToInvoiceDtoExpression() => row => new InvoiceDto(
                row.Number,
                row.Total);
        }

        public static class InvoiceNotes
        {
            public static InvoiceDto Renumbered(
                InvoiceDto invoice,
                string number)
            {
                Ensure.That(invoice).IsNotNull();

                return invoice with { Number = number };
            }
        }
        """;

    private const string DtoEndpoints = """
        using Microsoft.AspNetCore.Builder;
        using Microsoft.AspNetCore.Routing;
        using Shop.BuildingBlocks.Api;
        using Shop.Modules.Billing.Application.DTOs;

        namespace Shop.Modules.Billing.Api.Endpoints;

        public sealed class MappedInvoiceEndpoints : IEndpoint
        {
            public void Map(IEndpointRouteBuilder endpoints) =>
                endpoints.MapGet(
                    "/invoices/mapped/{number}",
                    (string number) => new InvoiceRow(number, 10m).ToInvoiceDto()).RequireAuthorization();
        }

        public sealed class InlineInvoiceEndpoints : IEndpoint
        {
            public void Map(IEndpointRouteBuilder endpoints) =>
                endpoints.MapGet(
                    "/invoices/inline/{number}",
                    (string number) => new InvoiceDto(number, 10m)).RequireAuthorization();
        }
        """;

    private const string DtoAdapter = """
        using Shop.Modules.Billing.Application.DTOs;

        namespace Shop.Modules.Billing.Infrastructure;

        public static class InvoiceArchive
        {
            private static readonly InvoiceRow[] Rows = [new("INV-1", 10m), new("INV-2", 20m)];

            public static IReadOnlyList<InvoiceDto> Mapped() => [.. Rows.Select(row => row.ToInvoiceDto())];

            public static IReadOnlyList<InvoiceDto> Built() => [.. Rows.Select(row => new DetailedInvoiceDto(
                row.Number,
                row.Total,
                "archived"))];
        }
        """;

    private const string DtoConsumer = """
        using Shop.Contracts.Billing;
        using Shop.Modules.Billing.Application.DTOs;

        namespace Shop.Modules.Billing.Application.Consumers;

        public static class SampleRenamedConsumer
        {
            public static InvoiceDto? Last { get; private set; }

            public static void Handle(SampleRenamedV1 message)
            {
                Ensure.That(message).IsNotNull();

                Last = new InvoiceDto(message.Name, 0m);
            }
        }
        """;

    private const string SampleRenamed = """
        namespace Shop.Contracts.Billing;

        public sealed record SampleRenamedV1(
            Guid SampleId,
            string Name) : IntegrationEvent;
        """;

    [Theory]
    [InlineData("saas-standard-react")]
    [InlineData("saas-strict-react")]
    [InlineData("lean-crud")]
    [InlineData("industrial-event-driven-mfe")]
    [InlineData("industrial-event-driven-mfe", "module.cqrs=logical")]
    [InlineData("saas-standard-react", "backend.result-style=union")]
    [InlineData("saas-standard-react", "backend.guards=bcl")]
    public void A_samples_request_becomes_its_command_through_an_extension_of_its_request_mappings_in_the_api_project(string profile, params string[] overrides)
    {
        var files = WithBilling(profile, overrides);

        var mappings = files[Api + "CreateBillingSampleRequestMappings.cs"];
        mappings.ShouldContain("namespace Shop.Modules.Billing.Api.Endpoints;");
        mappings.ShouldContain("public static class CreateBillingSampleRequestMappings");
        mappings.ShouldContain("extension(CreateBillingSampleRequest request)");
        mappings.ShouldContain("public CreateSample ToCreateSample()");
        var endpoints = files[Api + "SampleEndpoints.cs"];
        endpoints.ShouldContain("request.ToCreateSample()");
        endpoints.ShouldNotContain("new CreateSample(");
        endpoints.ShouldNotContain("From(");
    }

    [Theory]
    [InlineData("saas-standard-react")]
    [InlineData("saas-strict-react")]
    [InlineData("industrial-event-driven-mfe")]
    [InlineData("industrial-event-driven-mfe", "module.cqrs=logical")]
    public void Under_ddd_and_event_sourcing_the_mapping_makes_the_name_through_its_factory_and_the_sample_has_no_failure_of_its_own_for_it(
        string profile,
        params string[] overrides)
    {
        var files = WithBilling(profile, overrides);

        files[Api + "CreateBillingSampleRequestMappings.cs"].ShouldContain("new(SampleName.From(request.Name))");
        files.Keys.ShouldNotContain(Application + "InvalidSampleName.cs");
        files[Application + "SampleFailures.cs"].ShouldNotContain("InvalidName");
        files["tests/Modules/Billing.Tests/Samples/GetSampleTests.cs"].ShouldNotContain("InvalidName");
        var integration = files["tests/Integration.Tests/BillingSamplesTests.cs"];
        integration.ShouldContain("HttpStatusCode.BadRequest");
        integration.ShouldContain("\"invalid-argument\"");
        integration.ShouldNotContain("invalid-sample-name");
    }

    [Fact]
    public void Under_crud_the_handler_still_refuses_a_bad_name_with_the_samples_own_code()
    {
        var files = WithBilling("lean-crud");

        files[Api + "CreateBillingSampleRequestMappings.cs"].ShouldContain("new(request.Name ?? string.Empty)");
        files.Keys.ShouldContain(Application + "InvalidSampleName.cs");
        files[Application + "Commands/CreateSample/CreateSampleHandler.cs"].ShouldContain("SampleFailures.InvalidName(");
        files["tests/Integration.Tests/BillingSamplesTests.cs"].ShouldContain("\"billing.invalid-sample-name\"");
    }

    /// <summary>
    /// The owner's decision on #932: with the BCL guards a factory's refusal is a plain ArgumentException, which the host
    /// answers with 500 as its ADR says; a 400 under both guard styles would be its own issue.
    /// </summary>
    [Theory]
    [InlineData("saas-standard-react", "A_blank_name_is_refused_by_the_names_guard_as_an_error_of_the_host", "HttpStatusCode.InternalServerError")]
    [InlineData("lean-crud", "A_blank_name_is_refused_as_the_callers_mistake", "\"billing.invalid-sample-name\"")]
    public void With_the_bcl_guards_a_name_the_factory_refuses_is_the_hosts_error_and_one_the_handler_refuses_the_callers(
        string profile,
        string test,
        string expected)
    {
        var integration = WithBilling(profile, "backend.guards=bcl")["tests/Integration.Tests/BillingSamplesTests.cs"];

        integration.ShouldContain($"public async Task {test}()");
        integration.ShouldContain(expected);
        if (profile != "lean-crud")
        {
            integration.ShouldNotContain("invalid-argument");
            integration.ShouldNotContain("invalid-sample-name");
        }
    }

    /// <summary>
    /// The dashboards module (ddd and event-sourced): the request's conversion leaves the request record for its mappings,
    /// and the DELETE, which has no body, takes its id through an extension on the route value until #930 binds it.
    /// </summary>
    [Theory]
    [InlineData("saas-ai-react")]
    [InlineData("saas-standard-react", "backend.result-style=union", "frontend.dashboards=user-editable")]
    public void The_dashboards_endpoints_make_their_value_objects_in_mappings_of_the_api_project(string profile, params string[] overrides)
    {
        var files = Generate(profile, overrides);
        const string Endpoints = "src/Modules/Dashboards/Dashboards.Api/Endpoints/";

        files[Endpoints + "SaveDashboardRequestMappings.cs"].ShouldContain("extension(SaveDashboardRequest request)");
        files[Endpoints + "SaveDashboardRequestMappings.cs"].ShouldContain("public SaveDashboard ToSaveDashboard(Guid id)");
        files[Endpoints + "DashboardRouteMappings.cs"].ShouldContain("extension(Guid id)");
        files[Endpoints + "DashboardRouteMappings.cs"].ShouldContain("public RemoveDashboard ToRemoveDashboard()");
        files[Endpoints + "SaveDashboardRequest.cs"].ShouldNotContain("From(");
        files[Endpoints + "DashboardEndpoints.cs"].ShouldContain("request.ToSaveDashboard(id)");
        files[Endpoints + "DashboardEndpoints.cs"].ShouldContain("id.ToRemoveDashboard()");
        files[Endpoints + "DashboardEndpoints.cs"].ShouldNotContain("From(");
    }

    [Fact]
    public void Both_rules_are_generated_and_report_only_until_the_next_minor_release()
    {
        var files = WithBilling("saas-standard-react");

        files.Keys.ShouldContain($"tests/Architecture.Tests/Rules/{FactoryRule}.cs");
        files.Keys.ShouldContain($"tests/Architecture.Tests/Rules/{DtoRule}.cs");
        files.Keys.ShouldContain("tests/Architecture.Tests/Rules/BillingHandlersBuildNoDtos.cs");
        files["tests/Architecture.Tests/ReportOnlyRules.cs"].ShouldContain($"(\"{FactoryRule}\", \"0.13.0\"),");
        var module = files["tests/Architecture.Tests/ModuleReportOnlyRules/BillingReportOnlyRules.cs"];
        module.ShouldContain($"(\"{DtoRule}\", \"0.13.0\")");
        module.ShouldNotContain("BillingHandlersBuildNoDtos");
        WithBilling("lean-crud").Keys.ShouldContain($"tests/Architecture.Tests/Rules/{FactoryRule}.cs");
    }

    [Fact]
    public void Agents_md_states_the_conversions_in_both_directions_and_the_two_rules()
    {
        var agents = Generate("saas-strict-react")["AGENTS.md"];

        agents.ShouldContain("`<Request>Mappings`");
        agents.ShouldContain("`request.ToPayInvoice(id)`");
        agents.ShouldContain("`<Event>Mappings`");
        agents.ShouldContain("`To<Event>()`");
        agents.ShouldContain($"`{FactoryRule}`");
        agents.ShouldContain("OnlyMappingsBuildDtos`");
        agents.ShouldContain("fabric 0.13.0");
        agents.ShouldNotContain("An endpoint turns the request's primitives into value objects with `From`");
    }

    [Fact]
    public void An_endpoint_or_consumer_that_calls_a_value_objects_factory_is_reported_until_fabric_0_13_and_fails_from_then_on()
    {
        using var project = new GeneratedProject("saas-standard-react");
        project.AddModule("billing");
        project.Write("src/Contracts/Billing/SampleRenamedV1.cs", SampleRenamed);
        project.WriteTypes("src/Modules/Billing/Billing.Api/Endpoints", FactoryProbes);
        project.Write("src/Modules/Billing/Billing.Api/LooseSampleEndpoints.cs", LooseEndpoint);
        project.WriteTypes("src/Modules/Billing/Billing.Application/Consumers", ConsumerProbes);
        project.Build();

        var (reportedExitCode, reported) = project.Test(ArchitectureTests);

        reportedExitCode.ShouldBe(0, reported);
        reported.ShouldContain($"skipped Shop.Architecture.Tests.ArchitectureRulesTests.Rule_holds(rule: \"{FactoryRule}\")", customMessage: reported);
        reported.ShouldContain("Report-only until fabric 0.13.0", customMessage: reported);
        ShouldNameTheFactoryCalls(reported);

        RecordGenerator(project, "0.13.0");
        var (enforcedExitCode, enforced) = project.Test(ArchitectureTests);

        enforcedExitCode.ShouldNotBe(0, enforced);
        enforced.ShouldContain($"failed Shop.Architecture.Tests.ArchitectureRulesTests.Rule_holds(rule: \"{FactoryRule}\")", customMessage: enforced);
        ShouldNameTheFactoryCalls(enforced);
        enforced.ShouldContain("failed: 1", customMessage: enforced);
    }

    [Fact]
    public void A_type_outside_mappings_that_builds_a_dto_is_reported_until_fabric_0_13_and_fails_from_then_on()
    {
        using var project = new GeneratedProject("saas-standard-react");
        project.AddModule("billing");
        project.Write("src/Contracts/Billing/SampleRenamedV1.cs", SampleRenamed);
        project.WriteTypes("src/Modules/Billing/Billing.Application/DTOs", DtoProbes);
        project.WriteTypes("src/Modules/Billing/Billing.Api/Endpoints", DtoEndpoints);
        project.Write("src/Modules/Billing/Billing.Infrastructure/InvoiceArchive.cs", DtoAdapter);
        project.Write("src/Modules/Billing/Billing.Application/Consumers/SampleRenamedConsumer.cs", DtoConsumer);
        project.Build();

        var (reportedExitCode, reported) = project.Test(ArchitectureTests);

        reportedExitCode.ShouldBe(0, reported);
        reported.ShouldContain($"skipped Shop.Architecture.Tests.ArchitectureRulesTests.Rule_holds(rule: \"{DtoRule}\")", customMessage: reported);
        reported.ShouldContain("Report-only until fabric 0.13.0", customMessage: reported);
        ShouldNameTheBuiltDtos(reported);

        RecordGenerator(project, "0.13.0");
        var (enforcedExitCode, enforced) = project.Test(ArchitectureTests);

        enforcedExitCode.ShouldNotBe(0, enforced);
        enforced.ShouldContain($"failed Shop.Architecture.Tests.ArchitectureRulesTests.Rule_holds(rule: \"{DtoRule}\")", customMessage: enforced);
        ShouldNameTheBuiltDtos(enforced);
        enforced.ShouldContain("failed: 1", customMessage: enforced);
    }

    private static void ShouldNameTheFactoryCalls(string output)
    {
        output.ShouldContain("Shop.Modules.Billing.Api.Endpoints.InlineSampleEndpoints calls SampleName.From;", customMessage: output);
        output.ShouldContain("Shop.Modules.Billing.Api.Endpoints.TryingSampleEndpoints calls SampleName.TryFrom;", customMessage: output);
        output.ShouldContain("Shop.Modules.Billing.Api.Endpoints.ConvertingSampleRequest calls SampleName.From;", customMessage: output);
        output.ShouldContain("Shop.Modules.Billing.Api.LooseSampleEndpoints calls SampleId.From;", customMessage: output);
        output.ShouldContain("Shop.Modules.Billing.Application.Consumers.SampleRetitledConsumer calls SampleName.From;", customMessage: output);
        output.ShouldNotContain("Mappings calls", customMessage: output);
        output.ShouldNotContain("MappedSampleEndpoints calls", customMessage: output);
        output.ShouldNotContain("SampleRenamedConsumer calls", customMessage: output);
        output.ShouldNotContain("Endpoints.SampleEndpoints calls", customMessage: output);
        output.ShouldNotContain("Handler calls", customMessage: output);
    }

    private static void ShouldNameTheBuiltDtos(string output)
    {
        output.ShouldContain("Shop.Modules.Billing.Api.Endpoints.InlineInvoiceEndpoints builds InvoiceDto itself;", customMessage: output);
        output.ShouldContain("Shop.Modules.Billing.Infrastructure.InvoiceArchive builds DetailedInvoiceDto itself;", customMessage: output);
        output.ShouldContain("Shop.Modules.Billing.Application.Consumers.SampleRenamedConsumer builds InvoiceDto itself;", customMessage: output);
        output.ShouldNotContain("Mappings builds", customMessage: output);
        output.ShouldNotContain("MappedInvoiceEndpoints builds", customMessage: output);
        output.ShouldNotContain("InvoiceNotes builds", customMessage: output);
        output.ShouldNotContain("InvoiceDto builds", customMessage: output);
        output.ShouldNotContain("InvoiceArchive builds InvoiceDto", customMessage: output);
    }

    private static void RecordGenerator(GeneratedProject project, string version)
    {
        var path = Path.Combine(project.ProjectDirectory, "fabric.yaml");
        var lines = File.ReadAllLines(path);
        lines.Count(recorded => recorded.StartsWith("generator:", StringComparison.Ordinal)).ShouldBe(1);
        File.WriteAllLines(path, lines.Select(recorded => recorded.StartsWith("generator:", StringComparison.Ordinal) ? $"generator: {version}" : recorded));
    }

    private static Dictionary<string, string> WithBilling(string profile, params string[] overrides)
    {
        var files = Generate(profile, overrides);
        var record = FabricFile.Read(new StringReader(files[FabricFile.FileName]), FabricFile.FileName);
        var addition = Generator.AddModule(Repository.Catalog, Repository.Packs.Packs, record, "billing", []);
        addition.Errors.ShouldBeEmpty();
        foreach (var file in addition.Created)
        {
            files[file.Path] = file.Content;
        }

        return files;
    }

    private static Dictionary<string, string> Generate(string profile, params string[] overrides)
    {
        var generated = Generator.New(Repository.Catalog, Repository.Packs.Packs, "shop", profile, overrides);
        generated.Errors.ShouldBeEmpty();
        return generated.Files.ToDictionary(file => file.Path, file => file.Content);
    }
}
