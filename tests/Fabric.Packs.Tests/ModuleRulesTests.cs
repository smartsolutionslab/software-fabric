using System.Text.RegularExpressions;
using Fabric.Core.Generation;
using Fabric.Core.Packs;

namespace Fabric.Packs.Tests;

/// <summary>
/// #926 T3: an architecture rule a module option brings is written once per project, as the abstract
/// <c>Module&lt;Rule&gt;</c>, and each module that chose the option has a class of its own (<c>BillingHoldsNoPrimitives</c>)
/// that names the module and nothing else. The per-module classes keep their names, which are what a run reports and
/// what ADR-0021 holds back until a release.
/// </summary>
public sealed partial class ModuleRulesTests
{
    private const string Rules = "tests/Architecture.Tests/Rules/";

    private const string ModulePrefix = "{{ module.namespace }}";

    /// <summary>Every rule a module option writes per module, less the module's name.</summary>
    private static readonly string[] PerModuleRules =
    [
        "AggregatesHaveNoPublicSetters",
        "DomainIsPure",
        "EntitiesKnowNoPersistence",
        "EventSourcedDomainIsPure",
        "EventsTakeValueObjectsByConstructor",
        "HandlersBuildNoDtos",
        "HasOneModel",
        "HoldsNoPrimitives",
        "ModelsHoldNoPrimitives",
        "OnlyMappingsBuildDtos",
        "QueriesHoldNoPrimitives",
        "TypeParametersExcludeNull",
        "ValueObjectsHaveOneValue",
    ];

    private const string NullableTypeParameter = "Domain.Invoices.Box`1 does not constrain its type parameter T to exclude null; add where T : notnull (or class, struct, unmanaged, or a base type or interface that is not nullable), so the rules read a value object it stands for as not nullable.";

    private const string BuiltDto = "Application.Queries.FindInvoice.FindInvoiceHandler builds InvoiceDto itself; map it with ToInvoiceDto() from its <Model>Mappings class instead.";

    private const string UseAValueObject = "holds String; introduce a value object (IValueObject<T>).";

    private const string EntityFramework = "references Microsoft.EntityFrameworkCore.Abstractions";

    /// <summary>What the rules find in the planted modules, as the per-module copies of 0.13.0 and before worded it.</summary>
    private static readonly string[] ExpectedFindings =
    [
        "BillingAggregatesHaveNoPublicSetters: Shop.Modules.Billing.Domain.Invoices.Invoice.Note has a public setter.",
        $"BillingDomainIsPure: Shop.Modules.Billing.Domain {EntityFramework}.",
        $"BillingHandlersBuildNoDtos: Shop.Modules.Billing.{BuiltDto}",
        $"BillingHoldsNoPrimitives: Shop.Modules.Billing.Domain.Invoices.Invoice.Note {UseAValueObject}",
        $"BillingOnlyMappingsBuildDtos: Shop.Modules.Billing.{BuiltDto}",
        $"BillingQueriesHoldNoPrimitives: Shop.Modules.Billing.Application.Queries.FindInvoice.FindInvoice.Number {UseAValueObject}",
        $"BillingTypeParametersExcludeNull: Shop.Modules.Billing.{NullableTypeParameter}",
        "LedgerAggregatesHaveNoPublicSetters: Shop.Modules.Ledger.Domain.Invoices.Invoice.Note has a public setter.",
        $"LedgerEventSourcedDomainIsPure: Shop.Modules.Ledger.Domain {EntityFramework}.",
        "LedgerEventsTakeValueObjectsByConstructor: Shop.Modules.Ledger.Domain.Invoices.InvoiceNoted.Label carries a value object outside its constructor; make it a parameter of the constructor System.Text.Json selects ([JsonConstructor], else the public parameterless one, else the only public one), so a stored event without it fails to read.",
        $"LedgerHandlersBuildNoDtos: Shop.Modules.Ledger.{BuiltDto}",
        $"LedgerHoldsNoPrimitives: Shop.Modules.Ledger.Domain.Invoices.Invoice.Note {UseAValueObject}",
        $"LedgerOnlyMappingsBuildDtos: Shop.Modules.Ledger.{BuiltDto}",
        $"LedgerQueriesHoldNoPrimitives: Shop.Modules.Ledger.Application.Queries.FindInvoice.FindInvoice.Number {UseAValueObject}",
        $"LedgerTypeParametersExcludeNull: Shop.Modules.Ledger.{NullableTypeParameter}",
        "LedgerValueObjectsHaveOneValue: Shop.Modules.Ledger.Domain.Invoices.Money is a value object over more than one value; the event store writes a value object as its one backing value, so implement IValueObject<T> for exactly one T.",
        $"NotesEntitiesKnowNoPersistence: Shop.Modules.Notes.Domain {EntityFramework}; map entities in Infrastructure.",
        "NotesHasOneModel: Shop.Modules.Notes.Application.EntryReadModel is a separate read model; without CQRS a module reads the entities it writes.",
    ];

    [Fact]
    public void Every_per_module_rule_only_names_its_module_and_derives_from_the_one_generic_rule_its_pack_writes()
    {
        List<string> findings = [];
        List<string> rules = [];
        foreach (var (pack, file) in Repository.Packs.Packs.Values
            .SelectMany(pack => pack.Files.Select(file => (Pack: pack, File: file)))
            .Where(rule => rule.File.PerModule && rule.File.Target.StartsWith(Rules, StringComparison.Ordinal)))
        {
            var rule = file.Target[(Rules.Length + ModulePrefix.Length)..^".cs".Length];
            rules.Add(rule);
            var generic = pack.Files.SingleOrDefault(candidate => candidate.Target == $"{Rules}Module{rule}.cs");
            var isWrittenOnce = generic is { PerModule: false }
                && Source(pack, generic).Contains($"public abstract class Module{rule}(", StringComparison.Ordinal);
            if (!isWrittenOnce)
            {
                findings.Add($"{pack.Option} writes no abstract Module{rule} once per project");
            }

            var source = Source(pack, file);
            if (!source.Contains($": Module{rule}(", StringComparison.Ordinal) || source.Contains('{' + "\n", StringComparison.Ordinal))
            {
                findings.Add($"{pack.Option}: {file.Template} writes the rule itself for every module");
            }
        }

        findings.ShouldBeEmpty();
        rules.Order(StringComparer.Ordinal).ShouldBe(PerModuleRules);
    }

    /// <summary>
    /// Adding a second module of the same choices adds its classes and leaves the generic rules as they are; a project
    /// gets the generic rules its modules use and no other.
    /// </summary>
    [Fact]
    public void A_project_has_each_generic_rule_once_and_a_class_of_its_own_for_every_module()
    {
        using var project = new GeneratedProject("saas-strict-react");
        project.Regenerate(("billing", []), ("orders", []));

        RuleFiles(project).ShouldBe(
            [
                .. PerModuleRulesOf("Billing"),
                .. PerModuleRulesOf("Module"),
                .. PerModuleRulesOf("Orders"),
            ]);
        List<string> ofBilling = [.. PerModuleRulesOf("Billing").Select(rule => File.ReadAllText(Path.Combine(project.ProjectDirectory, Rules, $"{rule}.cs")))];
        ofBilling.ShouldAllBe(source => source.Split('\n').Length <= 12);
    }

    /// <summary>
    /// <c>add-module</c> writes only the module's own files when no option is new to the project, so every generic rule the
    /// module's classes derive from is there before it: with the choices as the project's defaults and no module yet, and
    /// where strict depth and event sourcing are in the project but no module has both.
    /// </summary>
    [Theory]
    [InlineData("strict", false)]
    [InlineData("light", true)]
    public void The_generic_rules_a_module_added_later_derives_from_are_already_in_the_project(string defaultDepth, bool earlierModules)
    {
        using var project = new GeneratedProject("industrial-event-driven-mfe", $"module.ddd-depth={defaultDepth}");
        if (earlierModules)
        {
            project.Regenerate(
                ("billing", ["module.style=ddd", "module.cqrs=logical", "module.ddd-depth=strict"]),
                ("shipping", []));
        }

        project.AddModule("orders", "module.ddd-depth=strict");

        var classes = Directory.EnumerateFiles(Path.Combine(project.ProjectDirectory, Rules), "Orders*.cs").Select(File.ReadAllText).ToList();
        classes.ShouldContain(source => source.Contains("EventsTakeValueObjectsByConstructor", StringComparison.Ordinal));
        foreach (var generic in classes.Select(source => GenericRule().Match(source).Groups[1].Value))
        {
            File.Exists(Path.Combine(project.ProjectDirectory, Rules, $"{generic}.cs")).ShouldBeTrue(generic);
        }
    }

    /// <summary>
    /// Every per-module rule, for each module style that brings it, names its module's violation; and names nothing of a
    /// module that did not choose the option, or that chose it and meets it. <c>bill</c> is strict and clean, and its name
    /// is the start of <c>billing</c>'s; <c>shipping</c> is light and holds what only strict refuses; <c>notes</c>, CRUD
    /// without CQRS, builds a DTO in a handler.
    /// </summary>
    [Fact]
    public void Each_rule_names_the_violation_of_its_own_module_in_every_style_and_nothing_else()
    {
        using var project = new GeneratedProject("saas-strict-react", "backend.tenancy=none");
        project.Regenerate(
            ("bill", []),
            ("billing", []),
            ("ledger", ["module.style=event-sourced", "module.event-store=marten"]),
            ("notes", ["module.style=crud", "module.cqrs=none"]),
            ("shipping", ["module.ddd-depth=light"]));
        foreach (var module in new[] { "Billing", "Ledger", "Notes" })
        {
            project.Write($"src/Modules/{module}/{module}.Domain/{module}.Domain.csproj", """
                <Project Sdk="Microsoft.NET.Sdk">
                  <ItemGroup>
                    <PackageReference Include="Microsoft.EntityFrameworkCore.Relational" />
                  </ItemGroup>
                </Project>
                """);
        }

        WriteStrictDomain(project, "Billing", "Shop.BuildingBlocks.Domain", "Invoice(SampleIdentifier id) : AggregateRoot<SampleIdentifier>(id)", string.Empty, "[Index(nameof(Note))]\n");
        WriteStrictDomain(project, "Shipping", "Shop.BuildingBlocks.Domain", "Invoice(SampleIdentifier id) : AggregateRoot<SampleIdentifier>(id)", string.Empty, string.Empty);
        WriteStrictDomain(project, "Ledger", "Shop.BuildingBlocks.EventSourcing", "Invoice : EventSourcedAggregate<SampleIdentifier>", """

                private Invoice()
                {
                }

                private void Apply(InvoiceNoted noted) => Id = noted.Invoice;

            """, "[Index(nameof(Note))]\n");
        project.WriteTypes("src/Modules/Ledger/Ledger.Domain/Invoices", """
            using Shop.BuildingBlocks.EventSourcing;
            using Shop.Modules.Ledger.Domain.Samples;

            namespace Shop.Modules.Ledger.Domain.Invoices;

            public sealed record InvoiceNoted(SampleIdentifier Invoice) : IDomainEvent
            {
                public SampleName Label { get; init; } = default!;
            }

            public sealed record Money : IValueObject<decimal>, IValueObject<int>
            {
                private Money(
                    decimal amount,
                    int scale)
                {
                    Amount = amount;
                    Scale = scale;
                }

                public decimal Amount { get; }

                public int Scale { get; }

                decimal IValueObject<decimal>.Value => Amount;

                int IValueObject<int>.Value => Scale;

                public static Money From(
                    decimal amount,
                    int scale) => new(amount, scale);
            }
            """);
        project.Write("src/Modules/Notes/Notes.Domain/Entry.cs", """
            using Microsoft.EntityFrameworkCore;

            namespace Shop.Modules.Notes.Domain;

            [Index(nameof(Text))]
            public sealed class Entry
            {
                public Guid Id { get; set; }

                public string Text { get; set; } = string.Empty;
            }
            """);
        project.Write("src/Modules/Notes/Notes.Application/EntryReadModel.cs", """
            namespace Shop.Modules.Notes.Application;

            public sealed record EntryReadModel(Guid Id);
            """);
        foreach (var module in new[] { "Billing", "Ledger", "Notes" })
        {
            project.WriteTypes($"src/Modules/{module}/{module}.Application/Queries/FindInvoice", $$"""
                using Shop.BuildingBlocks.Messaging;

                namespace Shop.Modules.{{module}}.Application.Queries.FindInvoice;

                public sealed record FindInvoice(string Number) : IQuery<InvoiceDto>;

                public sealed record InvoiceDto(string Number);

                public sealed class FindInvoiceHandler : IQueryHandler<FindInvoice, InvoiceDto>
                {
                    public Task<InvoiceDto> HandleAsync(
                        FindInvoice query,
                        CancellationToken cancellationToken)
                    {
                        Ensure.That(query).IsNotNull();
                        return Task.FromResult(new InvoiceDto(query.Number));
                    }
                }
                """);
        }

        project.Write("tests/Architecture.Tests/Rules/FindingsProbe.cs", """
            namespace Shop.Architecture.Tests.Rules;

            public sealed class FindingsProbe : IArchitectureRule
            {
                public string Description => "Writes what every rule finds, one finding a line.";

                public IEnumerable<string> Violations(ArchitectureModel model)
                {
                    var findings = ArchitectureModel.Rules
                        .Where(rule => rule is not FindingsProbe)
                        .SelectMany(rule => rule.Violations(model).Select(violation => $"{rule.GetType().Name}: {violation}"));
                    File.WriteAllLines(Path.Combine(Repository.Root, "findings.txt"), findings);
                    return [];
                }
            }
            """);
        project.Build("tests/Architecture.Tests");
        var (_, output) = project.Test("tests/Architecture.Tests/Architecture.Tests.csproj");

        var written = Path.Combine(project.ProjectDirectory, "findings.txt");
        File.Exists(written).ShouldBeTrue(output);
        File.ReadAllLines(written)
            .Where(finding => OfAModule().IsMatch(finding))
            .Order(StringComparer.Ordinal)
            .ShouldBe(ExpectedFindings);
    }

    private static void WriteStrictDomain(
        GeneratedProject project,
        string module,
        string buildingBlocks,
        string aggregate,
        string members,
        string attribute)
    {
        var persistence = attribute.Length == 0 ? string.Empty : "using Microsoft.EntityFrameworkCore;\n";
        var directory = $"src/Modules/{module}/{module}.Domain/Invoices";
        project.Write($"{directory}/Invoice.cs", $$"""
            {{persistence}}using {{buildingBlocks}};
            using Shop.Modules.{{module}}.Domain.Samples;

            namespace Shop.Modules.{{module}}.Domain.Invoices;

            {{attribute}}public sealed class {{aggregate}}
            {
            {{members}}
                public string Note { get; set; } = "none";
            }
            """);
        project.Write($"{directory}/Box.cs", $"""
            namespace Shop.Modules.{module}.Domain.Invoices;

            public sealed record Box<T>(T Content);
            """);
    }

    private static List<string> RuleFiles(GeneratedProject project) =>
        [.. Directory.EnumerateFiles(Path.Combine(project.ProjectDirectory, Rules))
            .Select(file => Path.GetFileNameWithoutExtension(file))
            .Where(name => ModuleRule().IsMatch(name))
            .Order(StringComparer.Ordinal)];

    /// <summary>What a strict, domain-driven module with logical CQRS has.</summary>
    private static IEnumerable<string> PerModuleRulesOf(string prefix) =>
        PerModuleRules
            .Where(rule => rule is not ("EntitiesKnowNoPersistence" or "EventSourcedDomainIsPure" or "EventsTakeValueObjectsByConstructor" or "HasOneModel" or "ValueObjectsHaveOneValue"))
            .Select(rule => prefix + rule);

    private static string Source(PackManifest pack, PackFile file) => File.ReadAllText(Path.Combine(pack.Directory, file.Template));

    [GeneratedRegex(@": (Module\w+)\(")]
    private static partial Regex GenericRule();

    [GeneratedRegex("^(Billing|Orders|Module)[A-Z]")]
    private static partial Regex ModuleRule();

    [GeneratedRegex("^(Bill|Billing|Ledger|Notes|Shipping|Module)[A-Z]")]
    private static partial Regex OfAModule();
}
