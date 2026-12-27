using System.Text.RegularExpressions;
using Fabric.Core.Generation;

namespace Fabric.Packs.Tests;

/// <summary>
/// backend.result-style union (ADR-0022): <c>Result&lt;T&gt;</c> is a C# 15 union declaration of the value and an
/// <c>ApiError</c>, a case converts into it implicitly, and an <c>ApiError</c> is a problem answer.
/// </summary>
public sealed partial class UnionResultStyleTests
{
    private const string Union = "backend.result-style=union";

    private const string Invoices = """
        using System.Net;

        namespace Shop.Modules.Billing.Application;

        public sealed record InvoiceNotFound(Guid InvoiceId)
            : ApiError("billing.invoice-not-found", "No such invoice.", HttpStatusCode.NotFound);

        public sealed record InvoiceAlreadyPaid()
            : DomainError("billing.invoice-already-paid", "The invoice is paid already.");

        public static class Invoices
        {
            public static Result<string> Find(Guid invoiceId, string number)
            {
                Ensure.That(invoiceId).IsNotEmpty();
                if (number.Length == 0)
                {
                    return new InvoiceNotFound(invoiceId);
                }

                return number;
            }

            public static Result<int> NumberLength(Guid invoiceId, string number) =>
                Find(invoiceId, number) switch
                {
                    string found => found.Length,
                    ApiError error => error,
                };

            public static Result<Unit> Pay(Result<Unit, DomainError> paid)
            {
                if (paid is DomainError error)
                {
                    return ApiError.From(error, HttpStatusCode.Conflict);
                }

                return Unit.Value;
            }

            public static Result<Unit, DomainError> PayOnce(bool paidAlready)
            {
                if (paidAlready)
                {
                    return new InvoiceAlreadyPaid();
                }

                return Unit.Value;
            }
        }
        """;

    private const string InvoiceEndpoints = """
        using Microsoft.AspNetCore.Builder;
        using Microsoft.AspNetCore.Http;
        using Microsoft.AspNetCore.Routing;
        using Shop.BuildingBlocks.Api;
        using Shop.Modules.Billing.Application;

        namespace Shop.Modules.Billing.Api;

        public sealed class InvoiceEndpoints : IEndpoint
        {
            public void Map(IEndpointRouteBuilder endpoints)
            {
                endpoints.MapPost("/invoices/{id:guid}/pay", (Guid id, bool paidAlready) =>
                {
                    if (id == Guid.Empty)
                    {
                        return new InvoiceNotFound(id).ToProblem();
                    }

                    return Invoices.Pay(Invoices.PayOnce(paidAlready)).ToNoContentHttpResult();
                }).RequireAuthorization();
                endpoints.MapGet("/invoices/{id:guid}/number", (Guid id, string number) =>
                    Invoices.Find(id, number).ToHttpResult()).RequireAuthorization();
            }
        }
        """;

    private const string InvoiceTests = """"
        using System.Text.Json;
        using System.Text.Json.Schema;
        using Microsoft.AspNetCore.Http;
        using Microsoft.AspNetCore.Http.HttpResults;
        using Shop.Modules.Billing.Application;

        namespace Shop.Modules.Billing.Tests;

        public class InvoiceResultTests
        {
            private static readonly Guid Invoice = Guid.CreateVersion7();

            [Fact]
            public void A_value_converts_into_the_result_and_answers_200_with_it()
            {
                var answer = Invoices.Find(Invoice, "INV-1").ToHttpResult();

                answer.Result.ShouldBeOfType<Ok<string>>().Value.ShouldBe("INV-1");
            }

            [Fact]
            public void An_error_converts_into_the_result_and_answers_its_status_and_code()
            {
                var answer = Invoices.Find(Invoice, string.Empty).ToHttpResult();

                var problem = answer.Result.ShouldBeOfType<ProblemHttpResult>();
                problem.StatusCode.ShouldBe(StatusCodes.Status404NotFound);
                problem.ProblemDetails.Extensions["code"].ShouldBe("billing.invoice-not-found");
            }

            [Fact]
            public void An_error_passes_on_into_another_result_type()
            {
                Invoices.NumberLength(Invoice, "INV-12").Value.ShouldBe(6);
                Invoices.NumberLength(Invoice, string.Empty).Value.ShouldBeOfType<InvoiceNotFound>();
            }

            [Fact]
            public void A_domain_error_becomes_an_api_error_with_the_status_application_gives_it()
            {
                var paid = Invoices.Pay(Invoices.PayOnce(paidAlready: true));

                var error = paid.Value.ShouldBeAssignableTo<ApiError>().ShouldNotBeNull();
                error.Code.ShouldBe("billing.invoice-already-paid");
                error.Status.ShouldBe(System.Net.HttpStatusCode.Conflict);
            }

            [Fact]
            public void A_command_that_returns_nothing_answers_204()
            {
                Invoices.Pay(Invoices.PayOnce(paidAlready: false)).ToNoContentHttpResult().Result.ShouldBeOfType<NoContent>();
            }

            [Fact]
            public void A_created_value_answers_201_with_its_location()
            {
                Result<Guid> created = Invoice;

                var answer = created.ToCreatedHttpResult(id => $"/billing/invoices/{id}").Result.ShouldBeOfType<Created<Guid>>();
                answer.Value.ShouldBe(Invoice);
                answer.Location.ShouldBe($"/billing/invoices/{Invoice}");
            }

            [Fact]
            public void An_error_in_a_result_whose_value_could_be_anything_still_answers_its_status_and_code()
            {
                Result<object> found = new InvoiceNotFound(Invoice);

                var problem = found.ToHttpResult().Result.ShouldBeOfType<ProblemHttpResult>();
                problem.StatusCode.ShouldBe(StatusCodes.Status404NotFound);
                problem.ProblemDetails.Extensions["code"].ShouldBe("billing.invoice-not-found");
            }

            [Fact]
            public void An_error_in_a_create_whose_value_could_be_anything_answers_its_status_and_asks_no_location()
            {
                Result<object> created = new InvoiceNotFound(Invoice);
                var locationsAsked = 0;

                var answer = created.ToCreatedHttpResult(_ => $"/billing/invoices/{++locationsAsked}");

                answer.Result.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(StatusCodes.Status404NotFound);
                locationsAsked.ShouldBe(0);
            }

            /// <summary>A union is written as its case: the members its patterns ask are no part of it (#1054).</summary>
            [Fact]
            public void A_result_a_type_exposes_is_serialized_and_described_as_its_case()
            {
                Result<string> number = "INV-1";
                Result<string> missing = new InvoiceNotFound(Invoice);

                JsonSerializer.Serialize(new { number }).ShouldBe("""{"number":"INV-1"}""");
                JsonSerializer.Serialize(new { missing }).ShouldContain("billing.invoice-not-found");
                var schema = JsonSerializerOptions.Default.GetJsonSchemaAsNode(typeof(Result<string>)).ToJsonString();
                schema.ShouldContain("anyOf");
                schema.ShouldNotContain("HasValue");
            }

            [Fact]
            public void An_error_is_a_problem_answer_with_its_status_and_code()
            {
                var problem = new InvoiceNotFound(Invoice).ToProblem();

                problem.StatusCode.ShouldBe(StatusCodes.Status404NotFound);
                problem.ProblemDetails.Title.ShouldBe("No such invoice.");
                problem.ProblemDetails.Extensions["code"].ShouldBe("billing.invoice-not-found");
            }
        }
        """";

    [Theory]
    [InlineData("saas-standard-react")]
    [InlineData("lean-crud")]
    [InlineData("industrial-event-driven-mfe")]
    [InlineData("saas-standard-react", "backend.mediator=wolverine")]
    public void A_union_project_of_each_module_style_and_mediator_builds_and_passes_its_kernel_module_and_architecture_tests(
        string profile,
        params string[] overrides)
    {
        using var project = new GeneratedProject(profile, [Union, .. overrides]);
        project.AddModule("billing");
        project.Build();

        foreach (var tests in new[] { "tests/Kernel/Results.Tests/Results.Tests.csproj", "tests/Modules/Billing.Tests/Billing.Tests.csproj", "tests/Architecture.Tests/Architecture.Tests.csproj" })
        {
            var (exitCode, output) = project.Test(tests);
            exitCode.ShouldBe(0, output);
        }
    }

    [Fact]
    public void A_case_converts_into_the_result_and_an_error_is_a_problem_answer_at_the_edge()
    {
        using var project = new GeneratedProject("saas-standard-react", Union);
        project.AddModule("billing");
        project.WriteTypes("src/Modules/Billing/Billing.Application", Invoices);
        project.Write("src/Modules/Billing/Billing.Api/InvoiceEndpoints.cs", InvoiceEndpoints);
        project.Write("tests/Modules/Billing.Tests/InvoiceResultTests.cs", InvoiceTests);
        project.Build();

        var (exitCode, output) = project.DotNetCommand(
            new Dictionary<string, string>(),
            "test", "--project", "tests/Modules/Billing.Tests/Billing.Tests.csproj", "-c", "Release", "--no-build", "--no-ansi", "--filter-class", "Shop.Modules.Billing.Tests.InvoiceResultTests");
        exitCode.ShouldBe(0, output);
        output.ShouldContain("total: 10");
    }

    [Fact]
    public void A_switch_on_a_union_result_that_misses_a_case_does_not_compile()
    {
        using var project = new GeneratedProject("saas-standard-react", Union);
        project.AddModule("billing");
        project.Write("src/Modules/Billing/Billing.Application/InvoiceDescriptions.cs", """
            namespace Shop.Modules.Billing.Application;

            public static class InvoiceDescriptions
            {
                public static string Describe(Result<string> result) =>
                    result switch
                    {
                        string number => number,
                        ApiError error => error.Code,
                    };

                public static string Forget(Result<string> result) =>
                    result switch
                    {
                        string number => number,
                    };
            }
            """);

        var (exitCode, output) = project.TryBuild();

        exitCode.ShouldNotBe(0, output);
        output.ShouldContain("the pattern 'Shop.Kernel.ApiError' is not covered");
        Errors(output).ShouldBe(["CS8509"], output);
    }

    [Fact]
    public void A_handler_that_returns_a_result_naming_its_error_breaks_the_handler_rule()
    {
        using var project = new GeneratedProject("saas-standard-react", Union);
        project.AddModule("billing");
        project.Write("src/Modules/Billing/Billing.Application/Queries/FindNumber/FindNumberHandler.cs", """
            namespace Shop.Modules.Billing.Application.Queries.FindNumber;

            public sealed class FindNumberHandler
            {
                private readonly string prefix = "INV-";

                public Task<Result<string, DomainError>> HandleAsync(Guid invoiceId, CancellationToken cancellationToken) =>
                    Task.FromResult<Result<string, DomainError>>(prefix + invoiceId);
            }
            """);
        project.Write("src/Modules/Billing/Billing.Application/Queries/FindText/FindTextHandler.cs", """
            namespace Shop.Modules.Billing.Application.Queries.FindText;

            public sealed class FindTextHandler
            {
                private readonly string prefix = "INV-";

                public Task<Result<string, ApiError>> HandleAsync(Guid invoiceId, CancellationToken cancellationToken) =>
                    Task.FromResult<Result<string, ApiError>>(prefix + invoiceId);
            }
            """);
        project.Build();

        var (exitCode, output) = project.Test("tests/Architecture.Tests/Architecture.Tests.csproj");

        exitCode.ShouldNotBe(0, output);
        output.ShouldContain("FindNumberHandler.HandleAsync returns Result`2, not a Result<T>.");
        output.ShouldContain("FindTextHandler.HandleAsync returns Result`2, not a Result<T>.");
    }

    [Fact]
    public void A_domain_method_that_returns_the_application_s_result_breaks_the_domain_rule()
    {
        using var project = new GeneratedProject("saas-standard-react", Union);
        project.AddModule("billing");
        project.Write("src/Modules/Billing/Billing.Domain/Invoices/InvoiceNumbers.cs", """
            namespace Shop.Modules.Billing.Domain.Invoices;

            public static class InvoiceNumbers
            {
                public static Result<string> Next(int last) => $"INV-{last + 1}";
            }
            """);
        project.Build();

        var (exitCode, output) = project.Test("tests/Architecture.Tests/Architecture.Tests.csproj");

        exitCode.ShouldNotBe(0, output);
        output.ShouldContain("InvoiceNumbers.Next returns an ApiError; return a DomainError and let Application map it.");
    }

    [Theory]
    [InlineData("backend.result-style=union")]
    [InlineData("backend.result-style=typed-outcomes")]
    public void Every_union_the_agent_rules_and_decisions_show_has_one_case_per_line(string resultStyle)
    {
        using var project = new GeneratedProject("saas-standard-react", resultStyle);
        var documents = Directory.EnumerateFiles(Path.Combine(project.ProjectDirectory, "docs", "adr", "fabric"), "*.md")
            .Prepend(Path.Combine(project.ProjectDirectory, "AGENTS.md"));

        List<string> oneLine = [.. documents
            .SelectMany(document => OneLineUnion().Matches(File.ReadAllText(document))
                .Select(match => $"{Path.GetFileName(document)}: {match.Value}"))];

        oneLine.ShouldBeEmpty("a union's cases go one per line, as a declaration's parameters do.");
    }

    [Fact]
    public void Its_agents_md_shows_the_union_and_none_of_the_outcome_wrappers()
    {
        using var project = new GeneratedProject("saas-standard-react", Union);
        project.AddModule("billing");

        var agents = File.ReadAllText(Path.Combine(project.ProjectDirectory, "AGENTS.md"));
        agents.ShouldContain("## Result style: union");
        agents.ShouldContain("`Result<T>`");
        agents.ShouldContain("ToProblem()");
        foreach (var wrapper in new[] { "Success(", "Failure(", "SuccessOutcome", "FailureOutcome", "Result<TValue, TError>", "MapError" })
        {
            agents.ShouldNotContain(wrapper, Case.Sensitive, $"AGENTS.md shows {wrapper}, which the union style does not have.");
        }

        File.Exists(Path.Combine(project.ProjectDirectory, "docs", "adr", "fabric", "backend-result-style-union.md")).ShouldBeTrue();
        File.Exists(Path.Combine(project.ProjectDirectory, "src", "Kernel", "SuccessOutcome.cs")).ShouldBeFalse();
        File.Exists(Path.Combine(project.ProjectDirectory, "src", "Kernel", "Outcome.cs")).ShouldBeFalse();
    }

    [Fact]
    public void Every_choice_whose_pack_once_did_not_branch_on_the_union_is_accepted_beside_it()
    {
        var generated = Generator.New(
            Repository.Catalog,
            Repository.GeneratorPacks,
            "shop",
            "saas-ai-react",
            [Union, "backend.mcp=server", "backend.api-protocols=rest,grpc"]);

        generated.Errors.ShouldBeEmpty();
    }

    /// <summary>The distinct compiler and analyzer error codes in a build's output.</summary>
    private static string[] Errors(string output) =>
        [.. ErrorCode().Matches(output).Select(match => match.Groups["code"].Value).Distinct()];

    [GeneratedRegex(@"union \w+(<[^>\n`]*>)?\([^)\n`]*,[^)\n`]*\)")]
    private static partial Regex OneLineUnion();

    [GeneratedRegex("error (?<code>[A-Z]+[0-9]+):")]
    private static partial Regex ErrorCode();
}
