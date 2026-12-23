namespace Fabric.Packs.Tests;

/// <summary>
/// A project's own code in module billing (style crud), written against <c>typed-outcomes</c> and <c>option</c>: a use
/// case that reads through the generated store, a lookup that answers with an <c>Option&lt;T&gt;</c>, and their tests. It
/// builds and passes in such a project, and has to in one moved to <c>union</c> and <c>nullable</c> (ADR-0016 C5).
/// </summary>
internal static class OldApiCode
{
    private const string Application = "src/Modules/Billing/Billing.Application";

    private const string Receipts = """
        using System.Net;
        using Shop.BuildingBlocks.Messaging;

        namespace Shop.Modules.Billing.Application;

        public sealed record ReceiptMissing()
            : ApiError("billing.receipt-missing", "No such receipt.", HttpStatusCode.NotFound);

        public sealed record FindReceipt(Guid Sample) : IQuery<Result<string, ApiError>>;

        public sealed class FindReceiptHandler(ISampleStore samples) : IQueryHandler<FindReceipt, Result<string, ApiError>>
        {
            public async Task<Result<string, ApiError>> HandleAsync(
                FindReceipt query,
                CancellationToken cancellationToken)
            {
                Ensure.That(query).IsNotNull();

                var sample = await samples.FindAsync(query.Sample, cancellationToken);
                if (!sample.HasValue) return Failure<ApiError>(new ReceiptMissing());

                var number = ReceiptBook.NumberOf(sample.Value.Name);
                if (number.IsFailure) return Failure(number.Error);

                return Success(number.Value);
            }
        }

        public static class ReceiptBook
        {
            public static Option<string> Find(string name) =>
                name == "Rent" ? Option<string>.Some("R-1") : Option<string>.None;

            public static Result<string, ApiError> NumberOf(string name)
            {
                var found = Find(name);
                if (!found.HasValue) return Failure<ApiError>(new ReceiptMissing());

                return Success(found.Value);
            }

            public static string Describe(string name) =>
                Find(name).Match(number => $"receipt {number}", () => "no receipt");
        }

        public sealed class SampleNames(ISampleStore samples)
        {
            private static readonly Domain.Samples.Sample Unknown = new() { Id = Guid.Empty, Name = "Unknown" };

            public async Task<string> TitleAsync(
                Guid id,
                CancellationToken cancellationToken) =>
                (await samples.FindAsync(id, cancellationToken)).Match(sample => $"sample {sample.Name}", () => "no sample");

            public async Task<int> LengthAsync(
                Guid id,
                CancellationToken cancellationToken) =>
                (await samples.FindAsync(id, cancellationToken)).Map(sample => sample.Name.Length).GetOrDefault(-1);

            public async Task<string> NameAsync(
                Guid id,
                CancellationToken cancellationToken) =>
                (await samples.FindAsync(id, cancellationToken)).GetOrDefault(Unknown).Name;
        }
        """;

    private const string Tests = """
        using Shop.Modules.Billing.Application;
        using Shop.Modules.Billing.Domain.Samples;
        using Shop.Modules.Billing.Tests.Samples;

        namespace Shop.Modules.Billing.Tests;

        public class ReceiptBookTests
        {
            [Fact]
            public async Task A_sample_with_a_receipt_answers_with_its_number_and_any_other_with_an_error()
            {
                var rent = new Sample { Id = Guid.CreateVersion7(), Name = "Rent" };
                var other = new Sample { Id = Guid.CreateVersion7(), Name = "Other" };
                var store = new InMemorySampleStore();
                store.Stored.Add(rent);
                store.Stored.Add(other);

                (await Find(store, rent.Id)).Value.ShouldBe("R-1");
                (await Find(store, other.Id)).Error.Code.ShouldBe("billing.receipt-missing");
                (await Find(store, Guid.CreateVersion7())).IsFailure.ShouldBeTrue();
            }

            [Fact]
            public void A_receipt_is_described_or_said_to_be_missing()
            {
                ReceiptBook.Describe("Rent").ShouldBe("receipt R-1");
                ReceiptBook.Describe("Other").ShouldBe("no receipt");
            }

            [Fact]
            public async Task A_sample_that_is_found_answers_and_one_that_is_not_gives_way_to_the_fallback()
            {
                var rent = new Sample { Id = Guid.CreateVersion7(), Name = "Rent" };
                var store = new InMemorySampleStore();
                store.Stored.Add(rent);
                var names = new SampleNames(store);
                var missing = Guid.CreateVersion7();
                var cancellationToken = TestContext.Current.CancellationToken;

                (await names.TitleAsync(rent.Id, cancellationToken)).ShouldBe("sample Rent");
                (await names.TitleAsync(missing, cancellationToken)).ShouldBe("no sample");
                (await names.LengthAsync(rent.Id, cancellationToken)).ShouldBe(4);
                (await names.LengthAsync(missing, cancellationToken)).ShouldBe(-1);
                (await names.NameAsync(rent.Id, cancellationToken)).ShouldBe("Rent");
                (await names.NameAsync(missing, cancellationToken)).ShouldBe("Unknown");
            }

            private static Task<Result<string, ApiError>> Find(
                InMemorySampleStore store,
                Guid sample) =>
                new FindReceiptHandler(store).HandleAsync(new FindReceipt(sample), TestContext.Current.CancellationToken);
        }
        """;

    public const string BillingTests = "tests/Modules/Billing.Tests/Billing.Tests.csproj";

    public static void WriteTo(GeneratedProject project)
    {
        project.WriteTypes(Application, Receipts);
        project.Write("tests/Modules/Billing.Tests/ReceiptBookTests.cs", Tests + "\n");
    }
}
