using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Fabric.Core.Generation;

namespace Fabric.Packs.Tests;

/// <summary>
/// ADR-0030 at the HTTP edge: an identifier or value object binds itself from a route or query value with its own
/// <c>TryParse</c>, and a strict module's from a JSON body through the one converter every <c>IValueObject&lt;T&gt;</c>
/// shares. What its factory refuses answers 400 with the code <c>invalid-argument</c>, in every environment, without
/// any code in the endpoint. Against the host alone, so it runs without the AppHost's containers.
/// </summary>
[Collection(FixedPorts.Name)]
public sealed class ValueObjectBindingTests
{
    private const string Domain = "src/Modules/Billing/Billing.Domain/Samples/";
    private const string Application = "src/Modules/Billing/Billing.Application/";
    private const string Endpoints = "src/Modules/Billing/Billing.Api/Endpoints/SampleEndpoints.cs";

    private static readonly string[] StrictWithoutSignIn =
        ["module.style=ddd", "module.cqrs=logical", "module.ddd-depth=strict", "backend.auth=none"];

    private const string Probes = """
        using Microsoft.AspNetCore.Builder;
        using Microsoft.AspNetCore.Http;
        using Microsoft.AspNetCore.Routing;
        using Shop.BuildingBlocks.Api;
        using Shop.Modules.Billing.Domain.Samples;

        namespace Shop.Modules.Billing.Api.Endpoints;

        public sealed record RenameSampleRequest(
            SampleIdentifier Sample,
            SampleName Name);

        public sealed class ProbeEndpoints : IEndpoint
        {
            public void Map(IEndpointRouteBuilder endpoints)
            {
                endpoints.MapGet("/probes/{id}", (SampleIdentifier id, SampleName? name) => $"{id.Value} {name?.Value}").AllowAnonymous();
                endpoints.MapPost("/probes", (RenameSampleRequest request) => request).AllowAnonymous();
                endpoints.MapGet(
                    "/probes",
                    () => TypedResults.Problem(
                        statusCode: StatusCodes.Status400BadRequest,
                        extensions: new Dictionary<string, object?> { ["code"] = "billing.its-own" })).AllowAnonymous();
            }
        }
        """;

    [Theory]
    [InlineData("saas-standard-react")]
    [InlineData("saas-strict-react")]
    [InlineData("industrial-event-driven-mfe")]
    [InlineData("industrial-event-driven-mfe", "module.ddd-depth=strict")]
    public void The_samples_identifier_and_name_parse_themselves_and_the_endpoint_and_the_query_take_the_identifier(string profile, params string[] overrides)
    {
        var files = WithBilling(profile, overrides);

        files.Keys.ShouldContain("src/Kernel/ValueParsing.cs");
        files[Domain + "SampleIdentifier.cs"].ShouldContain("ValueParsing.TryParse<Guid, SampleIdentifier>(value, provider, TryFrom, out result);");
        files[Domain + "SampleName.cs"].ShouldContain("ValueParsing.TryParse<string, SampleName>(value, provider, TryFrom, out result);");
        files[Application + "Queries/GetSample/GetSample.cs"].ShouldContain("public sealed record GetSample(SampleIdentifier Id)");
        files[Endpoints].ShouldContain("\"/samples/{id}\"");
        files[Endpoints].ShouldContain("async (SampleIdentifier id, IDispatcher dispatcher, CancellationToken cancellationToken) =>");
        files["tests/Integration.Tests/BillingSamplesTests.cs"].ShouldContain("An_id_that_is_malformed_or_empty_is_refused_before_the_endpoint_runs");
    }

    [Fact]
    public void A_crud_module_has_no_value_objects_and_keeps_its_guid()
    {
        var files = WithBilling("lean-crud");

        files[Application + "Queries/GetSample/GetSample.cs"].ShouldContain("public sealed record GetSample(Guid Id)");
        files[Endpoints].ShouldContain("\"/samples/{id:guid}\"");
        files.Keys.ShouldNotContain("src/Kernel/ValueObjectJsonConverterFactory.cs");
    }

    [Fact]
    public void One_json_converter_in_the_kernel_serves_the_host_and_the_event_store()
    {
        var files = WithBilling("industrial-event-driven-mfe", "module.ddd-depth=strict");

        files.Keys.ShouldContain("src/Kernel/ValueObjectJsonConverterFactory.cs");
        files.Keys.ShouldContain("src/Kernel/ValueObjectJsonConverter.cs");
        files.Keys.ShouldNotContain("src/BuildingBlocks/EventStore/ValueObjectJsonConverterFactory.cs");
        files["src/BuildingBlocks/EventStore/ModuleEventStore.cs"].ShouldContain("json.Converters.Add(new ValueObjectJsonConverterFactory());");
        files["src/Host/Program.cs"].ShouldContain("ValueObjectJsonConverterFactory");
        WithBilling("saas-standard-react")["src/Host/Program.cs"].ShouldNotContain("ValueObjectJsonConverterFactory");
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task What_a_value_objects_factory_refuses_answers_400_invalid_argument_and_what_it_takes_binds(string environment)
    {
        using var project = Project();
        using var host = Start(project, environment);
        var sample = Guid.CreateVersion7();

        await ShouldBeInvalidArgumentAsync(await GetAsync(host, "/billing/samples/not-a-guid"));
        await ShouldBeInvalidArgumentAsync(await GetAsync(host, $"/billing/samples/{Guid.Empty}"));
        await ShouldBeInvalidArgumentAsync(await GetAsync(host, $"/billing/probes/{sample}?name=%20"));
        await ShouldBeInvalidArgumentAsync(await PostAsync(host, new JsonObject { ["sample"] = "not-a-guid", ["name"] = "Ada" }));
        await ShouldBeInvalidArgumentAsync(await PostAsync(host, new JsonObject { ["sample"] = Guid.Empty, ["name"] = "Ada" }));

        using var bound = await GetAsync(host, $"/billing/probes/{sample}?name=Ada");
        (await bound.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldBe($"{sample} Ada");
        using var read = await PostAsync(host, new JsonObject { ["sample"] = sample, ["name"] = "Ada" });
        (await read.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldBe($$"""{"sample":"{{sample}}","name":"Ada"}""");
        using var own = await GetAsync(host, "/billing/probes");
        (await CodeAsync(own)).ShouldBe("billing.its-own");

        if (environment == "Development")
        {
            using var described = await GetAsync(host, "/openapi/v1.json");
            var document = JsonNode.Parse(await described.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!;
            Parameter(document, "/billing/samples/{id}", "id").ToJsonString().ShouldBe("""{"type":"string","format":"uuid"}""");
            Parameter(document, "/billing/probes/{id}", "name").ToJsonString().ShouldBe("""{"type":"string"}""");
        }
    }

    private static JsonNode Parameter(JsonNode document, string path, string name) =>
        document["paths"]![path]!["get"]!["parameters"]!.AsArray().Single(parameter => (string?)parameter!["name"] == name)!["schema"]!;

    private static GeneratedProject Project()
    {
        var project = new GeneratedProject("lean-crud", StrictWithoutSignIn);
        project.AddModule("billing");
        project.WriteTypes("src/Modules/Billing/Billing.Api/Endpoints", Probes);
        project.Build();
        return project;
    }

    private static RunningHost Start(GeneratedProject project, string environment) =>
        project.StartHost(new Dictionary<string, string>
        {
            // Never connected to: nothing here reaches the database.
            ["ConnectionStrings__database"] = "Host=127.0.0.1;Port=1;Database=postgres;Username=postgres;Password=unused",
            ["ASPNETCORE_ENVIRONMENT"] = environment,
        });

    private static Task<HttpResponseMessage> GetAsync(RunningHost host, string path) =>
        host.SendOnceListeningAsync(() => new HttpRequestMessage(HttpMethod.Get, new Uri(path, UriKind.Relative)));

    private static Task<HttpResponseMessage> PostAsync(RunningHost host, JsonObject body) =>
        host.SendOnceListeningAsync(() => new HttpRequestMessage(HttpMethod.Post, new Uri("/billing/probes", UriKind.Relative))
        {
            Content = JsonContent.Create(body),
        });

    private static async Task ShouldBeInvalidArgumentAsync(HttpResponseMessage response)
    {
        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, $"{response.RequestMessage?.RequestUri}: {body}");
            var mediaType = response.Content.Headers.ContentType.ShouldNotBeNull($"{response.RequestMessage?.RequestUri}: {body}").MediaType;
            mediaType.ShouldBe("application/problem+json", body);
            (await CodeAsync(response)).ShouldBe("invalid-argument", body);
        }
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response)
    {
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        return problem.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    private static Dictionary<string, string> WithBilling(string profile, params string[] overrides)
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
