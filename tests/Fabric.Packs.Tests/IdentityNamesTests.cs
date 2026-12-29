using System.Text.RegularExpressions;
using Fabric.Core.Generation;

namespace Fabric.Packs.Tests;

/// <summary>
/// A strongly typed identity is named after what it identifies, followed by <c>Identifier</c> (ADR-0031), and only the
/// type is: properties, DTO members, events, columns and the OpenAPI document keep their names.
/// </summary>
public sealed partial class IdentityNamesTests
{
    private const string Rule = "IdentitiesAreNamedIdentifier";
    private const string Dashboards = "frontend.dashboards=user-editable";
    private const string ArchitectureTests = "tests/Architecture.Tests/Architecture.Tests.csproj";

    [Theory]
    [InlineData("saas-standard-react", Dashboards)]
    [InlineData("saas-strict-react", Dashboards)]
    [InlineData("saas-services-vue")]
    [InlineData("industrial-event-driven-mfe", Dashboards)]
    [InlineData("industrial-event-driven-mfe", Dashboards, "module.ddd-depth=strict")]
    [InlineData("industrial-event-driven-mfe", "module.event-store=kurrentdb", "module.cqrs=logical")]
    public void No_generated_identity_is_named_Id_and_every_reference_uses_the_new_name(string profile, params string[] overrides)
    {
        var files = WithBilling(profile, overrides);

        files.Keys.ShouldContain("src/Modules/Billing/Billing.Domain/Samples/SampleIdentifier.cs");
        foreach (var (path, content) in files.Where(file => file.Key.EndsWith(".cs", StringComparison.Ordinal) || file.Key.EndsWith(".md", StringComparison.Ordinal)))
        {
            OldIdentity().Match(content).Value.ShouldBeEmpty(path);
        }

        files["AGENTS.md"].ShouldContain("InvoiceIdentifier");
    }

    [Fact]
    public void Only_the_type_is_renamed_so_an_event_a_mapping_and_a_migration_keep_their_member_and_column_names()
    {
        var files = WithBilling("saas-strict-react", Dashboards);

        files["src/Modules/Billing/Billing.Domain/Samples/Events/SampleCreated.cs"].ShouldContain("SampleIdentifier Id,");
        files["src/Modules/Billing/Billing.Application/DTOs/BillingSampleDto.cs"].ShouldContain("Guid Id,");
        files["src/Modules/Billing/Billing.Infrastructure/Migrations/20261118000000_CreateSamples.cs"].ShouldContain("id = table.Column<Guid>");
        files["src/Modules/Dashboards/Dashboards.Infrastructure/Migrations/DashboardsDbContextModelSnapshot.cs"].ShouldContain("\"DashboardId\"");
        files["web/app/openapi.json"].ShouldNotContain("Identifier");
    }

    /// <summary>
    /// Report-only until fabric 0.15.0 (ADR-0021): an identity named …Id, a generic and a nested one included, is listed,
    /// and fails once the project records that release. What is not an identity, or only ends in the same letters, is not.
    /// </summary>
    [Fact]
    public void An_identity_named_Id_is_listed_until_0_15_0_and_fails_from_then_on()
    {
        using var project = new GeneratedProject("saas-strict-react");
        project.AddModule("billing");
        project.WriteTypes("src/Modules/Billing/Billing.Domain/Invoices", """
            namespace Shop.Modules.Billing.Domain.Invoices;

            public sealed record InvoiceId : IValueObject<Guid>
            {
                private InvoiceId(Guid value) => Value = value;

                public Guid Value { get; }

                public static InvoiceId From(Guid value) => new(value);
            }

            internal sealed record TypedId<TTag> : IValueObject<Guid>
                where TTag : notnull
            {
                private TypedId(Guid value) => Value = value;

                public Guid Value { get; }

                public static TypedId<TTag> From(Guid value) => new(value);
            }

            internal static class Archive
            {
                internal sealed record BoxId : IValueObject<Guid>
                {
                    private BoxId(Guid value) => Value = value;

                    public Guid Value { get; }

                    public static BoxId From(Guid value) => new(value);
                }
            }

            public sealed record ReceiptIdentifier : IValueObject<Guid>
            {
                private ReceiptIdentifier(Guid value) => Value = value;

                public Guid Value { get; }

                public static ReceiptIdentifier From(Guid value) => new(value);
            }

            public sealed record PriceGrid : IValueObject<Guid>
            {
                private PriceGrid(Guid value) => Value = value;

                public Guid Value { get; }

                public static PriceGrid From(Guid value) => new(value);
            }

            public sealed record ExternalId : IValueObject<string>
            {
                private ExternalId(string value) => Value = value;

                public string Value { get; }

                public static ExternalId From(string value) => new(value);
            }
            """);
        project.Build();

        RecordGenerator(project, "0.14.0");
        var (reportedExitCode, reported) = project.Test(ArchitectureTests);

        reportedExitCode.ShouldBe(0, reported);
        reported.ShouldContain($"skipped Shop.Architecture.Tests.ArchitectureRulesTests.Rule_holds(rule: \"{Rule}\")", customMessage: reported);
        reported.ShouldContain("Report-only until fabric 0.15.0", customMessage: reported);
        ShouldNameTheOldIdentities(reported);

        RecordGenerator(project, "0.15.0");
        var (enforcedExitCode, enforced) = project.Test(ArchitectureTests);

        enforcedExitCode.ShouldNotBe(0, enforced);
        enforced.ShouldContain($"failed Shop.Architecture.Tests.ArchitectureRulesTests.Rule_holds(rule: \"{Rule}\")", customMessage: enforced);
        enforced.ShouldContain("failed: 1", customMessage: enforced);
        ShouldNameTheOldIdentities(enforced);
    }

    /// <summary>What fabric writes meets the rule from its first release (ADR-0021 R3), the dashboards module's identity included.</summary>
    [Theory]
    [InlineData("saas-strict-react", Dashboards)]
    [InlineData("industrial-event-driven-mfe", Dashboards, "module.ddd-depth=strict")]
    public void A_new_strict_project_meets_the_rule(string profile, params string[] overrides)
    {
        using var project = new GeneratedProject(profile, overrides);
        project.AddModule("billing");
        project.Build();
        RecordGenerator(project, "0.15.0");

        var (exitCode, output) = project.Test(ArchitectureTests);

        exitCode.ShouldBe(0, output);
        output.ShouldContain("skipped: 0", customMessage: output);
        File.Exists(Path.Combine(project.ProjectDirectory, "tests", "Architecture.Tests", "Rules", Rule + ".cs")).ShouldBeTrue();
    }

    private static void ShouldNameTheOldIdentities(string output)
    {
        output.ShouldContain("Shop.Modules.Billing.Domain.Invoices.InvoiceId is an identity: name it InvoiceIdentifier.", customMessage: output);
        output.ShouldContain("Shop.Modules.Billing.Domain.Invoices.TypedId`1 is an identity: name it TypedIdentifier.", customMessage: output);
        output.ShouldContain("Shop.Modules.Billing.Domain.Invoices.Archive+BoxId is an identity: name it BoxIdentifier.", customMessage: output);
        output.ShouldNotContain("ReceiptIdentifier is an identity", customMessage: output);
        output.ShouldNotContain("PriceGrid is an identity", customMessage: output);
        output.ShouldNotContain("ExternalId is an identity", customMessage: output);
        output.ShouldNotContain("SampleIdentifier is an identity", customMessage: output);
    }

    private static void RecordGenerator(GeneratedProject project, string version)
    {
        var path = Path.Combine(project.ProjectDirectory, FabricFile.FileName);
        var lines = File.ReadAllLines(path);
        lines.Count(line => line.StartsWith("generator:", StringComparison.Ordinal)).ShouldBe(1);
        File.WriteAllLines(path, lines.Select(line => line.StartsWith("generator:", StringComparison.Ordinal) ? $"generator: {version}" : line));
    }

    private static Dictionary<string, string> WithBilling(string profile, params string[] overrides)
    {
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", profile, overrides);
        generated.Errors.ShouldBeEmpty();
        var files = generated.Files.ToDictionary(file => file.Path, file => file.Content, StringComparer.Ordinal);
        var record = FabricFile.Read(new StringReader(files[FabricFile.FileName]), FabricFile.FileName);
        var addition = Generator.AddModule(Repository.Catalog, Repository.GeneratorPacks, record, "billing", []);
        addition.Errors.ShouldBeEmpty();
        foreach (var file in addition.Created)
        {
            files[file.Path] = file.Content;
        }

        return files;
    }

    /// <summary>
    /// An identity type fabric named before 0.14.0. A property or member (<c>Guid InvoiceId</c>, <c>message.InvoiceId</c>)
    /// and a column in a string keep that name.
    /// </summary>
    [GeneratedRegex("""(?<!Guid )(?<![."])\b(?:Sample|Dashboard|IAggregate|Invoice|Typed)Id\b""")]
    private static partial Regex OldIdentity();
}
