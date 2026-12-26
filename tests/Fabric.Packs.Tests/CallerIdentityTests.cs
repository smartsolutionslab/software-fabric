using Fabric.Core.Generation;

namespace Fabric.Packs.Tests;

/// <summary>
/// The caller's identity, in every identity provider's pack (#928): <c>user.SubjectId()</c> is the person a token names,
/// a Guid other than the empty one, and every module's group requires one. A token that names none is refused with 403
/// and the code <c>&lt;module&gt;.identity-incomplete</c> by authorization, before the endpoint binds its parameters, so a
/// module's Api project can bind a caller type of its own from the token. The generated <c>tests/Identity.Tests</c>
/// prove both on a loopback host.
/// </summary>
public sealed class CallerIdentityTests
{
    private const string Profile = "saas-standard-react";

    private const string BillingCallerTests = """
        using System.Net;
        using System.Security.Claims;
        using System.Text.Encodings.Web;
        using System.Text.Json;
        using Shop.BuildingBlocks.Messaging;
        using Shop.Modules.Billing.Api;
        using Microsoft.AspNetCore.Authentication;
        using Microsoft.AspNetCore.Builder;
        using Microsoft.AspNetCore.Hosting;
        using Microsoft.Extensions.DependencyInjection;
        using Microsoft.Extensions.Logging;
        using Microsoft.Extensions.Options;

        namespace Shop.Modules.Billing.Tests;

        public sealed class BillingCallerTests
        {
            [Fact]
            public async Task The_modules_group_refuses_a_token_that_names_no_person_with_the_modules_code()
            {
                var cancellationToken = TestContext.Current.CancellationToken;
                await using var app = await StartAsync(cancellationToken);
                using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
                client.DefaultRequestHeaders.Add("X-Signed-In", "yes");

                using var response = await client.GetAsync(new Uri("/billing/samples", UriKind.Relative), cancellationToken);

                response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
                using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
                problem.RootElement.GetProperty("code").GetString().ShouldBe("billing.identity-incomplete");
            }

            [Fact]
            public async Task A_token_that_names_no_person_is_refused_before_the_endpoint_binds_a_malformed_id()
            {
                var cancellationToken = TestContext.Current.CancellationToken;
                await using var app = await StartAsync(cancellationToken);
                using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
                client.DefaultRequestHeaders.Add("X-Signed-In", "yes");

                using var response = await client.GetAsync(
                    new Uri("/billing/samples/not-a-guid", UriKind.Relative),
                    cancellationToken);

                response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
                using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
                problem.RootElement.GetProperty("code").GetString().ShouldBe("billing.identity-incomplete");
            }

            [Fact]
            public async Task The_modules_group_still_challenges_a_caller_without_a_token()
            {
                var cancellationToken = TestContext.Current.CancellationToken;
                await using var app = await StartAsync(cancellationToken);
                using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };

                using var response = await client.GetAsync(new Uri("/billing/samples", UriKind.Relative), cancellationToken);

                response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            }

            private static async Task<WebApplication> StartAsync(CancellationToken cancellationToken)
            {
                var builder = WebApplication.CreateSlimBuilder();
                builder.WebHost.UseUrls("http://127.0.0.1:0");
                builder.Logging.ClearProviders();
                builder.Services.AddAuthentication("test")
                    .AddScheme<AuthenticationSchemeOptions, SignedInWithoutASubject>(
                        "test",
                        null);
                builder.Services.AddAuthorization().AddPersonRequirement();
                builder.Services.AddSingleton(Substitute.For<IDispatcher>());
                var app = builder.Build();
                app.UseAuthentication();
                app.UseAuthorization();
                new BillingModule().MapEndpoints(app);
                await app.StartAsync(cancellationToken);
                return app;
            }

            /// <summary>Signs in a request with the header X-Signed-In as a user with a name and no subject.</summary>
            private sealed class SignedInWithoutASubject(
                IOptionsMonitor<AuthenticationSchemeOptions> options,
                ILoggerFactory logger,
                UrlEncoder encoder)
                : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
            {
                protected override Task<AuthenticateResult> HandleAuthenticateAsync()
                {
                    if (!Request.Headers.ContainsKey("X-Signed-In")) return Task.FromResult(AuthenticateResult.NoResult());

                    var name = new Claim("name", "developer");
                    var identity = new ClaimsIdentity([name], "test");
                    var user = new ClaimsPrincipal(identity);
                    return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(user, "test")));
                }
            }
        }
        """;

    public static TheoryData<string> Providers => new() { "keycloak", "generic-oidc", "entra-id" };

    [Theory]
    [MemberData(nameof(Providers))]
    public void Every_identity_provider_gives_the_subject_id_and_requires_a_person_on_every_modules_group(string provider)
    {
        var files = Files($"backend.auth={provider}");

        files["src/BuildingBlocks/Modules/ModuleEndpoints.cs"].ShouldContain("RequireAPerson()");
        files.ShouldContainKey("tests/Identity.Tests/SubjectIdTests.cs");
        files.ShouldContainKey("tests/Identity.Tests/PersonRequirementTests.cs");
        files["Solution.slnx"].ShouldContain("<Project Path=\"tests/Identity.Tests/Identity.Tests.csproj\" />");
        var agents = files["AGENTS.md"];
        agents.ShouldContain("SubjectId()");
        agents.ShouldContain("identity-incomplete");
        agents.ShouldContain("BindAsync");
    }

    [Fact]
    public void Entra_id_names_the_person_by_the_object_id_not_the_pairwise_subject()
    {
        var subject = Files("backend.auth=entra-id")["src/BuildingBlocks/Identity/SubjectClaims.cs"];

        subject.ShouldContain("\"oid\"");
        subject.ShouldNotContain("\"sub\"");
    }

    [Fact]
    public void Without_authentication_no_module_requires_a_person()
    {
        var files = Files("backend.auth=none", "backend.tenancy=none");

        files["src/BuildingBlocks/Modules/ModuleEndpoints.cs"].ShouldNotContain("RequireAPerson");
        files.Keys.ShouldNotContain(path => path.StartsWith("tests/Identity.Tests/", StringComparison.Ordinal) || path.StartsWith("src/BuildingBlocks/Identity/", StringComparison.Ordinal));
    }

    [Fact]
    public void A_modules_group_refuses_a_token_without_a_person_and_the_identity_tests_pass()
    {
        using var project = new GeneratedProject(Profile);
        project.AddModule("billing");
        project.Write("tests/Modules/Billing.Tests/BillingCallerTests.cs", BillingCallerTests);
        project.Build();

        var (identityExitCode, identityOutput) = project.Test("tests/Identity.Tests/Identity.Tests.csproj");
        identityExitCode.ShouldBe(0, identityOutput);
        identityOutput.ShouldContain("failed: 0");
        identityOutput.ShouldContain("succeeded: 22");

        var (moduleExitCode, moduleOutput) = project.Test("tests/Modules/Billing.Tests/Billing.Tests.csproj");
        moduleExitCode.ShouldBe(0, moduleOutput);
        moduleOutput.ShouldContain("failed: 0");

        var (architectureExitCode, architectureOutput) = project.Test("tests/Architecture.Tests/Architecture.Tests.csproj");
        architectureExitCode.ShouldBe(0, architectureOutput);
        architectureOutput.ShouldContain("failed: 0");
    }

    /// <summary>
    /// A generic provider's subject may be opaque (Auth0's <c>auth0|...</c>, Google's numeric id): it names the
    /// name-based UUID of the token's issuer and itself, and the generated <c>tests/Identity.Tests</c> prove it, as
    /// they prove a Guid subject kept as it is and an opaque one without an issuer refused.
    /// </summary>
    [Fact]
    public void A_generic_providers_opaque_subject_names_a_person_derived_from_its_issuer()
    {
        using var project = new GeneratedProject(Profile, "backend.auth=generic-oidc");
        project.Build();

        var (exitCode, output) = project.Test("tests/Identity.Tests/Identity.Tests.csproj");

        exitCode.ShouldBe(0, output);
        output.ShouldContain("failed: 0");
        output.ShouldContain("succeeded: 29");
    }

    /// <summary>Entra ID names the person by another claim, so its requirement and the default policy beside it have tests of their own.</summary>
    [Fact]
    public void An_entra_id_project_requires_a_person_and_the_default_policy_on_a_modules_group()
    {
        using var project = new GeneratedProject(Profile, "backend.auth=entra-id");
        project.Build();

        var (exitCode, output) = project.Test("tests/Identity.Tests/Identity.Tests.csproj");

        exitCode.ShouldBe(0, output);
        output.ShouldContain("failed: 0");
        output.ShouldContain("succeeded: 25");
    }

    private static Dictionary<string, string> Files(params string[] overrides)
    {
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", Profile, overrides);
        generated.Errors.ShouldBeEmpty();
        return generated.Files.ToDictionary(file => file.Path, file => file.Content);
    }
}
