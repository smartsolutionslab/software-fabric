using System.Text.RegularExpressions;
using Fabric.Core.Generation;

namespace Fabric.Packs.Tests;

/// <summary>
/// frontend.dashboards user-editable under backend.result-style union (ADR-0022 D7, #962): the dashboards module's use
/// cases return <c>Result&lt;T&gt;</c>, its Domain returns <c>Result&lt;T, DomainError&gt;</c>, and a module's widget
/// is a query answering <c>Result&lt;ChartSeries&gt;</c> or <c>Result&lt;PagedResult&lt;TRow&gt;&gt;</c>.
/// </summary>
public sealed partial class UnionDashboardsTests
{
    private const string Union = "backend.result-style=union";
    private const string Dashboards = "frontend.dashboards=user-editable";

    private const string BillingWidgets = """
        using Shop.BuildingBlocks.Dashboards;
        using Shop.BuildingBlocks.Messaging;

        namespace Shop.Modules.Billing.Application.Queries.Revenue;

        public sealed record Revenue : IQuery<Result<ChartSeries>>;

        public sealed class RevenueHandler : IQueryHandler<Revenue, Result<ChartSeries>>
        {
            public Task<Result<ChartSeries>> HandleAsync(
                Revenue query,
                CancellationToken cancellationToken)
            {
                var values = new ChartValues("Revenue", [42m]);
                var revenue = new ChartSeries(["January"], [values]);
                return Task.FromResult<Result<ChartSeries>>(revenue);
            }
        }

        public sealed record OpenInvoiceDto(string Number);

        public static class OpenInvoiceMappings
        {
            extension(string number)
            {
                public OpenInvoiceDto ToOpenInvoiceDto() => new(number);
            }
        }

        public sealed record OpenInvoices(
            Page Page,
            PageSize PageSize) : IQuery<Result<PagedResult<OpenInvoiceDto>>>;

        public sealed class OpenInvoicesHandler : IQueryHandler<OpenInvoices, Result<PagedResult<OpenInvoiceDto>>>
        {
            public Task<Result<PagedResult<OpenInvoiceDto>>> HandleAsync(
                OpenInvoices query,
                CancellationToken cancellationToken)
            {
                var row = "INV-1".ToOpenInvoiceDto();
                var invoices = new PagedResult<OpenInvoiceDto>(
                    [row],
                    1,
                    query.Page.Value,
                    query.PageSize.Value);
                return Task.FromResult<Result<PagedResult<OpenInvoiceDto>>>(invoices);
            }
        }

        public sealed class BillingWidgets : IModuleWidgets
        {
            public void Declare(WidgetCatalogBuilder widgets) =>
                widgets
                    .Chart("revenue", "Revenue", () => new Revenue())
                    .Table<OpenInvoices, OpenInvoiceDto>(
                        "open-invoices",
                        "Open invoices",
                        (page, pageSize) => new OpenInvoices(page, pageSize));
        }
        """;

    [Theory]
    [InlineData("saas-standard-react")]
    [InlineData("saas-strict-react")]
    [InlineData("lean-crud", "backend.authorization=roles")]
    [InlineData("industrial-event-driven-mfe")]
    public void A_union_project_with_dashboards_builds_and_passes_its_dashboards_and_architecture_tests(string profile, params string[] overrides)
    {
        using var project = new GeneratedProject(profile, [Union, Dashboards, .. overrides]);
        project.AddModule("billing");
        project.WriteTypes("src/Modules/Billing/Billing.Application/Queries/Revenue", BillingWidgets);
        project.Build();

        foreach (var tests in new[] { "tests/Modules/Dashboards.Tests/Dashboards.Tests.csproj", "tests/Architecture.Tests/Architecture.Tests.csproj" })
        {
            var (exitCode, output) = project.Test(tests);
            exitCode.ShouldBe(0, output);
            output.ShouldContain("failed: 0");
        }
    }

    /// <summary>
    /// A switch on a union names every case, so a new case fails the build until it is handled: a <c>default:</c> or a
    /// <c>_ =&gt;</c> arm would hide it (the union style's agents.md). No dashboards file the pack renders has one.
    /// </summary>
    [Theory]
    [InlineData("saas-standard-react")]
    [InlineData("saas-strict-react")]
    [InlineData("lean-crud", "backend.authorization=roles")]
    [InlineData("industrial-event-driven-mfe")]
    [InlineData("industrial-event-driven-mfe", "backend.absence=nullable")]
    public void No_switch_in_the_dashboards_code_has_a_discard_arm(string profile, params string[] overrides)
    {
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", profile, [Union, Dashboards, .. overrides]);
        generated.Errors.ShouldBeEmpty();

        var dashboardsCode = generated.Files
            .Where(file => file.Path.EndsWith(".cs", StringComparison.Ordinal)
                && (file.Path.Contains("/Dashboards/", StringComparison.Ordinal) || file.Path.Contains("/Dashboards.", StringComparison.Ordinal)))
            .ToList();
        dashboardsCode.ShouldNotBeEmpty();
        dashboardsCode
            .Where(file => DiscardArm().IsMatch(file.Content))
            .Select(file => file.Path)
            .ShouldBeEmpty();
    }

    [Fact]
    public void Its_agents_md_declares_a_widget_by_the_union_result()
    {
        using var project = new GeneratedProject("saas-standard-react", Union, Dashboards);

        var agents = File.ReadAllText(Path.Combine(project.ProjectDirectory, "AGENTS.md"));
        agents.ShouldContain("for a query answering `Result<ChartSeries>`");
        agents.ShouldContain("for one answering `Result<PagedResult<OpenInvoiceDto>>`");
        agents.ShouldContain("the row is a DTO, built by its `*Mappings` class");
        agents.ShouldNotContain("Result<ChartSeries, ApiError>");
    }

    [GeneratedRegex(@"^\s*(default:|_ =>)", RegexOptions.Multiline)]
    private static partial Regex DiscardArm();
}
