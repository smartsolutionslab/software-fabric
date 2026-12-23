using Fabric.Core.Generation;

namespace Fabric.Packs.Tests;

/// <summary>
/// The rules that count what is left of the old API (ADR-0016 C5, O3): a project moved to the union and to nullable
/// absence builds with its old code and passes its architecture tests, which name each use, until the release that
/// removes the API fails on them.
/// </summary>
public sealed class OldApiIsReplacedTests
{
    private const string Profile = "lean-crud";

    private const string Union = "backend.result-style=union";

    private const string Nullable = "backend.absence=nullable";

    private const string ArchitectureTests = "tests/Architecture.Tests/Architecture.Tests.csproj";

    private const string ResultRule = "OldResultApiIsReplaced";

    private const string AbsenceRule = "OldAbsenceApiIsReplaced";

    [Fact]
    public void Old_code_is_named_without_failing_until_the_release_that_removes_the_api()
    {
        using var project = new GeneratedProject(Profile, Union, Nullable);
        project.AddModule("billing");
        OldApiCode.WriteTo(project);
        project.Build();

        var (exitCode, output) = project.Test(ArchitectureTests);

        exitCode.ShouldBe(0, output);
        output.ShouldContain(Outcome("skipped", ResultRule), customMessage: output);
        output.ShouldContain(Outcome("skipped", AbsenceRule), customMessage: output);
        output.ShouldContain("Report-only until fabric 0.14.0", customMessage: output);
        string[] findings =
        [
            "Shop.Modules.Billing.Application.FindReceiptHandler.HandleAsync returns a Result<T, ApiError>, now a Result<T>.",
            "Shop.Modules.Billing.Application.FindReceiptHandler uses Failure of ResultTransition, 2 times.",
            "Shop.Modules.Billing.Application.FindReceiptHandler uses Success of ResultTransition.",
            "Shop.Modules.Billing.Application.FindReceiptHandler uses IsFailure of Result.",
            "Shop.Modules.Billing.Application.FindReceiptHandler uses HasValue of a T?.",
            "Shop.Modules.Billing.Application.FindReceiptHandler uses Value of a T?.",
            "Shop.Modules.Billing.Application.SampleNames uses Match of a T?.",
            "Shop.Modules.Billing.Application.SampleNames uses Map of a T?.",
            "Shop.Modules.Billing.Application.SampleNames uses GetOrDefault of a T?.",
            "src/Modules/Billing/Billing.Application/ReceiptBook.cs:8: an Option<T> stands for absence here.",
            "src/Modules/Billing/Billing.Application/ReceiptBook.cs:9: an Option<T> stands for absence here.",
        ];
        foreach (var finding in findings)
        {
            output.ShouldContain($"- {finding}", customMessage: output);
        }

        RecordGenerator(project, "0.14.0");
        var (enforcedExitCode, enforced) = project.Test(ArchitectureTests);

        enforcedExitCode.ShouldNotBe(0, enforced);
        enforced.ShouldContain(Outcome("failed", ResultRule), customMessage: enforced);
        enforced.ShouldContain(Outcome("failed", AbsenceRule), customMessage: enforced);
    }

    [Fact]
    public void What_the_generator_writes_uses_none_of_the_old_api()
    {
        using var project = new GeneratedProject(
            Profile,
            Union,
            Nullable,
            "backend.llm=anthropic",
            "backend.llm.agents=agent-framework",
            "backend.mcp=server");
        project.AddModule("billing");
        RecordGenerator(project, "0.14.0");
        project.Build();

        foreach (var rule in new[] { ResultRule, AbsenceRule })
        {
            File.Exists(Path.Combine(project.ProjectDirectory, "tests", "Architecture.Tests", "Rules", $"{rule}.cs")).ShouldBeTrue(rule);
        }

        var (exitCode, output) = project.Test(ArchitectureTests);

        exitCode.ShouldBe(0, output);
        output.ShouldNotContain(ResultRule, customMessage: output);
        output.ShouldNotContain(AbsenceRule, customMessage: output);
    }

    [Fact]
    public void An_option_of_the_project_s_own_still_fails_at_once()
    {
        using var project = new GeneratedProject(Profile, Union, Nullable);
        project.AddModule("billing");
        project.Write("src/Modules/Billing/Billing.Domain/Option.cs", """
            namespace Shop.Modules.Billing.Domain;

            internal sealed record Option<T>(T? Value);

            """);
        project.Build();

        var (exitCode, output) = project.Test(ArchitectureTests);

        exitCode.ShouldNotBe(0, output);
        output.ShouldContain(Outcome("failed", "AbsenceIsANullableReference"), customMessage: output);
        output.ShouldContain("src/Modules/Billing/Billing.Domain/Option.cs:3:", customMessage: output);
    }

    private static string Outcome(string outcome, string rule) =>
        $"{outcome} Shop.Architecture.Tests.ArchitectureRulesTests.Rule_holds(rule: \"{rule}\")";

    private static void RecordGenerator(GeneratedProject project, string version)
    {
        var path = Path.Combine(project.ProjectDirectory, FabricFile.FileName);
        var lines = File.ReadAllLines(path);
        lines[Array.FindIndex(lines, line => line.StartsWith("generator:", StringComparison.Ordinal))] = $"generator: {version}";
        File.WriteAllLines(path, lines);
    }
}
