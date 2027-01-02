namespace Fabric.Packs.Tests;

/// <summary>
/// ADR-0021: whether a rule is still report-only depends on the generator fabric.yaml records, read as YAML, so a quoted
/// version, a comment after it or a tab before it is the same version as the plain line fabric writes.
/// </summary>
public sealed class ReportOnlyRuleGeneratorVersionTests
{
    private const string Rule = "WorkflowActionsArePinned";

    private const string ArchitectureTests = "tests/Architecture.Tests/Architecture.Tests.csproj";

    [Fact]
    public void The_generator_fabric_yaml_records_decides_however_its_scalar_is_written()
    {
        var core = Repository.Packs.Packs["base.core"];
        var reportOnly = core with
        {
            Gates = [.. core.Gates.Select(gate => gate.File == $"templates/tests/{Rule}.cs.sbn" ? gate with { EnforcedFrom = "99.0.0" } : gate)],
        };
        using var project = new GeneratedProject("lean-crud", [reportOnly]);
        project.Write(".github/workflows/probe.yml", """
            name: probe
            on: push
            permissions:
              contents: read
            jobs:
              probe:
                runs-on: ubuntu-latest
                steps:
                  - uses: actions/checkout@v4

            """);
        project.Build();

        List<string> notReported = [];
        foreach (var line in new[] { "generator: \"0.12.0\"", "generator: 0.12.0 # released version", "generator:\t0.12.0", "generator: '0.12.0'" })
        {
            RecordGenerator(project, line);
            var (exitCode, output) = project.Test(ArchitectureTests);
            var isReported = output.Contains($"skipped Shop.Architecture.Tests.ArchitectureRulesTests.Rule_holds(rule: \"{Rule}\")", StringComparison.Ordinal)
                && output.Contains("Report-only until fabric 99.0.0", StringComparison.Ordinal);
            if (exitCode != 0 || !isReported)
            {
                notReported.Add($"{line.Replace("\t", "<tab>", StringComparison.Ordinal)} (exit code {exitCode}):\n{output}");
            }
        }

        notReported.ShouldBeEmpty();

        RecordGenerator(project, "generator: \"99.0.0\" # the release that enforces it");
        var (enforcedExitCode, enforced) = project.Test(ArchitectureTests);

        enforcedExitCode.ShouldNotBe(0, enforced);
        enforced.ShouldContain($"failed Shop.Architecture.Tests.ArchitectureRulesTests.Rule_holds(rule: \"{Rule}\")", customMessage: enforced);
        enforced.ShouldContain("actions/checkout@v4 is not pinned", customMessage: enforced);
    }

    private static void RecordGenerator(GeneratedProject project, string line)
    {
        var path = Path.Combine(project.ProjectDirectory, "fabric.yaml");
        var lines = File.ReadAllLines(path);
        lines.Count(recorded => recorded.StartsWith("generator:", StringComparison.Ordinal)).ShouldBe(1);
        File.WriteAllLines(path, lines.Select(recorded => recorded.StartsWith("generator:", StringComparison.Ordinal) ? line : recorded));
    }
}
