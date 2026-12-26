using System.Net;
using System.Text.Json;

namespace Fabric.Packs.Tests;

/// <summary>
/// The generated exception handlers share one base, <c>ProblemExceptionHandler</c> (#925), and answer as they did before
/// it: a failed guard 400 problem details with the code <c>invalid-argument</c> and the guard's message, anything else a
/// 500 that says nothing about itself. Against the host alone, so it runs without the AppHost's containers.
/// </summary>
[Collection(FixedPorts.Name)]
public sealed class ProblemExceptionHandlerTests
{
    private const string GuardedEndpoint = """
        using Microsoft.AspNetCore.Builder;
        using Microsoft.AspNetCore.Http;
        using Microsoft.AspNetCore.Routing;
        using Shop.BuildingBlocks.Api;

        namespace Shop.Modules.Billing.Api;

        public sealed class Guarded : IEndpoint
        {
            public void Map(IEndpointRouteBuilder endpoints)
            {
                endpoints.MapPost("/guarded/{amount:int}", (int amount) =>
                {
                    Ensure.That(amount).AtLeast(0);
                    return Results.NoContent();
                }).AllowAnonymous();
                endpoints.MapPost("/broken", string () => throw new InvalidOperationException("connection string Password=hunter2")).AllowAnonymous();
            }
        }
        """;

    [Fact]
    public async Task A_failed_guard_answers_400_problem_details_with_its_message_and_any_other_exception_a_bare_500()
    {
        using var project = new GeneratedProject("lean-crud");
        project.AddModule("billing");
        project.Write("src/Modules/Billing/Billing.Api/Guarded.cs", GuardedEndpoint);
        project.Build();

        using var host = project.StartHost(new Dictionary<string, string>
        {
            // Never connected to: nothing here reaches the database.
            ["ConnectionStrings__database"] = "Host=127.0.0.1;Port=1;Database=postgres;Username=postgres;Password=unused",
            ["Authentication__Authority"] = "http://127.0.0.1:1/realms/shop",
        });

        using var valid = await host.PostAsync("/billing/guarded/1");
        valid.StatusCode.ShouldBe(HttpStatusCode.NoContent, await valid.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        using var refused = await host.PostAsync("/billing/guarded/-1");
        var problem = await refused.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        refused.StatusCode.ShouldBe(HttpStatusCode.BadRequest, problem);
        refused.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json", problem);
        using (var document = JsonDocument.Parse(problem))
        {
            document.RootElement.GetProperty("status").GetInt32().ShouldBe(400, problem);
            document.RootElement.GetProperty("code").GetString().ShouldBe("invalid-argument", problem);
            document.RootElement.GetProperty("title").GetString().ShouldBe("The request is invalid.", problem);
            document.RootElement.GetProperty("detail").GetString().ShouldNotBeNullOrWhiteSpace(problem);
        }

        // The caller reads why; the log does not, since a guard's message can quote what the caller sent (ADR-0025).
        problem.ShouldContain("got -1");
        (await host.OutputLineAsync("A guard rejected")).Trim().ShouldBe("A guard rejected the request's amount; answered 400");

        using var broken = await host.PostAsync("/billing/broken");
        var failure = await broken.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        broken.StatusCode.ShouldBe(HttpStatusCode.InternalServerError, failure);
        failure.ShouldNotContain("hunter2");
        failure.ShouldNotContain("invalid-argument");
    }
}
