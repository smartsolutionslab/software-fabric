namespace Fabric.Packs.Tests;

/// <summary>
/// The transition API of ADR-0016 C5 (#921): for one minor release the union's results keep what typed-outcomes code
/// calls, <c>Success(...)</c>, <c>Failure(...)</c>, <c>IsFailure</c> and <c>Error</c>, so that code builds on the union
/// unchanged. The typed <c>Value</c> is not among them: the union declaration has a <c>Value</c> of its own (C5, O1).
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
