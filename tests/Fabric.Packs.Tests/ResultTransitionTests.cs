namespace Fabric.Packs.Tests;

/// <summary>
/// The transition API of ADR-0016 C5 (#921): for one minor release the union's results keep what typed-outcomes code
/// calls, so that code builds on the union unchanged: <c>Success(...)</c>, <c>Failure(...)</c>, the factories, the typed
/// <c>Value</c> and the members of <c>Result&lt;T, TError&gt;</c> (C5, O1 and O4), and its HTTP answers.
/// </summary>
public sealed class ResultTransitionTests
{
    private const string Profile = "lean-crud";

    private const string Union = "backend.result-style=union";

    private const string Transition = "ResultTransition.cs";

    private const string Payments = """
        using System.Net;

        namespace Shop.Modules.Billing.Application;

        public sealed record InvoiceAlreadyPaid()
            : DomainError("billing.invoice-already-paid", "The invoice is paid already.");

        public static class Payments
        {
            public static Result<Unit, DomainError> PayOnce(bool paidAlready)
            {
                if (paidAlready) return Failure<DomainError>(new InvoiceAlreadyPaid());

                return Success(Unit.Value);
            }

            public static Result<string, ApiError> Pay(bool paidAlready)
            {
                var paid = PayOnce(paidAlready);
                if (paid.IsFailure) return Failure(ApiError.From(paid.Error, HttpStatusCode.Conflict));

                return Success("paid");
            }

            public static Result<int, ApiError> ReceiptLength(bool paidAlready)
            {
                var paid = Pay(paidAlready);
                if (paid.IsFailure) return Failure(paid.Error);

                return Success(4);
            }
        }
        """;

    private const string PaymentsTests = """
        using System.Net;
        using Shop.Modules.Billing.Application;

        namespace Shop.Modules.Billing.Tests;

        public class PaymentsTests
        {
            [Fact]
            public void A_failure_passes_on_with_its_error()
            {
                var length = Payments.ReceiptLength(paidAlready: true);

                length.IsFailure.ShouldBeTrue();
                length.Error.Code.ShouldBe("billing.invoice-already-paid");
                length.Error.Status.ShouldBe(HttpStatusCode.Conflict);
            }

            [Fact]
            public void A_success_is_no_failure_and_has_no_error()
            {
                var length = Payments.ReceiptLength(paidAlready: false);

                length.IsFailure.ShouldBeFalse();
                Should.Throw<InvalidOperationException>(() => length.Error);
            }
        }
        """;

    /// <summary>What else typed-outcomes code uses: every other member of the result, and an endpoint of its own.</summary>
    private const string Receipts = """
        using System.Net;

        namespace Shop.Modules.Billing.Application;

        public interface IReceipt
        {
            string Number { get; }
        }

        public sealed record PaperReceipt(string Number) : IReceipt;

        public sealed record ReceiptMissing()
            : ApiError("billing.receipt-missing", "No such receipt.", HttpStatusCode.NotFound);

        public static class Receipts
        {
            public static Result<IReceipt, DomainError> Print(bool paid)
            {
                IReceipt receipt = new PaperReceipt("R-1");
                if (!paid) return Failure<DomainError>(new InvoiceAlreadyPaid());

                return Success(receipt);
            }

            public static Result<string, ApiError> Find(bool any) =>
                any ? Result<string, ApiError>.Success("R-1") : Result<string, ApiError>.Failure(new ReceiptMissing());

            public static Result<int, ApiError> Length(bool any)
            {
                var found = Find(any);
                if (!found.IsSuccess) return Failure(found.Error);

                return Success(found.Value.Trim().Length);
            }

            public static string Describe(bool paid) =>
                Print(paid).MapError(error => ApiError.From(error, HttpStatusCode.Conflict)).Match(
                    receipt => receipt.Number,
                    error => $"{error.Code} {(int)error.Status}");
        }
        """;

    private const string ReceiptEndpoints = """
        using Microsoft.AspNetCore.Builder;
        using Microsoft.AspNetCore.Http;
        using Microsoft.AspNetCore.Routing;
        using Shop.BuildingBlocks.Api;
        using Shop.Modules.Billing.Application;

        namespace Shop.Modules.Billing.Api;

        public sealed class ReceiptEndpoints : IEndpoint
        {
            public void Map(IEndpointRouteBuilder endpoints)
            {
                endpoints.MapGet("/receipts", (bool any) => Receipts.Find(any).ToHttpResult()).RequireAuthorization();
                endpoints.MapPost("/receipts", (bool any) =>
                    Receipts.Find(any).ToCreatedHttpResult(number => $"/billing/receipts/{number}")).RequireAuthorization();
            }
        }
        """;

    private const string ReceiptsTests = """
        using Microsoft.AspNetCore.Http;
        using Microsoft.AspNetCore.Http.HttpResults;
        using Shop.Modules.Billing.Application;

        namespace Shop.Modules.Billing.Tests;

        public class ReceiptsTests
        {
            [Fact]
            public void The_value_is_read_with_its_type_and_reading_it_from_a_failure_throws()
            {
                Receipts.Length(any: true).Value.ShouldBe(3);
                Receipts.Print(paid: true).Value.Number.ShouldBe("R-1");
                Should.Throw<InvalidOperationException>(() => Receipts.Find(any: false).Value);
                Receipts.Length(any: false).IsSuccess.ShouldBeFalse();
            }

            [Fact]
            public void A_result_is_matched_and_its_error_mapped()
            {
                Receipts.Describe(paid: true).ShouldBe("R-1");
                Receipts.Describe(paid: false).ShouldBe("billing.invoice-already-paid 409");
            }

            [Fact]
            public void A_result_that_names_api_error_answers_as_before()
            {
                Receipts.Find(any: true).ToHttpResult().Result.ShouldBeOfType<Ok<string>>().Value.ShouldBe("R-1");
                Receipts.Find(any: true).ToCreatedHttpResult(number => $"/receipts/{number}").Result.ShouldBeOfType<Created<string>>().Location.ShouldBe("/receipts/R-1");
                var problem = Receipts.Find(any: false).ToHttpResult().Result.ShouldBeOfType<ProblemHttpResult>();
                problem.StatusCode.ShouldBe(StatusCodes.Status404NotFound);
                problem.ProblemDetails.Extensions["code"].ShouldBe("billing.receipt-missing");
            }
        }
        """;

    [Theory]
    [InlineData("backend.result-style=typed-outcomes")]
    [InlineData(Union)]
    public void Code_that_uses_everything_else_a_typed_outcome_offers_builds_and_behaves_the_same_on_the_union(string resultStyle)
    {
        using var project = new GeneratedProject(Profile, resultStyle);
        project.AddModule("billing");
        project.WriteTypes("src/Modules/Billing/Billing.Application", Payments);
        project.WriteTypes("src/Modules/Billing/Billing.Application", Receipts);
        project.Write("src/Modules/Billing/Billing.Api/ReceiptEndpoints.cs", ReceiptEndpoints);
        project.Write("tests/Modules/Billing.Tests/ReceiptsTests.cs", ReceiptsTests);
        project.Build();

        var (exitCode, output) = project.DotNetCommand(
            new Dictionary<string, string>(),
            "test", "--project", "tests/Modules/Billing.Tests/Billing.Tests.csproj", "-c", "Release", "--no-build", "--no-ansi", "--filter-class", "Shop.Modules.Billing.Tests.ReceiptsTests");

        exitCode.ShouldBe(0, output);
        output.ShouldContain("total: 3");
    }

    [Theory]
    [InlineData("backend.result-style=typed-outcomes")]
    [InlineData(Union)]
    public void Code_that_makes_and_unwraps_typed_outcomes_builds_and_behaves_the_same_on_the_union(string resultStyle)
    {
        using var project = new GeneratedProject(Profile, resultStyle);
        project.AddModule("billing");
        project.WriteTypes("src/Modules/Billing/Billing.Application", Payments);
        project.Write("tests/Modules/Billing.Tests/PaymentsTests.cs", PaymentsTests);
        project.Build();

        var (exitCode, output) = project.DotNetCommand(
            new Dictionary<string, string>(),
            "test", "--project", "tests/Modules/Billing.Tests/Billing.Tests.csproj", "-c", "Release", "--no-build", "--no-ansi", "--filter-class", "Shop.Modules.Billing.Tests.PaymentsTests");

        exitCode.ShouldBe(0, output);
        output.ShouldContain("total: 2");
    }

    [Fact]
    public void The_union_project_tests_the_transition_api_and_says_it_is_for_moved_code_and_when_it_goes()
    {
        using var project = new GeneratedProject(Profile, Union);

        Exists(project, "src", "Kernel", Transition).ShouldBeTrue();
        Exists(project, "tests", "Kernel", "Results.Tests", "ResultTransitionTests.cs").ShouldBeTrue();
        var agents = File.ReadAllText(Path.Combine(project.ProjectDirectory, "AGENTS.md"));
        agents.ShouldContain("`src/Kernel/ResultTransition.cs`");
        agents.ShouldContain("removed in fabric 0.14.0");
    }

    [Theory]
    [InlineData("backend.result-style=typed-outcomes")]
    [InlineData("backend.result-style=minimal")]
    public void Only_the_union_has_the_transition_api(string resultStyle)
    {
        using var project = new GeneratedProject(Profile, resultStyle);

        Exists(project, "src", "Kernel", Transition).ShouldBeFalse();
    }

    private static bool Exists(
        GeneratedProject project,
        params string[] path) => File.Exists(Path.Combine([project.ProjectDirectory, .. path]));
}
