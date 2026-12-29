using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Fabric.Core.Generation;

namespace Fabric.Packs.Tests;

/// <summary>
/// ADR-0030 D4: a project with sign-in gives every module <c>&lt;Module&gt;Caller(Guid Person)</c> in its Api project,
/// which an endpoint takes as a parameter. It binds the person the token names and nothing without one, which the host
/// answers with 400 <c>invalid-argument</c>; the request's mapping makes the module's own identifier of it. The type is
/// the same for every module style, depth and identity provider, and the OpenAPI document does not show it.
/// </summary>
[Collection(FixedPorts.Name)]
public sealed class ModuleCallerTests
{
    private const string Probes = """
        using Microsoft.AspNetCore.Builder;
        using Microsoft.AspNetCore.Http;
        using Microsoft.AspNetCore.Mvc;
        using Microsoft.AspNetCore.Routing;
        using Shop.BuildingBlocks.Api;
        using Shop.Modules.Billing.Application.Queries.GetSample;
        using Shop.Modules.Billing.Domain.Samples;

        namespace Shop.Modules.Billing.Api.Endpoints;

        public sealed record ReadMineRequest(string Reason);

        public static class ReadMineRequestMappings
        {
            extension(ReadMineRequest request)
            {
                public GetSample ToGetSample(BillingCaller caller)
                {
                    Ensure.That(request).IsNotNull();
                    Ensure.That(caller).IsNotNull();

                    return new(SampleIdentifier.From(caller.Person));
                }
            }
        }

        public sealed record ForgedRequest(BillingCaller Caller);

        public sealed class ProbeEndpoints : IEndpoint
        {
            public void Map(IEndpointRouteBuilder endpoints)
            {
                endpoints.MapPost(
                    "/probes/mine",
                    (ReadMineRequest request, BillingCaller caller) => TypedResults.Ok(request.ToGetSample(caller).Id.Value));
                endpoints.MapGet("/probes/open", (BillingCaller caller) => TypedResults.Ok(caller.Person)).AllowAnonymous();
                endpoints.MapPost("/probes/forged", (ForgedRequest request) => TypedResults.Ok(request.Caller.Person));
                endpoints.MapPost("/probes/body", ([FromBody] BillingCaller caller) => TypedResults.Ok(caller.Person));
            }
        }
        """;

    private const string SignedInTests = """"
        using System.Net;
        using System.Net.Http.Json;
        using System.Security.Claims;
        using System.Text.Encodings.Web;
        using Shop.BuildingBlocks.Messaging;
        using Shop.Modules.Billing.Api;
        using Shop.Modules.Billing.Api.Endpoints;
        using Microsoft.AspNetCore.Authentication;
        using Microsoft.AspNetCore.Builder;
        using Microsoft.AspNetCore.Hosting;
        using Microsoft.Extensions.DependencyInjection;
        using Microsoft.Extensions.Logging;
        using Microsoft.Extensions.Options;

        namespace Shop.Modules.Billing.Tests;

        public sealed class SignedInCallerTests
        {
            [Fact]
            public async Task The_person_of_the_token_reaches_the_query_as_the_modules_identifier()
            {
                var cancellationToken = TestContext.Current.CancellationToken;
                var person = Guid.CreateVersion7();
                await using var app = await StartAsync(cancellationToken);

                using var response = await PostAsync(app, $"{person}", cancellationToken);

                response.StatusCode.ShouldBe(HttpStatusCode.OK);
                (await response.Content.ReadFromJsonAsync<Guid>(cancellationToken)).ShouldBe(person);
            }

            [Fact]
            public async Task A_token_that_names_no_person_is_refused_before_the_caller_is_bound()
            {
                var cancellationToken = TestContext.Current.CancellationToken;
                await using var app = await StartAsync(cancellationToken);

                using var response = await PostAsync(app, "developer", cancellationToken);

                response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
                (await response.Content.ReadAsStringAsync(cancellationToken)).ShouldContain("billing.identity-incomplete");
            }

            [Theory]
            [InlineData("/billing/probes/forged", """{ "caller": { "person": "0198c8a8-6a4e-7d0c-9c55-0c4f3a1e2b7d" } }""")]
            [InlineData("/billing/probes/body", """{ "person": "0198c8a8-6a4e-7d0c-9c55-0c4f3a1e2b7d" }""")]
            public async Task A_body_never_says_who_calls(
                string path,
                string body)
            {
                var cancellationToken = TestContext.Current.CancellationToken;
                await using var app = await StartAsync(cancellationToken);
                using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
                client.DefaultRequestHeaders.Add("X-Subject", $"{Guid.CreateVersion7()}");
                using var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");

                using var response = await client.PostAsync(new Uri(path, UriKind.Relative), content, cancellationToken);

                response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            }

            private static async Task<HttpResponseMessage> PostAsync(
                WebApplication app,
                string subject,
                CancellationToken cancellationToken)
            {
                using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
                client.DefaultRequestHeaders.Add("X-Subject", subject);
                var request = new ReadMineRequest("probe");
                return await client.PostAsJsonAsync(
                    new Uri("/billing/probes/mine", UriKind.Relative),
                    request,
                    cancellationToken);
            }

            private static async Task<WebApplication> StartAsync(CancellationToken cancellationToken)
            {
                var builder = WebApplication.CreateSlimBuilder();
                builder.WebHost.UseUrls("http://127.0.0.1:0");
                builder.Logging.ClearProviders();
                builder.Services.AddAuthentication("test")
                    .AddScheme<AuthenticationSchemeOptions, SubjectHeader>("test", null);
                builder.Services.AddAuthorization().AddPersonRequirement();
                builder.Services.AddSingleton(Substitute.For<IDispatcher>());
                var app = builder.Build();
                app.UseAuthentication();
                app.UseAuthorization();
                new BillingModule().MapEndpoints(app);
                await app.StartAsync(cancellationToken);
                return app;
            }

            /// <summary>Signs a request in as the subject its header X-Subject names.</summary>
            private sealed class SubjectHeader(
                IOptionsMonitor<AuthenticationSchemeOptions> options,
                ILoggerFactory logger,
                UrlEncoder encoder)
                : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
            {
                protected override Task<AuthenticateResult> HandleAuthenticateAsync()
                {
                    var subject = new Claim("sub", Request.Headers["X-Subject"].ToString());
                    var identity = new ClaimsIdentity([subject], "test");
                    var user = new ClaimsPrincipal(identity);
                    return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(user, "test")));
                }
            }
        }
        """";

    private const string ArchitectureTests = "tests/Architecture.Tests/Architecture.Tests.csproj";

    private const string Rule = "OnlyTheTokenNamesTheCaller";

    /// <summary>A caller in every place a request fills, and as the bare parameter, captured by a lambda, that is right.</summary>
    private const string RuleProbes = """
        using Microsoft.AspNetCore.Builder;
        using Microsoft.AspNetCore.Http;
        using Microsoft.AspNetCore.Mvc;
        using Microsoft.AspNetCore.Routing;
        using Shop.BuildingBlocks.Api;

        namespace Shop.Modules.Billing.Api.Endpoints;

        public sealed record BodyRequest(BillingCaller Caller);

        public sealed record ListRequest(IReadOnlyDictionary<string, List<BillingCaller[]>> Callers);

        public sealed class FieldRequest
        {
            private BillingCaller? kept;

            public void Keep(BillingCaller caller) => kept = caller;

            public Guid Person() => kept is null ? Guid.Empty : kept.Person;
        }

        public sealed record Outer(string Name)
        {
            public sealed record Inner(BillingCaller Caller);
        }

        public record Envelope<T>(T Value);

        public sealed record DerivedRequest(string Name) : Envelope<BillingCaller>(new BillingCaller(Guid.Empty));

        public sealed record BareRequest(string Name);

        public static class BareRequestMappings
        {
            extension(BareRequest request)
            {
                public string ToText(BillingCaller caller) => $"{request.Name} {caller.Person}";
            }
        }

        public static class BillingCallerMappings
        {
            extension(BillingCaller caller)
            {
                public string ToText() => $"{caller.Person}";
            }
        }

        public sealed class BareEndpoints : IEndpoint
        {
            public void Map(IEndpointRouteBuilder endpoints)
            {
                endpoints.MapPost("/bare", (BareRequest request, BillingCaller caller) => request.ToText(caller));
                endpoints.MapGet(
                    "/bare/async",
                    async (BillingCaller caller, CancellationToken cancellationToken) =>
                    {
                        await Task.Delay(1, cancellationToken);
                        string[] names = ["a", "b"];
                        return names.Select(name => $"{name} {caller.ToText()}").ToArray();
                    });
            }
        }

        public sealed class GenericEndpoints : IEndpoint
        {
            public void Map(IEndpointRouteBuilder endpoints) =>
                endpoints.MapPost("/generic", (Envelope<BillingCaller> envelope) => envelope.Value.ToText());
        }

        public sealed class FromBodyEndpoints : IEndpoint
        {
            public void Map(IEndpointRouteBuilder endpoints) =>
                endpoints.MapPost("/from-body", ([FromBody] BillingCaller caller) => caller.ToText());
        }

        public sealed class FromServicesEndpoints : IEndpoint
        {
            public void Map(IEndpointRouteBuilder endpoints) => endpoints.MapPost("/from-services", Handle);

            private static string Handle([FromServices] BillingCaller caller) => caller.ToText();
        }

        public sealed class AsParametersEndpoints : IEndpoint
        {
            public void Map(IEndpointRouteBuilder endpoints) =>
                endpoints.MapGet("/as-parameters", ([AsParameters] BillingCaller caller) => caller.ToText());
        }
        """;

    private static readonly string[] Forgeable =
    [
        "BodyRequest.Caller",
        "ListRequest.Callers",
        "FieldRequest.kept",
        "Outer+Inner.Caller",
        "DerivedRequest derives from",
        "GenericEndpoints takes envelope",
        "FromBodyEndpoints takes caller with [FromBody]",
        "FromServicesEndpoints takes caller with [FromServices]",
        "AsParametersEndpoints takes caller with [AsParameters]",
    ];

    [Theory]
    [InlineData("lean-crud", "backend.auth=keycloak")]
    [InlineData("saas-standard-react", "backend.auth=keycloak")]
    [InlineData("saas-standard-react", "backend.auth=generic-oidc")]
    [InlineData("saas-strict-react", "backend.auth=entra-id")]
    [InlineData("industrial-event-driven-mfe")]
    [InlineData("industrial-event-driven-mfe", "module.ddd-depth=strict")]
    [InlineData("saas-services-vue")]
    public void Every_module_of_a_project_with_sign_in_has_the_same_caller_in_its_api_project_alone(
        string profile,
        params string[] overrides)
    {
        var files = WithBilling(profile, overrides);

        files["src/Modules/Billing/Billing.Api/BillingCaller.cs"].ReplaceLineEndings("\n").ShouldEndWith("""
            [JsonConverter(typeof(NotFromJson<BillingCaller>))]
            public sealed record BillingCaller(Guid Person)
            {
                public static ValueTask<BillingCaller?> BindAsync(HttpContext context)
                {
                    Ensure.That(context).IsNotNull();

                    var caller = context.User.SubjectId() is { } person
                        ? new BillingCaller(person)
                        : null;
                    return ValueTask.FromResult(caller);
                }
            }

            """.ReplaceLineEndings("\n"));
        files.Keys.ShouldContain("tests/Modules/Billing.Tests/BillingCallerBindingTests.cs");
        files.Keys.Where(path => path.StartsWith("src/Modules/Billing/", StringComparison.Ordinal) && !path.Contains("/Billing.Api/", StringComparison.Ordinal))
            .ShouldAllBe(path => !files[path].Contains("BillingCaller", StringComparison.Ordinal));
        files["AGENTS.md"].ShouldContain("`<Module>Caller caller`");
        files["AGENTS.md"].ShouldNotContain("ValueTask<Caller?>");
    }

    [Fact]
    public void A_module_a_pack_brings_has_its_caller_too()
    {
        var files = Files("saas-standard-react", "frontend.dashboards=user-editable");

        files.Keys.ShouldContain("src/Modules/Dashboards/Dashboards.Api/DashboardsCaller.cs");
    }

    [Fact]
    public void Without_authentication_no_module_has_a_caller()
    {
        var files = WithBilling("saas-standard-react", "backend.auth=none", "backend.tenancy=none");

        files.Keys.ShouldNotContain(path => path.Contains("Caller", StringComparison.Ordinal) && path.Contains("/Modules/", StringComparison.Ordinal));
        files["AGENTS.md"].ShouldNotContain("<Module>Caller");
    }

    /// <summary>
    /// The host as fabric writes it, with its problem details: an endpoint open to anyone that takes the caller answers a
    /// request without a person 400 <c>invalid-argument</c>, never a caller with an empty Guid.
    /// </summary>
    [Fact]
    public async Task The_caller_reaches_the_use_case_and_without_a_person_the_host_answers_400_and_the_document_does_not_show_it()
    {
        using var project = new GeneratedProject("lean-crud", "module.style=ddd", "module.cqrs=logical", "module.ddd-depth=strict");
        project.AddModule("billing");
        project.WriteTypes("src/Modules/Billing/Billing.Api/Endpoints", Probes);
        project.Write("tests/Modules/Billing.Tests/SignedInCallerTests.cs", SignedInTests);
        project.Build();

        ShouldPass(project, "tests/Modules/Billing.Tests/Billing.Tests.csproj");

        // The probes that forge a caller are findings of the rule, which 0.14.0 only reports.
        RecordGenerator(project, "0.14.0");
        ShouldPass(project, "tests/Architecture.Tests/Architecture.Tests.csproj");

        foreach (var environment in (string[])["Development", "Production"])
        {
            using var host = project.StartHost(Settings(environment));
            using var refused = await GetAsync(host, "/billing/probes/open");
            var body = await refused.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            refused.StatusCode.ShouldBe(HttpStatusCode.BadRequest, body);
            using var problem = JsonDocument.Parse(body);
            problem.RootElement.GetProperty("code").GetString().ShouldBe("invalid-argument", body);

            if (environment == "Development")
            {
                using var described = await GetAsync(host, "/openapi/v1.json");
                var text = await described.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
                var paths = JsonNode.Parse(text)!["paths"]!;
                foreach (var operation in (JsonNode[])[paths["/billing/probes/open"]!["get"]!, paths["/billing/probes/mine"]!["post"]!])
                {
                    operation["parameters"].ShouldBeNull(text);
                    operation.ToJsonString().ShouldNotContain("caller");
                }
            }
        }
    }

    [Theory]
    [InlineData("lean-crud", "backend.auth=entra-id", "backend.test.assertions=awesome-assertions")]
    [InlineData("industrial-event-driven-mfe", "backend.auth=generic-oidc")]
    public void A_modules_own_tests_prove_its_caller_with_every_style_and_provider(
        string profile,
        params string[] overrides)
    {
        using var project = new GeneratedProject(profile, overrides);
        project.AddModule("billing");
        project.Build();

        ShouldPass(project, "tests/Modules/Billing.Tests/Billing.Tests.csproj");
        ShouldPass(project, "tests/Architecture.Tests/Architecture.Tests.csproj");
    }

    /// <summary>A module may be called what the generated code names: Claim is a type of the framework too.</summary>
    [Fact]
    public void A_module_named_like_a_type_the_callers_files_use_builds_and_its_tests_pass()
    {
        using var project = new GeneratedProject("lean-crud");
        project.AddModule("claim");
        project.AddModule("caller");
        project.AddModule("person");
        project.Build();

        ShouldPass(project, "tests/Modules/Claim.Tests/Claim.Tests.csproj");
        ShouldPass(project, "tests/Modules/Caller.Tests/Caller.Tests.csproj");
        ShouldPass(project, "tests/Modules/Person.Tests/Person.Tests.csproj");
    }

    /// <summary>
    /// The caller is who the token names, never what a request says: only a bare parameter binds it from the token. The
    /// rule lists every other place, and is report-only until fabric 0.15.0 (ADR-0021).
    /// </summary>
    [Fact]
    public void A_caller_that_a_request_could_fill_is_a_finding_and_a_bare_parameter_is_none()
    {
        using var project = new GeneratedProject("lean-crud");
        project.AddModule("billing");
        project.WriteTypes("src/Modules/Billing/Billing.Api/Endpoints", RuleProbes);
        project.Build();

        RecordGenerator(project, "0.14.0");
        var (reportedExitCode, reported) = project.Test(ArchitectureTests);

        reportedExitCode.ShouldBe(0, reported);
        reported.ShouldContain("Report-only until fabric 0.15.0", customMessage: reported);
        ShouldNameTheForgeable(reported);

        RecordGenerator(project, "0.15.0");
        var (enforcedExitCode, enforced) = project.Test(ArchitectureTests);

        enforcedExitCode.ShouldNotBe(0, enforced);
        enforced.ShouldContain($"failed Shop.Architecture.Tests.ArchitectureRulesTests.Rule_holds(rule: \"{Rule}\")", customMessage: enforced);
        enforced.ShouldContain("failed: 1", customMessage: enforced);
        ShouldNameTheForgeable(enforced);
    }

    private static void RecordGenerator(GeneratedProject project, string version)
    {
        var record = Path.Combine(project.ProjectDirectory, FabricFile.FileName);
        var lines = File.ReadAllLines(record);
        File.WriteAllLines(record, lines.Select(line => line.StartsWith("generator:", StringComparison.Ordinal) ? $"generator: {version}" : line));
    }

    [Fact]
    public void Without_authentication_there_is_no_rule_on_callers()
    {
        var files = Files("lean-crud", "backend.auth=none");

        files.Keys.ShouldNotContain(path => path.Contains(Rule, StringComparison.Ordinal));
        files["tests/Architecture.Tests/ReportOnlyRules.cs"].ShouldNotContain(Rule);
    }

    /// <summary>A model fills a tool's request, so a request that says whose data it reads is no tool.</summary>
    [Theory]
    [InlineData("backend.llm=openai", "backend.llm.agents=agent-framework")]
    [InlineData("backend.mcp=server")]
    public void The_agent_rules_say_a_request_made_from_the_caller_is_never_a_tool(params string[] overrides)
    {
        Files("saas-standard-react", overrides)["AGENTS.md"].ShouldContain("Never make a tool of a request that holds an identifier made from the caller");
        Files("lean-crud", [.. overrides, "backend.auth=none"])["AGENTS.md"].ShouldNotContain("made from the caller");
    }

    private static void ShouldNameTheForgeable(string output)
    {
        foreach (var place in Forgeable)
        {
            output.ShouldContain(place, customMessage: output);
        }

        output.ShouldNotContain("BareEndpoints", customMessage: output);
        output.ShouldNotContain("BareRequestMappings", customMessage: output);
    }

    private static void ShouldPass(GeneratedProject project, string tests)
    {
        var (exitCode, output) = project.Test(tests);
        exitCode.ShouldBe(0, output);
        output.ShouldContain("failed: 0");
    }

    /// <summary>What the host needs to start; neither the database nor the identity provider is ever reached.</summary>
    private static Dictionary<string, string> Settings(string environment) => new()
    {
        ["ConnectionStrings__database"] = "Host=127.0.0.1;Port=1;Database=postgres;Username=postgres;Password=unused",
        ["Authentication__Authority"] = "https://localhost/realms/unused",
        ["ASPNETCORE_ENVIRONMENT"] = environment,
    };

    private static Task<HttpResponseMessage> GetAsync(RunningHost host, string path) =>
        host.SendOnceListeningAsync(() => new HttpRequestMessage(HttpMethod.Get, new Uri(path, UriKind.Relative)));

    private static Dictionary<string, string> Files(string profile, params string[] overrides)
    {
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", profile, overrides);
        generated.Errors.ShouldBeEmpty();
        return generated.Files.ToDictionary(file => file.Path, file => file.Content);
    }

    private static Dictionary<string, string> WithBilling(string profile, params string[] overrides)
    {
        var files = Files(profile, overrides);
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
