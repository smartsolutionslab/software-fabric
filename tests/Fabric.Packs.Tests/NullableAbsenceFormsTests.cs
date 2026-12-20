using System.Text.Json;
using Fabric.Core.Choices;
using Fabric.Core.Generation;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Fabric.Packs.Tests;

/// <summary>
/// The three rules of nullable absence (ADR-0026, #920) against the forms a first reading misses: parentheses, casts and
/// <c>checked</c> around a sentinel or around what it is compared with, a null check written as <c>?:</c> or
/// <c>??=</c> instead of <c>??</c>, and <c>is</c> patterns. The probes lie under <c>src/</c> outside every project, so the
/// rules read them and no compiler does: a rule that reads source text must hold for text however it is written.
/// </summary>
public sealed class NullableAbsenceFormsTests
{
    private const string Profile = "lean-crud";

    private const string Nullable = "backend.absence=nullable";

    private const string ArchitectureTests = "tests/Architecture.Tests/Architecture.Tests.csproj";

    private const string Probes = "src/Probes";

    private static readonly int[] SentinelsRefusedOrHonest = [5, 7, 9, 11, 13, 15, 17, 19, 21];

    private static readonly int[] SentinelsStandingForAbsence = [23, 25, 27, 29, 31, 33, 35, 37, 39, 41, 43, 45, 47, 49];

    private static readonly int[] EmptyComparedByAMethod = [5, 7, 9, 11, 13, 15, 17, 19, 21, 23, 25, 27];

    private static readonly int[] EmptyHandedOn = [29, 31];

    private static readonly int[] Forgiven = [5, 7, 9, 11, 13, 15, 17];

    private static readonly int[] NotForgiven = [19, 21, 23, 25, 27];

    private static readonly int[] Options = [3, 7, 9, 11, 13, 15];

    private static readonly CSharpParseOptions ParseOptions = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);

    [Fact]
    public void The_rules_see_through_parentheses_casts_checked_and_patterns()
    {
        using var project = new GeneratedProject(Profile, Nullable);
        project.Write($"{Probes}/SentinelForms.cs", """
            namespace Shop.Probes;

            public static class SentinelForms
            {
                public static bool ParenthesisedEquals(Guid id) => id == (Guid.Empty);

                public static bool ParenthesisedDiffers(Guid id) => id != (System.Guid.Empty);

                public static bool Nested(Guid id) => ((Guid.Empty)) == id;

                public static bool Cast(Guid id) => id == (Guid)Guid.Empty;

                public static bool Checked(Guid id) => id != checked(Guid.Empty);

                public static bool Equal(Guid id) => id.Equals((Guid.Empty));

                public static bool Pattern(Guid? id) => id is { } given && given != (Guid.Empty);

                public static string Flag(bool flag) => flag ? "yes" : "";

                public static string Given(string? name) => name is null ? "none" : "";

                public static string NameOrEmpty(string? name) => name ?? (string.Empty);

                public static string NameOrQuotes(string? name) => name ?? ("");

                public static Guid CallerOrEmpty(Guid? caller) => caller ?? (Guid.Empty);

                public static string Nested(string? name) => name ?? ((""));

                public static string Cast(string? name) => name ?? (string)"";

                public static Guid Checked(Guid? caller) => caller ?? checked(Guid.Empty);

                public static string Interpolated(string? name) => name ?? $"";

                public static string Assigned(string? name) => name ??= "";

                public static string IsNull(string? name) => name is null ? "" : name;

                public static string IsNotNull(string? name) => name is not null ? name : string.Empty;

                public static string EqualsNull(string? name) => (name == null) ? (string.Empty) : name;

                public static Guid DiffersFromNull(Guid? caller) => caller != null ? caller.Value : Guid.Empty;

                public static string IsSomething(string? name) => name is { } given ? given : "";

                public static Guid Returned() => (Guid.Empty);
            }
            """);
        project.Write($"{Probes}/EqualsForms.cs", """
            namespace Shop.Probes;

            public static class EqualsForms
            {
                public static bool Receiver(Guid id) => Guid.Empty.Equals(id);

                public static bool ParenthesisedReceiver(Guid id) => (Guid.Empty).Equals(id);

                public static bool CastReceiver(Guid id) => ((Guid)Guid.Empty).Equals(id);

                public static bool ObjectEquals(Guid id) => object.Equals(Guid.Empty, id);

                public static bool BareEquals(Guid id) => Equals(id, Guid.Empty);

                public static bool Comparer(Guid id) => EqualityComparer<Guid>.Default.Equals(id, Guid.Empty);

                public static bool Compared(Guid id) => id.CompareTo(Guid.Empty) == 0;

                public static bool ComparedFrom(Guid id) => Guid.Empty.CompareTo(id) != 0;

                public static bool EmptyString(string name) => string.Empty.Equals(name);

                public static bool Quotes(string name) => "".Equals(name);

                public static bool StringEquals(string name) => string.Equals(name, string.Empty);

                public static bool Ordinal(string name) => string.Equals(name, string.Empty, StringComparison.Ordinal);

                public static string Written() => Guid.Empty.ToString();

                public static Guid Passed() => Guid.Parse(Guid.Empty.ToString()) == Guid.NewGuid() ? Find(Guid.Empty) : Find((Guid.Empty));
            }
            """);
        project.Write($"{Probes}/ForgivenForms.cs", """
            namespace Shop.Probes;

            public static class ForgivenForms
            {
                public static int Outside(string? text) => (text ?? null)!.Length;

                public static int Inside(string? text) => (text!).Length;

                public static int Cast(object? value) => ((string?)value)!.Length;

                public static int Checked(int? count) => checked(count!.Value + 1);

                public static bool Pattern(string? text) => text! is { Length: > 0 };

                public static string Default() => default!;

                public static string Null() => (null!);

                public static bool IsNot(string? text) => text is not null;

                public static bool Negated(bool flag) => !(flag);

                public static bool Differs(int left) => (left) != (3);

                public static string Text() => "!" + '!';

                public static bool NotPattern(object? value) => !(value is string { Length: > 0 });
            }
            """);
        project.Write($"{Probes}/OptionForms.cs", """
            namespace Shop.Probes;

            internal readonly record struct Option<T>(T? Value);

            internal static class OptionForms
            {
                public static object Cast(object value) => (Option<string>)value;

                public static bool Pattern(object value) => value is Option<string> { Value: not null };

                public static Type Open() => typeof(Option<>);

                public static bool Qualified(object value) => value is global::Shop.Probes.Option<int>;

                public static object Parenthesised() => (new Option<string>(null));

                public static string Named() => "Option<T>" + nameof(Options);
            }
            """);
        project.Build();

        var (_, output) = project.Test(ArchitectureTests);

        foreach (var line in SentinelsRefusedOrHonest)
        {
            output.ShouldNotContain($"{Probes}/SentinelForms.cs:{line}:", Case.Sensitive, output);
        }

        foreach (var line in SentinelsStandingForAbsence)
        {
            Occurrences(output, $"{Probes}/SentinelForms.cs:{line}:").ShouldBe(1, $"line {line} is one finding.\n{output}");
        }

        foreach (var line in EmptyComparedByAMethod)
        {
            output.ShouldNotContain($"{Probes}/EqualsForms.cs:{line}:", Case.Sensitive, output);
        }

        foreach (var line in EmptyHandedOn)
        {
            output.ShouldContain($"{Probes}/EqualsForms.cs:{line}:", customMessage: output);
        }

        foreach (var line in Forgiven)
        {
            Occurrences(output, $"{Probes}/ForgivenForms.cs:{line}:").ShouldBe(1, $"line {line} is one finding.\n{output}");
        }

        foreach (var line in NotForgiven)
        {
            output.ShouldNotContain($"{Probes}/ForgivenForms.cs:{line}:", Case.Sensitive, output);
        }

        foreach (var line in Options)
        {
            Occurrences(output, $"{Probes}/OptionForms.cs:{line}:").ShouldBe(1, $"line {line} is one finding.\n{output}");
        }

        output.ShouldNotContain($"{Probes}/OptionForms.cs:17:", Case.Sensitive, output);
    }

    /// <summary>ADR-0021 R3 for the forms above: nothing the generator writes under <c>src/</c> holds one, in any profile or matrix combination.</summary>
    [Fact]
    public void Nothing_the_generator_writes_under_src_answers_a_null_check_with_a_sentinel()
    {
        List<string> findings = [];
        foreach (var (name, profile, overrides) in ChoiceSets())
        {
            var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", profile, overrides);
            generated.Errors.ShouldBeEmpty();
            foreach (var file in generated.Files.Where(file => file.Path.StartsWith("src/", StringComparison.Ordinal)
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

    /// <summary>
    /// Found independently of the generated rule, and more widely: a <c>?:</c> whose condition mentions null and one of
    /// whose answers is a sentinel, a <c>??=</c> of one, and a <c>??</c> whose right side is one inside parentheses, a
    /// cast or <c>checked</c>.
    /// </summary>
    private static IEnumerable<string> Findings(string source)
    {
        foreach (var node in CSharpSyntaxTree.ParseText(source, ParseOptions).GetRoot().DescendantNodes())
        {
            var line = node.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
            var found = node switch
            {
                ConditionalExpressionSyntax conditional => MentionsNull(conditional.Condition) && (IsSentinel(conditional.WhenTrue) || IsSentinel(conditional.WhenFalse)),
                AssignmentExpressionSyntax assigned => assigned.IsKind(SyntaxKind.CoalesceAssignmentExpression) && IsSentinel(assigned.Right),
                BinaryExpressionSyntax coalesce => coalesce.IsKind(SyntaxKind.CoalesceExpression) && coalesce.Right is not (MemberAccessExpressionSyntax or LiteralExpressionSyntax) && IsSentinel(coalesce.Right),
                _ => false,
            };
            if (found)
            {
                yield return $"{line}: a sentinel answers a null check, {node}";
            }
        }
    }

    private static bool MentionsNull(ExpressionSyntax condition) =>
        condition.DescendantNodesAndSelf().Any(node => node.IsKind(SyntaxKind.NullLiteralExpression) || node is RecursivePatternSyntax);

    private static bool IsSentinel(ExpressionSyntax expression) =>
        expression.ToString().Replace("(", string.Empty, StringComparison.Ordinal).Replace(")", string.Empty, StringComparison.Ordinal).Replace("checked", string.Empty, StringComparison.Ordinal)
            is "Guid.Empty" or "System.Guid.Empty" or "string.Empty" or "String.Empty" or "\"\"" or "$\"\"" or "string\"\"" or "GuidGuid.Empty";

    private static int Occurrences(
        string text,
        string part) => text.Split(part).Length - 1;
}
