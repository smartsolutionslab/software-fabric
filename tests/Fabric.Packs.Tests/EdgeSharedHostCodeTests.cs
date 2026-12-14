using System.Net;
using System.Text.Json;
using Fabric.Core.Generation;

namespace Fabric.Packs.Tests;

/// <summary>
/// <c>backend.topology: services</c> (#925): the edge compiles only the part of src/Host the packs share with it,
/// <c>src/Host/Shared/</c>, and none of the services' packages, so it carries neither Wolverine nor the AG-UI server; and
/// it answers errors with the problem details every host answers them with.
/// </summary>
[Collection(FixedPorts.Name)]
public sealed class EdgeSharedHostCodeTests
{
    private static readonly string[] Services = ["backend.topology=services", "backend.tenancy=none"];

    /// <summary>Two endpoints of the project's own on the edge: one a guard refuses, one that fails as a bug would.</summary>
    private const string FailingEdgeEndpoints = """
        app.MapPost("/guarded/{amount:int}", (int amount) =>
        {
            Ensure.That(amount).AtLeast(0);
            return Results.NoContent();
        }).AllowAnonymous();
        app.MapPost("/broken", string () => throw new InvalidOperationException("connection string Password=hunter2")).AllowAnonymous();
        app.MapReverseProxy();
        """;

    [Fact]
    public void The_edge_compiles_only_src_host_shared_and_the_packages_the_edge_names_and_answers_with_problem_details()
    {
        var files = Generate("saas-ai-react", [.. Services, "backend.bus.transport=rabbitmq"]);

        var edge = files["src/Edge/Edge.csproj"];
        edge.ShouldContain("""<Compile Include="../Host/Shared/**/*.cs" """);
        edge.ShouldNotContain("""<Compile Include="../Host/**/*.cs" """);
        edge.ShouldNotContain("WolverineFx", customMessage: "the edge runs no consumer without a realtime option.");
        edge.ShouldNotContain("AGUI", customMessage: "the edge forwards agent runs; it speaks no AG-UI itself.");
        files.Keys.ShouldNotContain(path => path.StartsWith("src/Host/Shared/", StringComparison.Ordinal) && path.Contains("Messaging", StringComparison.Ordinal));
        files.Keys.ShouldNotContain(path => path.StartsWith("src/Host/Shared/", StringComparison.Ordinal) && path.Contains("AgentUi", StringComparison.Ordinal));

        var program = files["src/Edge/Program.cs"];
        program.ShouldContain("builder.Services.AddErrorResponses();");
        program.ShouldContain("app.UseExceptionHandler();");
    }

    [Theory]
    [InlineData("keycloak", "KeycloakRoleClaims.cs")]
    [InlineData("generic-oidc", "OidcRoleClaims.cs")]
    [InlineData("entra-id", "EntraRoleClaims.cs")]
    public void With_services_the_role_rule_exempts_the_role_mapping_where_it_now_lies_and_nothing_else_there(string auth, string mapping)
    {
        var files = Generate("saas-ai-react", [.. Services, "backend.bus.transport=rabbitmq", $"backend.auth={auth}", "backend.authorization=roles"]);

        files.Keys.ShouldContain($"src/Host/Shared/{mapping}");
        var rule = files["tests/Architecture.Tests/Rules/OnlyModulePoliciesCheckRoles.cs"];
        rule.ShouldContain($"private const string RoleMapping = \"src/Host/Shared/{mapping}\";");
    }

    [Fact]
    public void A_monolith_keeps_its_host_code_where_it_was()
    {
        var files = Generate("saas-standard-react", []);

        files.Keys.ShouldNotContain(path => path.StartsWith("src/Host/Shared/", StringComparison.Ordinal));
        files.Keys.ShouldContain("src/Host/CurrentUser.cs");
    }

    [Fact]
    public async Task The_edge_builds_without_wolverine_and_answers_a_failed_guard_400_and_a_bug_500_problem_details()
    {
        using var project = new GeneratedProject("saas-standard-react", [.. Services, "backend.bus.transport=rabbitmq"]);
        project.AddModule("billing");
        var program = Path.Combine(project.ProjectDirectory, "src", "Edge", "Program.cs");
        var content = File.ReadAllText(program);
        content.ShouldContain("app.MapReverseProxy();\n");
        File.WriteAllText(program, content.Replace("app.MapReverseProxy();\n", FailingEdgeEndpoints, StringComparison.Ordinal));
        project.Build();

        var output = Path.Combine(project.ProjectDirectory, "src", "Edge", "bin", "Release", GeneratedProject.TargetFramework);
        // BuildingBlocks brings Wolverine's core for the modules' unit of work; the services' runtime is what stays off the edge.
        foreach (var servicesOnly in new[] { "Wolverine.RabbitMQ.dll", "Wolverine.Postgresql.dll", "Wolverine.RuntimeCompilation.dll" })
        {
            File.Exists(Path.Combine(output, servicesOnly)).ShouldBeFalse(servicesOnly);
        }

        using var edge = project.StartHost(
            new Dictionary<string, string>
            {
                ["ASPNETCORE_ENVIRONMENT"] = "Production",
                // Outside development the authority must be HTTPS; nothing here signs in, so it is never asked.
                ["Authentication__Authority"] = "https://127.0.0.1:1/realms/shop",
            },
            "src/Edge");

        using var refused = await edge.PostOnceListeningAsync("/guarded/-1");
        var problem = await refused.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        refused.StatusCode.ShouldBe(HttpStatusCode.BadRequest, problem);
        refused.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json", problem);
        using (var document = JsonDocument.Parse(problem))
        {
            document.RootElement.GetProperty("code").GetString().ShouldBe("invalid-argument", problem);
        }

        using var broken = await edge.PostOnceListeningAsync("/broken");
        var failure = await broken.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        broken.StatusCode.ShouldBe(HttpStatusCode.InternalServerError, failure);
        broken.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json", failure);
        failure.ShouldNotContain("hunter2");
    }

    private static Dictionary<string, string> Generate(string profile, string[] overrides)
    {
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", profile, overrides);
        generated.Errors.ShouldBeEmpty();
        return generated.Files.ToDictionary(file => file.Path, file => file.Content, StringComparer.Ordinal);
    }
}
