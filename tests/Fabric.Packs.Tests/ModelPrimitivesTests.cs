using System.Text.RegularExpressions;

namespace Fabric.Packs.Tests;

/// <summary>
/// module.ddd-depth.strict: every type of a strict module's Domain, Application and Infrastructure projects keeps
/// primitives out, not only its aggregates, commands, events and queries, and so do the public methods of those types.
/// The rule is one of its own, report-only until fabric 0.15.0 (#933); each kind of type where a primitive belongs is
/// in these modules too, unnamed.
/// </summary>
public sealed partial class ModelPrimitivesTests
{
    private const string Domain = """
        using Shop.BuildingBlocks.Domain;

        namespace Shop.Modules.Billing.Domain.Customers;

        public sealed record CustomerName : IValueObject<string>
        {
            public const int MaxLength = 50;

            private CustomerName(string value) => Value = value;

            public string Value { get; }

            public static CustomerName From(string value)
            {
                Ensure.That(value).IsNotNullOrWhiteSpace();
                return new CustomerName(value);
            }
        }

        public sealed record Money : IValueObject
        {
            private Money(
                decimal amount,
                string currency)
            {
                Amount = amount;
                Currency = currency;
            }

            public decimal Amount { get; }

            public string Currency { get; }

            public static Money From(
                decimal amount,
                string currency) => new(amount, currency);
        }

        public sealed record Discount(int Percent);

        public sealed record Postponed(CustomerName By);

        public sealed record DiscountTooHigh(int Maximum) : DomainError(
            "billing.discount-too-high",
            $"A discount is at most {Maximum} percent.");
        """;

    private const string Payment = """
        namespace Shop.Modules.Billing.Domain.Customers;

        public union Payment(
            Money,
            Postponed);
        """;

    private const string Reference = """
        namespace Shop.Modules.Billing.Domain.Customers;

        public union Reference(
            CustomerName,
            string);
        """;

    private const string Application = """
        using System.Linq.Expressions;
        using Microsoft.Extensions.Options;
        using Shop.BuildingBlocks.Messaging;
        using Shop.Modules.Billing.Domain.Customers;

        namespace Shop.Modules.Billing.Application.Customers;

        public sealed record CustomerCopy(
            Guid Id,
            CustomerName Name,
            DateOnly? Since)
        {
            public bool IsNew => Since is null;
        }

        public sealed record CustomerPage(
            IReadOnlyList<string> Names,
            CustomerDto First,
            DayOfWeek Day,
            Payment Payment);

        public sealed record CustomerDto(
            Guid Id,
            string Name);

        public sealed record ExportSettings
        {
            public required RetryRule Retry { get; init; }
        }

        public sealed record RetryRule
        {
            public required TimeSpan Delay { get; init; }
        }

        public sealed record ExportLimits
        {
            public required int Batch { get; init; }
        }

        public sealed class CustomerExport(IOptions<ExportLimits> limits)
        {
            public const string FileName = "customers.csv";

            public CustomerName Last(IReadOnlyList<CustomerCopy> customers)
            {
                var batch = limits.Value.Batch;
                var prefix = FileName;
                return customers.Take(batch).Last(customer => customer.Name.Value != prefix && batch > 0).Name;
            }
        }

        public interface ICustomers
        {
            Task<Option<CustomerCopy>> FindAsync(
                CustomerName name,
                CancellationToken cancellationToken);

            Task<bool> ContainsAsync(
                Guid id,
                CancellationToken cancellationToken);

            Task<Result<Option<bool>, ApiError>> IsKnownAsync(
                CustomerName name,
                CancellationToken cancellationToken);

            Task<IReadOnlyList<int>> TotalsAsync(CancellationToken cancellationToken);

            IReadOnlyList<CustomerCopy> Where(Func<CustomerCopy, bool> condition);

            IReadOnlyList<CustomerCopy> OrderedBy(Expression<Func<CustomerCopy, string>> key);
        }

        public sealed class CustomersByName : IComparer<CustomerCopy>
        {
            public int Compare(
                CustomerCopy? x,
                CustomerCopy? y) => string.CompareOrdinal(x?.Name.Value, y?.Name.Value);
        }

        public static class CustomerCopyMappings
        {
            public static CustomerDto ToCustomerDto(
                Guid id,
                CustomerCopy copy)
            {
                Ensure.That(copy).IsNotNull();

                return new CustomerDto(id, copy.Name.Value);
            }
        }

        public sealed record PricingOptions
        {
            public required Tariff Default { get; init; }
        }

        public sealed record Tariff(
            decimal Price,
            DayOfWeek From);

        public sealed record Quote(
            CustomerName Customer,
            Tariff Tariff);

        public sealed class CustomerImport(
            Guid tenant,
            string region)
        {
            public static readonly int Attempts = 3;

            public event Action<string>? Changed;

            public event EventHandler? Finished;

            public static Guid Current { get; set; }

            public static bool IsRunning => Current != Guid.Empty;

            public CustomerName this[Guid id] => id == tenant ? CustomerName.From(region) : throw new NotSupportedException();

            public void Finish()
            {
                Changed?.Invoke(region);
                Finished?.Invoke(this, EventArgs.Empty);
            }
        }

        public static class CustomerCopyExtensions
        {
            extension(CustomerCopy copy)
            {
                public int Size => copy.Name.Value.Length;

                public bool HasName => copy.Name is not null;
            }
        }

        [HoldsPrimitives("The mark holds in the Infrastructure project only.")]
        public sealed record RateCopy(decimal Rate);

        [AttributeUsage(AttributeTargets.Class)]
        public sealed class ExportedAttribute(string why) : Attribute
        {
            public string Why { get; } = why;
        }
        """;

    private const string Commands = """
        using Shop.BuildingBlocks.Messaging;
        using Shop.Modules.Billing.Application.Customers;
        using Shop.Modules.Billing.Domain.Customers;

        namespace Shop.Modules.Billing.Application.Commands.Customers;

        public sealed record CountCustomers(CustomerName Name) : ICommand<Result<int, ApiError>>;

        public sealed record RenameCustomer(CustomerName Name) : ICommand<Result<CustomerName, ApiError>>;

        public sealed record AddCustomer(CustomerName Name) : ICommand<Result<CustomerDto, ApiError>>;

        public sealed class CountCustomersHandler : ICommandHandler<CountCustomers, Result<int, ApiError>>
        {
            public Task<Result<int, ApiError>> HandleAsync(
                CountCustomers command,
                CancellationToken cancellationToken) =>
                Task.FromResult(Result<int, ApiError>.Success(0));
        }

        public sealed class RenameCustomerHandler : ICommandHandler<RenameCustomer, Result<CustomerName, ApiError>>
        {
            public Task<Result<CustomerName, ApiError>> HandleAsync(
                RenameCustomer command,
                CancellationToken cancellationToken)
            {
                Ensure.That(command).IsNotNull();

                return Task.FromResult(Result<CustomerName, ApiError>.Success(command.Name));
            }
        }

        public sealed class AddCustomerHandler : ICommandHandler<AddCustomer, Result<CustomerDto, ApiError>>
        {
            public Task<Result<CustomerDto, ApiError>> HandleAsync(
                AddCustomer command,
                CancellationToken cancellationToken) =>
                throw new NotSupportedException();
        }
        """;

    private const string Infrastructure = """
        using System.Text.RegularExpressions;

        namespace Shop.Modules.Billing.Infrastructure.Customers;

        public sealed class CustomerRow
        {
            public string Name { get; set; } = "none";
        }

        [HoldsPrimitives("The rate service's answer; RateMappings makes the module's rate of it.")]
        public sealed record RateAnswer(decimal Rate);

        [HoldsPrimitives(" ")]
        public sealed record RateRow(decimal Rate);

        public static partial class CustomerNumbers
        {
            [GeneratedRegex("[0-9]+")]
            public static partial Regex Number { get; }
        }
        """;

    private const string Steps = """
        using Shop.Modules.Billing.Domain.Samples;

        namespace Shop.Modules.Billing.Application.Steps;

        public delegate Task Following(
            SampleName name,
            Following next);

        public delegate Task Noted(
            string note,
            Noted next);

        public delegate Task Growing<T>(
            T item,
            Growing<IReadOnlyList<T>> next);

        public interface IPipeline
        {
            Task Run(
                Following following,
                Growing<SampleName> growing,
                Growing<int> last,
                Noted noted);
        }
        """;

    private const string EventSourcedReadModels = """
        using Shop.Modules.Billing.Domain.Samples;

        namespace Shop.Modules.Billing.Application.ReadModels;

        public sealed class SampleCount
        {
            public Guid Id { get; set; }

            public int Count { get; set; }
        }

        public sealed class SampleCopy
        {
            public Guid Id { get; set; }

            public required SampleName Name { get; set; }
        }
        """;

    private const string Projection = """
        using Marten.Events.Aggregation;
        using Shop.Modules.Billing.Application.ReadModels;
        using Shop.Modules.Billing.Domain.Samples.Events;

        namespace Shop.Modules.Billing.Infrastructure.Projections;

        public sealed class SampleCountProjection : SingleStreamProjection<SampleCount, Guid>
        {
            public static SampleCount Create(SampleCreated created) => new() { Count = 1 };
        }
        """;

    [Fact]
    public void Every_type_of_a_strict_module_keeps_primitives_out_but_the_kinds_where_one_belongs()
    {
        using var project = new GeneratedProject("saas-standard-react", "module.ddd-depth=strict");
        project.AddModule("billing");

        project.WriteTypes("src/Modules/Billing/Billing.Domain/Customers", Domain);
        project.Write("src/Modules/Billing/Billing.Domain/Customers/Payment.cs", Payment);
        project.Write("src/Modules/Billing/Billing.Domain/Customers/Reference.cs", Reference);
        project.WriteTypes("src/Modules/Billing/Billing.Application/Customers", Application);
        project.WriteTypes("src/Modules/Billing/Billing.Application/Commands/Customers", Commands);
        project.WriteTypes("src/Modules/Billing/Billing.Infrastructure/Customers", Infrastructure);
        project.Build();
        RecordGenerator(project, "0.14.0");

        var (exitCode, output) = project.Test("tests/Architecture.Tests/Architecture.Tests.csproj");

        // Missing here is every kind that is allowed: a DTO, settings by name, by IOptions<T> and held by nothing else, a
        // value object over one value and over two, an enum, a computed bool, a constant, a static field, an attribute,
        // generated code, a method that answers a bool or takes one that does, a constructor's parameters, a mapping, a
        // foreign interface's method, a foreign delegate's own parameters, and a mark with its reason.
        const string Modules = "Shop.Modules.Billing";
        output.ShouldSatisfyAllConditions(
            () => Named(output).ShouldBe(
            [
                $"{Modules}.Application.Commands.Customers.CountCustomersHandler.HandleAsync answers Int32",
                $"{Modules}.Application.Customers.CustomerCopy.Id holds Guid",
                $"{Modules}.Application.Customers.CustomerCopy.Since holds DateOnly",
                $"{Modules}.Application.Customers.CustomerCopyExtensions.Size answers Int32",
                $"{Modules}.Application.Customers.CustomerImport.Changed holds String",
                $"{Modules}.Application.Customers.CustomerImport.Current holds Guid",
                $"{Modules}.Application.Customers.CustomerImport.Item takes Guid as id",
                $"{Modules}.Application.Customers.CustomerPage.Names holds String",
                $"{Modules}.Application.Customers.ICustomers.ContainsAsync takes Guid as id",
                $"{Modules}.Application.Customers.ICustomers.OrderedBy takes String as key",
                $"{Modules}.Application.Customers.ICustomers.TotalsAsync answers Int32",
                $"{Modules}.Application.Customers.RateCopy is marked [HoldsPrimitives] outside the Infrastructure project",
                $"{Modules}.Application.Customers.RateCopy.Rate holds Decimal",
                $"{Modules}.Application.Customers.Tariff.Price holds Decimal",
                $"{Modules}.Domain.Customers.Discount.Percent holds Int32",
                $"{Modules}.Domain.Customers.DiscountTooHigh.Maximum holds Int32",
                $"{Modules}.Domain.Customers.Reference.Value holds String",
                $"{Modules}.Infrastructure.Customers.CustomerRow.Name holds String",
                $"{Modules}.Infrastructure.Customers.RateRow is marked [HoldsPrimitives] without a reason",
                $"{Modules}.Infrastructure.Customers.RateRow.Rate holds Decimal",
            ]),
            () => output.ShouldContain("skipped Shop.Architecture.Tests.ArchitectureRulesTests.Rule_holds(rule: \"BillingModelsHoldNoPrimitives\")"),
            () => exitCode.ShouldBe(0, output));

        // From the release that enforces the rule on, the same findings fail.
        RecordGenerator(project, "0.15.0");
        project.Test("tests/Architecture.Tests/Architecture.Tests.csproj").ExitCode.ShouldNotBe(0);
    }

    /// <summary>A delegate that takes itself, and a generic one that takes a larger one of itself, end the walk.</summary>
    [Fact]
    public void A_delegate_that_takes_itself_is_read_once()
    {
        using var project = new GeneratedProject("saas-standard-react", "module.ddd-depth=strict");
        project.AddModule("billing");

        project.WriteTypes("src/Modules/Billing/Billing.Application/Steps", Steps);
        project.Build();
        RecordGenerator(project, "0.14.0");

        var (ended, exitCode, output) = PrimitiveBoundaryTests.TestWithin(project, "tests/Architecture.Tests/Architecture.Tests.csproj", TimeSpan.FromMinutes(3));

        output.ShouldSatisfyAllConditions(
            () => ended.ShouldBeTrue($"The architecture tests did not end within 3 minutes.\n{output}"),
            () => exitCode.ShouldBe(0, output),
            () => Named(output).ShouldBe(
            [
                "Shop.Modules.Billing.Application.Steps.IPipeline.Run takes Int32 as last",
                "Shop.Modules.Billing.Application.Steps.IPipeline.Run takes String as noted",
                "Shop.Modules.Billing.Application.Steps.Noted.Invoke takes String as next",
                "Shop.Modules.Billing.Application.Steps.Noted.Invoke takes String as note",
            ]));
    }

    [Fact]
    public void Only_the_id_of_a_read_model_marten_stores_stays_a_guid()
    {
        using var project = new GeneratedProject(
            "saas-standard-react",
            "backend.tenancy=none",
            "module.ddd-depth=strict",
            "module.style=event-sourced",
            "module.event-store=marten",
            "module.cqrs=physical");
        project.AddModule("billing");
        project.Build();

        var (untouched, untouchedOutput) = project.Test("tests/Architecture.Tests/Architecture.Tests.csproj");
        untouched.ShouldBe(0, untouchedOutput);
        Named(untouchedOutput).ShouldBeEmpty();

        project.WriteTypes("src/Modules/Billing/Billing.Application/ReadModels", EventSourcedReadModels);
        project.WriteTypes("src/Modules/Billing/Billing.Infrastructure/Projections", Projection);
        project.Build();

        var (_, output) = project.Test("tests/Architecture.Tests/Architecture.Tests.csproj");

        Named(output).ShouldBe(
        [
            "Shop.Modules.Billing.Application.ReadModels.SampleCopy.Id holds Guid",
            "Shop.Modules.Billing.Application.ReadModels.SampleCount.Count holds Int32",
        ]);
    }

    /// <summary>The project as the given fabric wrote it, so what is report-only does not depend on this build's version.</summary>
    private static void RecordGenerator(GeneratedProject project, string version)
    {
        var fabricYaml = File.ReadAllText(Path.Combine(project.ProjectDirectory, "fabric.yaml"));
        project.Write("fabric.yaml", GeneratorLine().Replace(fabricYaml, $"generator: {version}"));
    }

    private static List<string> Named(string output) =>
        [.. Violation().Matches(output).Select(match => match.Value).Distinct().Order(StringComparer.Ordinal)];

    [GeneratedRegex("^generator: .*$", RegexOptions.Multiline)]
    private static partial Regex GeneratorLine();

    [GeneratedRegex(@"Shop\.Modules\.\S+ (holds \w+|answers \w+|takes \w+ as \w+|is marked [^,;]+?(project|reason))")]
    private static partial Regex Violation();
}
