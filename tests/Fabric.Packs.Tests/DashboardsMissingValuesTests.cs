namespace Fabric.Packs.Tests;

/// <summary>
/// A dashboard saved without a name, or with a widget missing its key, source or visual, is the caller's mistake and
/// answers with the dashboard's own code and 400, whichever guard style the project chose: the missing value is an
/// absence the dashboard or its use case refuses, never a null a value object's guard meets (ADR-0026, #920). The
/// generated module's own tests assert the code and the status; this runs them under both guard styles for each style
/// and depth whose command carries value objects.
/// </summary>
[Collection(FixedPorts.Name)]
public sealed class DashboardsMissingValuesTests
{
    [Theory]
    [InlineData("saas-standard-react", "light", "ensure-that")]
    [InlineData("saas-standard-react", "light", "bcl")]
    [InlineData("saas-strict-react", "strict", "ensure-that")]
    [InlineData("saas-strict-react", "strict", "bcl")]
    [InlineData("industrial-event-driven-mfe", "light", "ensure-that")]
    [InlineData("industrial-event-driven-mfe", "light", "bcl")]
    [InlineData("industrial-event-driven-mfe", "strict", "ensure-that")]
    [InlineData("industrial-event-driven-mfe", "strict", "bcl")]
    public void A_missing_name_or_widget_field_is_refused_with_the_dashboards_code_under_either_guard_style(
        string profile,
        string depth,
        string guards)
    {
        using var project = new GeneratedProject(
            profile,
            "frontend.dashboards=user-editable",
            "backend.absence=nullable",
            $"module.ddd-depth={depth}",
            $"backend.guards={guards}");
        var tests = File.ReadAllText(
            Path.Combine(project.ProjectDirectory, "tests/Modules/Dashboards.Tests/Commands/SaveDashboardTests.cs"));
        tests.ShouldContain("public async Task A_request_without_a_name_is_refused_as_an_invalid_name()");
        tests.ShouldContain(
            "public async Task A_widget_without_a_source_is_refused_as_unknown_and_one_without_a_key_or_visual_as_invalid()");
        project.Build();

        var (moduleExitCode, moduleOutput) = project.Test("tests/Modules/Dashboards.Tests/Dashboards.Tests.csproj");
        moduleExitCode.ShouldBe(0, moduleOutput);
        moduleOutput.ShouldContain("failed: 0");

        var (architectureExitCode, architectureOutput) = project.Test("tests/Architecture.Tests/Architecture.Tests.csproj");
        architectureExitCode.ShouldBe(0, architectureOutput);
        architectureOutput.ShouldContain("failed: 0");
    }
}
