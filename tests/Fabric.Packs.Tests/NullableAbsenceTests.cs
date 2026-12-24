using System.Text.Json;
using Fabric.Core.Choices;
using Fabric.Core.Generation;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Fabric.Packs.Tests;

/// <summary>
/// backend.absence nullable as the recommended option (ADR-0026, #920): the catalog marks it, its AGENTS.md section says
/// how absence is modelled, and its three rules hold for what the generator writes and fail on a probe: no
/// <c>Option&lt;T&gt;</c> beside <c>T?</c>, no null-forgiving operator under <c>src/</c>, no sentinel standing for
/// absence. The last two are report-only until the release their gates name (ADR-0021).
/// </summary>
public sealed class NullableAbsenceTests
{
    private const string Profile = "lean-crud";

    private const string Nullable = "backend.absence=nullable";

    private const string ArchitectureTests = "tests/Architecture.Tests/Architecture.Tests.csproj";

    private const string Probes = "src/Modules/Billing/Billing.Domain/Probes";

    private const string CounterpartRule = "AbsenceIsANullableReference";

    private const string CountingRule = "OldAbsenceApiIsReplaced";

    private const string NullForgivingRule = "NoNullForgivingOperatorInSrc";

    private const string SentinelRule = "NoSentinelStandsForAbsence";

    private static readonly CSharpParseOptions ParseOptions = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);

    [Fact]
    public void The_catalog_marks_nullable_recommended_and_the_reference_shows_it()
    {
        var nullable = Repository.Catalog.Dimensions["backend.absence"].Options["nullable"];

        nullable.Note.ShouldNotBeNull().ShouldStartWith("recommended (ADR-0026)");
        var reference = File.ReadAllLines(Path.Combine(Repository.Root, "docs", "catalog.md"));
        reference.ShouldContain(line => line.StartsWith("| `nullable` | supported |", StringComparison.Ordinal)
            && line.Contains("| recommended (ADR-0026)", StringComparison.Ordinal));
    }

    [Fact]
    public void The_nullable_section_of_AGENTS_md_states_how_absence_is_modelled_and_names_its_rules()
    {
        var agents = Generated(Profile, [Nullable]).Single(file => file.Path == "AGENTS.md").Content;

        agents.ShouldContain("| What \"absent\" means | How it is written |");
        agents.ShouldContain("| Technically missing: a lookup found nothing, an optional input, a nullable column | `T?`, read with `is not { } x` |");
        agents.ShouldContain("| A state of the domain (pending or accepted, open or closed) | a type per state, or a union of them, never optional fields |");
        agents.ShouldContain("| \"Not given\" differs from \"given as null\" (agent tool arguments, PATCH) | a small type of its own, only there |");
        agents.ShouldContain("is not { } invoice) return");
        agents.ShouldContain(CounterpartRule);
        agents.ShouldContain(CountingRule);
        agents.ShouldContain(NullForgivingRule);
        agents.ShouldContain(SentinelRule);
    }

    [Fact]
    public void An_agent_tool_s_nullable_argument_is_documented_as_required_and_possibly_null_with_nullable_absence()
    {
        var files = Generated("saas-ai-react", [Nullable]);

        files.Single(file => file.Path == "AGENTS.md").Content
            .ShouldContain("without a default is required and may be null");
        files.Single(file => file.Path == "docs/adr/fabric/backend-llm-agents-agent-framework.md").Content
            .ShouldContain("without a default is required and may be null");
    }

    [Fact]
    public void A_project_generated_with_nullable_absence_holds_its_three_rules_without_a_finding()
    {
        using var project = new GeneratedProject(Profile, Nullable);
        project.AddModule("billing");
        foreach (var rule in new[] { CounterpartRule, NullForgivingRule, SentinelRule })
        {
            File.Exists(Path.Combine(project.ProjectDirectory, "tests", "Architecture.Tests", "Rules", $"{rule}.cs")).ShouldBeTrue(rule);
        }

        project.Build();

        var (exitCode, output) = project.Test(ArchitectureTests);

        exitCode.ShouldBe(0, output);
        output.ShouldContain("failed: 0");
        output.ShouldNotContain("Report-only until fabric", Case.Sensitive, output);
    }

    /// <summary>The probe's type is internal: CA1716 already refuses a public type named Option, which the rule need not repeat.</summary>
    [Fact]
    public void An_Option_declared_under_src_fails_the_counterpart_of_NoNullableReturns_and_its_uses_are_counted()
    {
        using var project = new GeneratedProject(Profile, Nullable);
        project.AddModule("billing");
        project.Write($"{Probes}/Option.cs", """
            namespace Shop.Modules.Billing.Domain.Probes;

            internal sealed record Option<T>(T? Value);
            """);
        project.Write($"{Probes}/Finder.cs", """
            namespace Shop.Modules.Billing.Domain.Probes;

            internal static class Finder
            {
                public static Option<string> Find() => new(null);
            }
            """);
        project.Build();

        var (exitCode, output) = project.Test(ArchitectureTests);

        exitCode.ShouldNotBe(0, output);
        output.ShouldContain($"failed Shop.Architecture.Tests.ArchitectureRulesTests.Rule_holds(rule: \"{CounterpartRule}\")", customMessage: output);
        output.ShouldContain($"{Probes}/Option.cs:3:", customMessage: output);
        output.ShouldContain($"skipped Shop.Architecture.Tests.ArchitectureRulesTests.Rule_holds(rule: \"{CountingRule}\")", customMessage: output);
        output.ShouldContain($"{Probes}/Finder.cs:5:", customMessage: output);
    }

    [Fact]
    public void A_null_forgiving_operator_and_a_sentinel_under_src_are_reported_and_fail_from_the_release_their_gates_name()
    {
        using var project = new GeneratedProject(Profile, Nullable);
        project.AddModule("billing");
        project.Write($"{Probes}/NullForgiving.cs", """
            namespace Shop.Modules.Billing.Domain.Probes;

            public static class NullForgiving
            {
                public static int Length(string? text) => text!.Length;

                public static string Negated(bool flag) => !flag ? "no!" : "yes";

                public static bool Differs(
                    int left,
                    int right) => left != right;
            }
            """);
        project.Write($"{Probes}/Sentinels.cs", """
            namespace Shop.Modules.Billing.Domain.Probes;

            public static class Sentinels
            {
                public static string NameOrEmpty(string? name) => name ?? string.Empty;

                public static string NameOrQuotes(string? name) => name ?? "";

                public static Guid CallerOrEmpty(Guid? caller) => caller ?? Guid.Empty;

                public static Guid NoCaller() => Guid.Empty;

                public static bool IsEmpty(Guid id) => id == Guid.Empty;

                public static bool IsGiven(Guid id) => id != Guid.Empty;

                public static string Blank() => string.Empty;

                public static string NameOrUnknown(string? name) => name ?? "unknown";
            }
            """);
        project.Write("tests/Architecture.Tests/TestsMayForgive.cs", """
            namespace Shop.Architecture.Tests;

            internal static class TestsMayForgive
            {
                public static int Length(string? text) => text!.Length;

                public static Guid CallerOrEmpty(Guid? caller) => caller ?? Guid.Empty;
            }
            """);
        project.Build();

        var (exitCode, output) = project.Test(ArchitectureTests);

        exitCode.ShouldBe(0, output);
        output.ShouldContain($"skipped Shop.Architecture.Tests.ArchitectureRulesTests.Rule_holds(rule: \"{NullForgivingRule}\")", customMessage: output);
        output.ShouldContain($"skipped Shop.Architecture.Tests.ArchitectureRulesTests.Rule_holds(rule: \"{SentinelRule}\")", customMessage: output);
        output.ShouldContain("Report-only until fabric 0.14.0", customMessage: output);
        output.ShouldContain($"{Probes}/NullForgiving.cs:5:", customMessage: output);
        output.ShouldNotContain($"{Probes}/NullForgiving.cs:7:", Case.Sensitive, output);
        output.ShouldNotContain($"{Probes}/NullForgiving.cs:9:", Case.Sensitive, output);
        output.ShouldNotContain($"{Probes}/NullForgiving.cs:11:", Case.Sensitive, output);
        foreach (var line in new[] { 5, 7, 9, 11 })
        {
            output.ShouldContain($"{Probes}/Sentinels.cs:{line}:", customMessage: output);
        }

        Occurrences(output, $"{Probes}/Sentinels.cs:9:").ShouldBe(Occurrences(output, $"{Probes}/Sentinels.cs:11:"), "a fallback to Guid.Empty is one finding, not two.");
        foreach (var line in new[] { 13, 15, 17, 19 })
        {
            output.ShouldNotContain($"{Probes}/Sentinels.cs:{line}:", Case.Sensitive, output);
        }

        output.ShouldNotContain("TestsMayForgive.cs", Case.Sensitive, output);

        RecordGenerator(project, "generator: 0.13.0");
        var (reportedExitCode, reported) = project.Test(ArchitectureTests);

        reportedExitCode.ShouldBe(0, reported);

        RecordGenerator(project, "generator: 0.14.0");
        var (enforcedExitCode, enforced) = project.Test(ArchitectureTests);

        enforcedExitCode.ShouldNotBe(0, enforced);
        enforced.ShouldContain($"failed Shop.Architecture.Tests.ArchitectureRulesTests.Rule_holds(rule: \"{NullForgivingRule}\")", customMessage: enforced);
        enforced.ShouldContain($"failed Shop.Architecture.Tests.ArchitectureRulesTests.Rule_holds(rule: \"{SentinelRule}\")", customMessage: enforced);
        enforced.ShouldContain($"{Probes}/NullForgiving.cs:5:", customMessage: enforced);
        enforced.ShouldContain($"{Probes}/Sentinels.cs:11:", customMessage: enforced);
        enforced.ShouldNotContain("TestsMayForgive.cs", Case.Sensitive, enforced);
    }

    /// <summary>
    /// ADR-0021 R3: what the generator writes meets the rules, with either option, since the two share most templates. Every
    /// combination of the pairwise matrix and every profile, the profiles with nullable absence too, is rendered and its
    /// sources under <c>src/</c> are parsed.
    /// </summary>
    [Fact]
    public void Nothing_the_generator_writes_under_src_forgives_a_null_or_lets_a_sentinel_stand_for_absence()
    {
        List<string> findings = [];
        foreach (var (name, profile, overrides) in ChoiceSets())
        {
            foreach (var file in Generated(profile, overrides).Where(file => file.Path.StartsWith("src/", StringComparison.Ordinal)
                && file.Path.EndsWith(".cs", StringComparison.Ordinal)
                && !file.Path.Contains("/Migrations/", StringComparison.Ordinal)))
            {
                findings.AddRange(Findings(file.Content).Select(finding => $"{name}: {file.Path}:{finding}"));
            }
        }

        findings.ShouldBeEmpty();
    }

    private static IEnumerable<(string Name, string? Profile, IReadOnlyList<string> Overrides)> ChoiceSets()
    {
        foreach (var profile in Repository.Catalog.Profiles.Keys)
        {
            yield return (profile, profile, []);
            yield return ($"{profile} with nullable absence", profile, [Nullable]);
        }

        using var matrix = JsonDocument.Parse(File.ReadAllText(Path.Combine(Repository.Root, "build", "matrix.json")));
        foreach (var combination in matrix.RootElement.GetProperty("combinations").EnumerateArray())
        {
            var name = combination.GetProperty("name").GetString().ShouldNotBeNull();
            var (overrides, errors) = ChoiceSetFile.Read(combination.GetProperty("choices").GetRawText(), name);
            errors.ShouldBeEmpty();
            yield return (name, null, overrides);
        }
    }

    private static IReadOnlyList<Core.Rendering.RenderedFile> Generated(
        string? profile,
        IReadOnlyList<string> overrides)
    {
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", profile, overrides);
        generated.Errors.ShouldBeEmpty();
        return generated.Files;
    }

    /// <summary>The line and kind of each null-forgiving operator and each sentinel in a source, found independently of the generated rules.</summary>
    private static IEnumerable<string> Findings(string source)
    {
        foreach (var node in CSharpSyntaxTree.ParseText(source, ParseOptions).GetRoot().DescendantNodes())
        {
            var line = node.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
            if (node.IsKind(SyntaxKind.SuppressNullableWarningExpression))
            {
                yield return $"{line}: a null-forgiving operator, {node}";
            }
            else if (node is BinaryExpressionSyntax coalesce && coalesce.IsKind(SyntaxKind.CoalesceExpression) && IsSentinel(coalesce.Right))
            {
                yield return $"{line}: a fallback to a sentinel, {node}";
            }
            else if (node.ToString() == "Guid.Empty"
                && node.Parent is not BinaryExpressionSyntax { RawKind: (int)SyntaxKind.EqualsExpression or (int)SyntaxKind.NotEqualsExpression or (int)SyntaxKind.CoalesceExpression })
            {
                yield return $"{line}: Guid.Empty used as a value, {node.Parent}";
            }
        }
    }

    private static bool IsSentinel(ExpressionSyntax expression) =>
        expression.ToString() is "Guid.Empty" or "string.Empty" or "String.Empty" or "\"\"";

    private static int Occurrences(
        string text,
        string part) => text.Split(part).Length - 1;

    private static void RecordGenerator(
        GeneratedProject project,
        string line)
    {
        var path = Path.Combine(project.ProjectDirectory, "fabric.yaml");
        var lines = File.ReadAllLines(path);
        lines.Count(recorded => recorded.StartsWith("generator:", StringComparison.Ordinal)).ShouldBe(1);
        File.WriteAllLines(path, lines.Select(recorded => recorded.StartsWith("generator:", StringComparison.Ordinal) ? line : recorded));
    }
}
