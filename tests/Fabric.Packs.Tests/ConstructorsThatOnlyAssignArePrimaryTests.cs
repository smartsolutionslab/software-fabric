using Fabric.Core.Generation;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Fabric.Packs.Tests;

/// <summary>
/// #937: a constructor whose body only assigns its parameters to members is a primary constructor, whose parameters
/// initialize the members (<c>private readonly TimeProvider time = time;</c>). The base's architecture rule
/// <c>ConstructorsThatOnlyAssignArePrimary</c> finds such a constructor and ships report-only for one minor release
/// (ADR-0021, #935). It leaves alone a constructor whose body holds anything besides member assignments from its
/// parameters (a guard such as <c>Ensure.That(...)</c>, a computed value), one that chains to <c>this(...)</c>, one of a
/// type with another constructor that does not chain to it, an empty one, and one that is not public: a primary
/// constructor is public, so it would open a type that a private or internal constructor keeps to its factory
/// (<c>SampleId.From</c>). A call to <c>base(...)</c> does not excuse one, since a primary constructor passes its
/// parameters to the base as well. Options and settings types take no constructor parameters at all: their properties
/// are <c>required</c> or have a default, are set with <c>init</c>, and are filled by an object initializer.
/// </summary>
public sealed class ConstructorsThatOnlyAssignArePrimaryTests
{
    private const string Rule = "ConstructorsThatOnlyAssignArePrimary";

    private const string ArchitectureTests = "tests/Architecture.Tests/Architecture.Tests.csproj";

    private const string Probes = "src/Modules/Billing/Billing.Domain/Probes";

    private static readonly string[] SourceFolders = ["src", "tests"];

    private static readonly CSharpParseOptions ParseOptions = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);

    [Fact]
    public void The_rule_is_report_only_until_the_next_minor_release()
    {
        var gate = Repository.Packs.Packs["base.core"].Gates
            .Where(gate => gate.File == $"templates/tests/{Rule}.cs.sbn")
            .ShouldHaveSingleItem();

        gate.Kind.ShouldBe(Core.Packs.GateKind.ArchitectureTest);
        gate.EnforcedFrom.ShouldBe("0.13.0");
    }

    /// <summary>
    /// ADR-0021 R3: what the generator writes meets the rule from its first release. Every source under <c>src/</c> and
    /// <c>tests/</c> of each profile, with a module added, is parsed independently of the generated rule.
    /// </summary>
    [Theory]
    [InlineData("lean-crud")]
    [InlineData("saas-standard-react")]
    [InlineData("saas-strict-react")]
    [InlineData("industrial-event-driven-mfe")]
    [InlineData("saas-services-vue")]
    [InlineData("saas-ai-react")]
    public void No_generated_constructor_only_assigns_its_parameters_to_members(string profile)
    {
        using var project = new GeneratedProject(profile);
        project.AddModule("billing");

        var findings = SourceFiles(project.ProjectDirectory)
            .SelectMany(path => Findings(
                path,
                File.ReadAllText(Path.Combine(project.ProjectDirectory, path))))
            .ToList();

        findings.ShouldBeEmpty($"{profile}, {findings.Count} constructors:{Environment.NewLine}{string.Join(Environment.NewLine, findings)}");
    }

    [Fact]
    public void A_generated_project_writes_the_rule()
    {
        using var project = new GeneratedProject("lean-crud");

        File.Exists(Path.Combine(project.ProjectDirectory, "tests", "Architecture.Tests", "Rules", $"{Rule}.cs")).ShouldBeTrue(Rule);
    }

    /// <summary>The generated rule itself finds nothing in what the generator writes: it neither fails nor reports.</summary>
    [Theory]
    [InlineData("lean-crud")]
    [InlineData("saas-standard-react")]
    public void A_generated_project_builds_and_meets_the_rule_without_a_report(string profile)
    {
        using var project = new GeneratedProject(profile);
        project.AddModule("billing");
        File.Exists(Path.Combine(project.ProjectDirectory, "tests", "Architecture.Tests", "Rules", $"{Rule}.cs")).ShouldBeTrue(Rule);
        project.Build();

        var (exitCode, output) = project.Test(ArchitectureTests);

        exitCode.ShouldBe(0, output);
        output.ShouldContain("failed: 0");
        output.ShouldNotContain($"Rule_holds(rule: \"{Rule}\")", customMessage: output);
    }

    [Fact]
    public void AGENTS_md_states_the_primary_constructor_and_no_longer_assigns_with_this()
    {
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", "lean-crud", []);
        generated.Errors.ShouldBeEmpty();
        var agents = generated.Files.Single(file => file.Path == "AGENTS.md").Content;

        agents.ShouldNotContain("this.gate = gate;");
        agents.ShouldContain("primary constructor");
        agents.ShouldContain("private readonly TimeProvider time = time;");
        agents.ShouldContain("Ensure.That");
        agents.ShouldContain("required");
        agents.ShouldContain("init");
        agents.ShouldContain(Rule);
    }

    /// <summary>
    /// Every type under <c>src/</c> named <c>*Options</c> or <c>*Settings</c> takes no constructor parameters (no positional
    /// record, no primary or classic constructor with parameters) and sets its properties with <c>init</c>, never
    /// <c>set</c>: it is filled by an object initializer. The rows choose the options whose templates write such a type.
    /// </summary>
    [Theory]
    [InlineData("saas-standard-react", "backend.email=smtp")]
    [InlineData("saas-services-vue", "backend.email=smtp")]
    [InlineData("lean-crud", "backend.email=smtp")]
    public void Options_and_settings_types_are_filled_by_object_initializers(
        string profile,
        string overrides)
    {
        using var project = new GeneratedProject(profile, overrides.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        var source = Path.Combine(project.ProjectDirectory, "src");

        List<string> findings = [];
        List<string> types = [];
        foreach (var path in Directory.EnumerateFiles(source, "*.cs", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var relative = $"src/{Path.GetRelativePath(source, path).Replace('\\', '/')}";
            var root = Parsed(File.ReadAllText(path));
            foreach (var type in root.DescendantNodes().OfType<TypeDeclarationSyntax>()
                .Where(type => type.Identifier.Text.EndsWith("Options", StringComparison.Ordinal)
                    || type.Identifier.Text.EndsWith("Settings", StringComparison.Ordinal)))
            {
                var line = type.Identifier.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                types.Add($"{relative}:{line}: {type.Identifier.Text}");
                if (type.ParameterList is { Parameters.Count: > 0 })
                {
                    findings.Add($"{relative}:{line}: {type.Identifier.Text} takes its values as constructor parameters");
                }

                if (type.Members.OfType<ConstructorDeclarationSyntax>().Any(constructor => constructor.ParameterList.Parameters.Count > 0))
                {
                    findings.Add($"{relative}:{line}: {type.Identifier.Text} declares a constructor with parameters");
                }

                findings.AddRange(type.Members.OfType<PropertyDeclarationSyntax>()
                    .Where(property => property.AccessorList?.Accessors.Any(accessor => accessor.IsKind(SyntaxKind.SetAccessorDeclaration)) == true)
                    .Select(property => $"{relative}:{line}: {type.Identifier.Text}.{property.Identifier.Text} has a set accessor, not init"));
            }
        }

        types.ShouldNotBeEmpty(profile);
        findings.ShouldBeEmpty($"{profile} {overrides}:{Environment.NewLine}{string.Join(Environment.NewLine, findings)}");
    }

    /// <summary>
    /// The finder of this test, which the generated rule must agree with: it names a constructor that only assigns and
    /// leaves every other shape alone.
    /// </summary>
    [Fact]
    public void The_finder_names_a_constructor_that_only_assigns_and_no_other_shape()
    {
        const string source = """
            public sealed class Assigning
            {
                private readonly int count;

                public Assigning(int count)
                {
                    this.count = count;
                }
            }

            public sealed class Guarded
            {
                private readonly string name;

                public Guarded(string name)
                {
                    Ensure.That(name).IsNotNullOrWhiteSpace();
                    this.name = name;
                }
            }

            public sealed class Primary(int count)
            {
                private readonly int count = count;
            }

            public sealed class Derived : Base
            {
                public Derived(int count, string name)
                    : base(name)
                {
                    Count = count;
                }

                public int Count { get; }
            }

            public sealed class Overloads
            {
                public Overloads(int count)
                {
                    Count = count;
                }

                public Overloads(string name)
                {
                    Name = name;
                }

                public int Count { get; }

                public string Name { get; } = "";
            }

            public sealed class Private
            {
                private Private(int count)
                {
                    Count = count;
                }

                public int Count { get; }

                public static Private From(int count) => new(count);
            }
            """;

        Findings("Probe.cs", source).ShouldBe(["Probe.cs:5: Assigning", "Probe.cs:29: Derived"]);
    }

    /// <summary>
    /// The gate is tested by breaking its rule in a generated project: the probes that only assign are reported, as a
    /// skipped test until 0.13.0, and fail the run once <c>fabric.yaml</c> records that release; the shapes the rule
    /// leaves alone are never named.
    /// </summary>
    [Fact]
    public void The_rule_reports_a_constructor_that_only_assigns_and_fails_on_it_from_the_release_that_enforces_it()
    {
        using var project = new GeneratedProject("lean-crud");
        project.AddModule("billing");
        project.Write($"{Probes}/ProbeAssigning.cs", """
            namespace Shop.Modules.Billing.Domain.Probes;

            public sealed class ProbeAssigning
            {
                private readonly int count;

                public ProbeAssigning(int count)
                {
                    this.count = count;
                }

                public int Twice() => count * 2;
            }

            """);
        project.Write($"{Probes}/ProbeBase.cs", """
            namespace Shop.Modules.Billing.Domain.Probes;

            public abstract class ProbeBase(string name)
            {
                public string Name { get; } = name;
            }

            """);
        project.Write($"{Probes}/ProbeDerived.cs", """
            namespace Shop.Modules.Billing.Domain.Probes;

            public sealed class ProbeDerived : ProbeBase
            {
                public ProbeDerived(
                    string name,
                    int count)
                    : base(name)
                {
                    Count = count;
                }

                public int Count { get; }
            }

            """);
        project.Write($"{Probes}/ProbeGuarded.cs", """
            using Shop.Kernel;

            namespace Shop.Modules.Billing.Domain.Probes;

            public sealed class ProbeGuarded
            {
                private readonly string name;

                public ProbeGuarded(string name)
                {
                    Ensure.That(name).IsNotNullOrWhiteSpace();
                    this.name = name;
                }

                public string Shouted() => name.ToUpperInvariant();
            }

            """);
        project.Write($"{Probes}/ProbeComputing.cs", """
            namespace Shop.Modules.Billing.Domain.Probes;

            public sealed class ProbeComputing
            {
                public ProbeComputing(int count)
                {
                    Total = count * 2;
                }

                public int Total { get; }
            }

            """);
        project.Write($"{Probes}/ProbeOverloads.cs", """
            namespace Shop.Modules.Billing.Domain.Probes;

            public sealed class ProbeOverloads
            {
                public ProbeOverloads(int count)
                {
                    Count = count;
                }

                public ProbeOverloads(string name)
                {
                    Name = name;
                }

                public int Count { get; }

                public string Name { get; } = string.Empty;
            }

            """);
        project.Write($"{Probes}/ProbePrivate.cs", """
            namespace Shop.Modules.Billing.Domain.Probes;

            public sealed class ProbePrivate
            {
                private ProbePrivate(int count) => Count = count;

                public int Count { get; }

                public static ProbePrivate From(int count) => new(count);
            }

            """);
        project.Build();

        var (exitCode, output) = project.Test(ArchitectureTests);

        exitCode.ShouldBe(0, output);
        output.ShouldContain($"skipped Shop.Architecture.Tests.ArchitectureRulesTests.Rule_holds(rule: \"{Rule}\")", customMessage: output);
        output.ShouldContain("Report-only until fabric 0.13.0", customMessage: output);
        string[] findings =
        [
            $"{Probes}/ProbeAssigning.cs:7: ProbeAssigning",
            $"{Probes}/ProbeDerived.cs:5: ProbeDerived",
        ];
        foreach (var finding in findings)
        {
            output.ShouldContain(finding, customMessage: output);
        }

        output.ShouldNotContain("ProbeBase.cs", customMessage: output);
        output.ShouldNotContain("ProbeGuarded.cs", customMessage: output);
        output.ShouldNotContain("ProbeComputing.cs", customMessage: output);
        output.ShouldNotContain("ProbeOverloads.cs", customMessage: output);
        output.ShouldNotContain("ProbePrivate.cs", customMessage: output);

        RecordGenerator(project, "generator: 0.13.0");
        var (enforcedExitCode, enforced) = project.Test(ArchitectureTests);

        enforcedExitCode.ShouldNotBe(0, enforced);
        enforced.ShouldContain($"failed Shop.Architecture.Tests.ArchitectureRulesTests.Rule_holds(rule: \"{Rule}\")", customMessage: enforced);
        enforced.ShouldContain(findings[0], customMessage: enforced);
    }

    /// <summary>The constructors of a source that only assign their parameters to members, each as <c>path:line: Type</c>.</summary>
    private static IEnumerable<string> Findings(
        string path,
        string source)
    {
        var root = Parsed(source);
        foreach (var constructor in root.DescendantNodes().OfType<ConstructorDeclarationSyntax>())
        {
            if (!OnlyAssigns(constructor)) continue;

            var line = constructor.Identifier.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
            yield return $"{path}:{line}: {constructor.Identifier.Text}";
        }
    }

    private static SyntaxNode Parsed(string source) => CSharpSyntaxTree.ParseText(source, ParseOptions).GetRoot();

    private static bool OnlyAssigns(ConstructorDeclarationSyntax constructor)
    {
        if (constructor.Modifiers.Any(SyntaxKind.StaticKeyword)) return false;

        if (!constructor.Modifiers.Any(SyntaxKind.PublicKeyword)) return false;

        if (constructor.Initializer is { RawKind: (int)SyntaxKind.ThisConstructorInitializer }) return false;

        if (constructor.Parent is not TypeDeclarationSyntax type) return false;

        var others = type.Members.OfType<ConstructorDeclarationSyntax>()
            .Where(other => other != constructor && !other.Modifiers.Any(SyntaxKind.StaticKeyword));
        if (others.Any(other => other.Initializer is not { RawKind: (int)SyntaxKind.ThisConstructorInitializer })) return false;

        var parameters = constructor.ParameterList.Parameters.Select(parameter => parameter.Identifier.Text).ToHashSet(StringComparer.Ordinal);
        List<ExpressionSyntax> expressions = constructor switch
        {
            { Body: { } body } when body.Statements.All(statement => statement is ExpressionStatementSyntax) =>
                body.Statements.Cast<ExpressionStatementSyntax>().Select(statement => statement.Expression).ToList(),
            { Body: not null } => [],
            { ExpressionBody: { } arrow } => [arrow.Expression],
            _ => [],
        };

        return expressions.Count > 0 && expressions.All(expression => IsMemberAssignment(expression, parameters));
    }

    private static bool IsMemberAssignment(
        ExpressionSyntax expression,
        HashSet<string> parameters)
    {
        if (expression is not AssignmentExpressionSyntax { RawKind: (int)SyntaxKind.SimpleAssignmentExpression } assignment) return false;

        if (assignment.Right is not IdentifierNameSyntax value || !parameters.Contains(value.Identifier.Text)) return false;

        return assignment.Left switch
        {
            MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax } => true,
            IdentifierNameSyntax member => !parameters.Contains(member.Identifier.Text),
            _ => false,
        };
    }

    private static IEnumerable<string> SourceFiles(string root) =>
        SourceFolders
            .SelectMany(folder => Directory.EnumerateFiles(
                Path.Combine(root, folder),
                "*.cs",
                SearchOption.AllDirectories))
            .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/'))
            .Where(path => !path.Contains("/bin/", StringComparison.Ordinal)
                && !path.Contains("/obj/", StringComparison.Ordinal)
                && !path.Contains("/Migrations/", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal);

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
