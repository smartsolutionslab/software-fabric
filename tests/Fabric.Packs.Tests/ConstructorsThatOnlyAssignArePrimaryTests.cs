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
/// (<c>SampleIdentifier.From</c>). One of a type that derives from a class is left alone too (owner, #1024): an initializer
/// runs before the base constructor and a body assignment after it, so if the base constructor calls an override that
/// reads the member, the conversion would show it the value where it now sees the default. An interface in the base list does not count. Options and settings types take no constructor parameters at all: their properties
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

        var findings = Findings(SourceFiles(project.ProjectDirectory)
            .Select(path => (path, ProjectOf(project.ProjectDirectory, path), File.ReadAllText(Path.Combine(project.ProjectDirectory, path)))))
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
                    .Select(property => $"{relative}:{line}: {type.Identifier.Text}.{property.Identifier.ValueText} has a set accessor, not init"));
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

            public sealed class Inherited : Settable
            {
                public Inherited(int count)
                {
                    Count = count;
                }
            }

            public sealed class Static
            {
                private static int last;

                public Static(int count)
                {
                    last = count;
                }
            }

            public sealed class CustomSetter
            {
                private int count;

                public CustomSetter(int count)
                {
                    Count = count;
                }

                public int Count { get => count; set => count = value; }
            }

            public sealed partial class Parts
            {
                public Parts(int count)
                {
                    Count = count;
                }

                public int Count { get; }
            }

            public sealed partial class Parts
            {
                public Parts(string name)
                {
                    Name = name;
                }

                public string Name { get; } = "";
            }

            public abstract class Counter
            {
                public Counter(int count)
                {
                    Count = count;
                }

                public abstract int Count { get; set; }
            }

            public sealed class CallingBase : Base
            {
                private readonly Counter counter;

                public CallingBase(Counter counter)
                    : base(counter.Next())
                {
                    this.counter = counter;
                }
            }

            public sealed class ParenthesizedBase : Base
            {
                private readonly Counter counter;

                public ParenthesizedBase(Counter @counter)
                    : base((@counter).Next())
                {
                    this.counter = @counter;
                }
            }

            public sealed class IndexedBase : Base
            {
                public IndexedBase(Counter counter)
                    : base(counter[0])
                {
                    Counter = counter;
                }

                public Counter Counter { get; }
            }

            public class Overridable
            {
                public Overridable(int value)
                {
                    Value = value;
                }

                public virtual int Value { get; set; }
            }

            public sealed record Snapshot
            {
                public Snapshot(Snapshot source)
                {
                    Source = source;
                }

                public Snapshot? Source { get; }
            }

            public sealed record Aliased
            {
                public Aliased(Self source)
                {
                    Source = source;
                }

                public Self? Source { get; }
            }

            public sealed partial class @Escaped
            {
                public Escaped(int count)
                {
                    Count = count;
                }

                public int Count { get; }
            }

            public sealed partial class Escaped
            {
                public Escaped(string name)
                {
                    Name = name;
                }

                public string Name { get; } = "";
            }

            public sealed class MutatingBase : Base
            {
                public MutatingBase(int count)
                    : base(count++)
                {
                    Count = count;
                }

                public int Count { get; }
            }

            public sealed record Pair
            {
                public Pair(int x, int y)
                {
                    X = x;
                    Y = y;
                }

                public int X { get; }

                public int Y { get; }
            }

            public class IBase
            {
            }

            public sealed class FromIBase : IBase
            {
                private readonly int count;

                public FromIBase(int count)
                {
                    this.count = count;
                }
            }

            public interface ICounted
            {
            }

            public sealed class Implementing : ICounted
            {
                private readonly int count;

                public Implementing(int count)
                {
                    this.count = count;
                }
            }

            public sealed class Qualified : Contracts.ICounted
            {
                private readonly int count;

                public Qualified(int count)
                {
                    this.count = count;
                }
            }

            public sealed class ReadFailure : IOException
            {
                public ReadFailure(string path)
                {
                    Path = path;
                }

                public string Path { get; }
            }
            """;

        Findings([("Probe.cs", "Main", source)]).ShouldBe(["Probe.cs:5: Assigning", $"Probe.cs:{ImplementingLine(source)}: Implementing"]);
    }

    /// <summary>
    /// Only the parts of one partial type count as its other constructors: a type of the same name in another project,
    /// or a file-local type of the same name in another file, is a different type, and each is named.
    /// </summary>
    [Fact]
    public void The_finder_names_same_named_types_of_two_projects_or_two_files_each()
    {
        const string twin = """
            namespace Example;

            public sealed class Twin
            {
                public Twin(int count)
                {
                    Count = count;
                }

                public int Count { get; }
            }

            file sealed class Local
            {
                public Local(int count)
                {
                    Count = count;
                }

                public int Count { get; }
            }
            """;

        const string aliased = """
            using IShadow = External.Parent;

            public sealed class Shadowed : IShadow
            {
                private readonly int count;

                public Shadowed(int count)
                {
                    this.count = count;
                }
            }
            """;
        const string shadow = """
            namespace Contracts;

            public interface IShadow
            {
            }
            """;

        Findings([("Aliased.cs", "Main", aliased), ("Shadow.cs", "Main", shadow)]).ShouldBeEmpty();

        var again = twin.Replace("class Twin", "class Twin2", StringComparison.Ordinal)
            .Replace("public Twin(", "public Twin2(", StringComparison.Ordinal);

        Findings([("Main/Twin.cs", "Main", twin), ("Other/Twin.cs", "Other", twin), ("Main/Again.cs", "Main", again)])
            .ShouldBe(
            [
                "Main/Twin.cs:5: Twin",
                "Main/Twin.cs:15: Local",
                "Other/Twin.cs:5: Twin",
                "Other/Twin.cs:15: Local",
                "Main/Again.cs:5: Twin2",
                "Main/Again.cs:15: Local",
            ]);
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
        project.Write($"{Probes}/ProbeMutatingBase.cs", """
            namespace Shop.Modules.Billing.Domain.Probes;

            public sealed class ProbeMutatingBase : ProbeBase
            {
                public ProbeMutatingBase(
                    string name,
                    int count)
                    : base(name + count++)
                {
                    Count = count;
                }

                public int Count { get; }
            }

            """);
        project.Write($"{Probes}/ProbeCounter.cs", """
            namespace Shop.Modules.Billing.Domain.Probes;

            public struct ProbeCounter
            {
                public int Value { get; private set; }

                public string Next()
                {
                    Value++;
                    return Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
                }
            }

            """);
        project.Write($"{Probes}/ProbeCallingBase.cs", """
            namespace Shop.Modules.Billing.Domain.Probes;

            public sealed class ProbeCallingBase : ProbeBase
            {
                public ProbeCallingBase(ProbeCounter counter)
                    : base(counter.Next())
                {
                    Counter = counter;
                }

                public ProbeCounter Counter { get; }
            }

            """);
        project.Write($"{Probes}/ProbeGeneratedPart.cs", """
            namespace Shop.Modules.Billing.Domain.Probes;

            public sealed partial class ProbeGeneratedPart
            {
                public ProbeGeneratedPart(int count)
                {
                    Count = count;
                }

                public int Count { get; }
            }

            """);
        project.Write($"{Probes}/Migrations/ProbeGeneratedPart.Tool.cs", """
            namespace Shop.Modules.Billing.Domain.Probes;

            public sealed partial class ProbeGeneratedPart
            {
                public ProbeGeneratedPart()
                {
                }
            }

            """);
        project.Write($"{Probes}/ProbeSettable.cs", """
            namespace Shop.Modules.Billing.Domain.Probes;

            public abstract class ProbeSettable
            {
                public int Count { get; protected set; }
            }

            """);
        project.Write($"{Probes}/ProbeInherited.cs", """
            namespace Shop.Modules.Billing.Domain.Probes;

            public sealed class ProbeInherited : ProbeSettable
            {
                public ProbeInherited(int count)
                {
                    Count = count;
                }
            }

            """);
        project.Write($"{Probes}/ProbeStatic.cs", """
            namespace Shop.Modules.Billing.Domain.Probes;

            public sealed class ProbeStatic
            {
                private static int last;

                public ProbeStatic(int count)
                {
                    last = count;
                }

                public static int Last => last;
            }

            """);
        project.Write($"{Probes}/ProbeCustomSetter.cs", """
            namespace Shop.Modules.Billing.Domain.Probes;

            public sealed class ProbeCustomSetter
            {
                private int count;

                public ProbeCustomSetter(int count)
                {
                    Count = count;
                }

                public int Count
                {
                    get => count;
                    set => count = Math.Max(0, value);
                }
            }

            """);
        project.Write($"{Probes}/ProbeParts.cs", """
            namespace Shop.Modules.Billing.Domain.Probes;

            public sealed partial class ProbeParts
            {
                public ProbeParts(int count)
                {
                    Count = count;
                }

                public int Count { get; }
            }

            """);
        project.Write($"{Probes}/ProbeParts.Named.cs", """
            namespace Shop.Modules.Billing.Domain.Probes;

            public sealed partial class ProbeParts
            {
                public ProbeParts(string name)
                {
                    Name = name;
                }

                public string Name { get; } = string.Empty;
            }

            """);
        project.Build();

        RecordGenerator(project, "generator: 0.12.0");
        var (exitCode, output) = project.Test(ArchitectureTests);

        exitCode.ShouldBe(0, output);
        output.ShouldContain($"skipped Shop.Architecture.Tests.ArchitectureRulesTests.Rule_holds(rule: \"{Rule}\")", customMessage: output);
        output.ShouldContain("Report-only until fabric 0.13.0", customMessage: output);
        string[] findings =
        [
            $"{Probes}/ProbeAssigning.cs:7: ProbeAssigning",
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
        output.ShouldNotContain("ProbeDerived.cs", customMessage: output);
        output.ShouldNotContain("ProbeGeneratedPart", customMessage: output);
        output.ShouldNotContain("ProbeMutatingBase.cs", customMessage: output);
        output.ShouldNotContain("ProbeCallingBase.cs", customMessage: output);
        output.ShouldNotContain("ProbeSettable.cs", customMessage: output);
        output.ShouldNotContain("ProbeInherited.cs", customMessage: output);
        output.ShouldNotContain("ProbeStatic.cs", customMessage: output);
        output.ShouldNotContain("ProbeCustomSetter.cs", customMessage: output);
        output.ShouldNotContain("ProbeParts", customMessage: output);

        RecordGenerator(project, "generator: 0.13.0");
        var (enforcedExitCode, enforced) = project.Test(ArchitectureTests);

        enforcedExitCode.ShouldNotBe(0, enforced);
        enforced.ShouldContain($"failed Shop.Architecture.Tests.ArchitectureRulesTests.Rule_holds(rule: \"{Rule}\")", customMessage: enforced);
        enforced.ShouldContain(findings[0], customMessage: enforced);
    }

    /// <summary>
    /// The constructors of the sources that only assign their parameters to members, each as <c>path:line: Type</c>.
    /// Every part of a partial type, in any of the sources, counts.
    /// </summary>
    private static IEnumerable<string> Findings(IEnumerable<(string Path, string Project, string Source)> sources)
    {
        var roots = sources.Select(source => (source.Path, source.Project, Root: Parsed(source.Source))).ToList();
        var parts = roots
            .SelectMany(root => root.Root.DescendantNodes().OfType<TypeDeclarationSyntax>()
                .Select(type => (Key: Key(root.Project, root.Path, type), Type: type)))
            .ToLookup(part => part.Key, part => part.Type, StringComparer.Ordinal);
        var interfaces = Interfaces(roots.Select(root => root.Root));
        foreach (var (path, project, root) in roots)
        {
            foreach (var constructor in root.DescendantNodes().OfType<ConstructorDeclarationSyntax>())
            {
                if (constructor.Parent is not TypeDeclarationSyntax type) continue;

                if (!OnlyAssigns(constructor, [.. parts[Key(project, path, type)]], interfaces)) continue;

                var line = constructor.Identifier.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                yield return $"{path}:{line}: {constructor.Identifier.Text}";
            }
        }
    }

    private static int ImplementingLine(string source) =>
        source.Split('\n').ToList().FindIndex(line => line.Contains("public Implementing(", StringComparison.Ordinal)) + 1;

    private static SyntaxNode Parsed(string source) => CSharpSyntaxTree.ParseText(source, ParseOptions).GetRoot();

    /// <summary>The directory of the nearest project file above a source, relative to the root.</summary>
    private static string ProjectOf(
        string root,
        string path)
    {
        var directory = Path.GetDirectoryName(path);
        while (!string.IsNullOrEmpty(directory) && !Directory.EnumerateFiles(Path.Combine(root, directory), "*.csproj").Any())
        {
            directory = Path.GetDirectoryName(directory);
        }

        return directory?.Replace('\\', '/') ?? string.Empty;
    }

    private static string Key(
        string project,
        string path,
        TypeDeclarationSyntax type) =>
        type.AncestorsAndSelf().OfType<TypeDeclarationSyntax>().Any(part => part.Modifiers.Any(SyntaxKind.FileKeyword))
            ? $"{project}|{path}|{FullName(type)}"
            : $"{project}|{FullName(type)}";

    private static string FullName(TypeDeclarationSyntax type) =>
        string.Join('.', type.AncestorsAndSelf()
            .Select(node => node switch
            {
                BaseNamespaceDeclarationSyntax space => string.Join('.', space.Name.DescendantNodesAndSelf()
                    .OfType<IdentifierNameSyntax>()
                    .Select(identifier => identifier.Identifier.ValueText)),
                TypeDeclarationSyntax part =>
                    $"{part.Identifier.ValueText}`{part.TypeParameterList?.Parameters.Count ?? 0}",
                _ => null,
            })
            .OfType<string>()
            .Reverse());

    private static bool OnlyAssigns(
        ConstructorDeclarationSyntax constructor,
        IReadOnlyList<TypeDeclarationSyntax> parts,
        Dictionary<string, bool> interfaces)
    {
        if (constructor.Modifiers.Any(SyntaxKind.StaticKeyword)) return false;

        if (!constructor.Modifiers.Any(SyntaxKind.PublicKeyword)) return false;

        if (constructor.Initializer is { RawKind: (int)SyntaxKind.ThisConstructorInitializer }) return false;

        if (constructor.Parent is RecordDeclarationSyntax) return false;

        if (parts.Any(part => DerivesFromAClass(part, interfaces))) return false;

        var others = parts.SelectMany(part => part.Members.OfType<ConstructorDeclarationSyntax>())
            .Where(other => other != constructor && !other.Modifiers.Any(SyntaxKind.StaticKeyword));
        if (others.Any(other => other.Initializer is not { RawKind: (int)SyntaxKind.ThisConstructorInitializer })) return false;

        var parameters = constructor.ParameterList.Parameters.Select(parameter => parameter.Identifier.ValueText).ToHashSet(StringComparer.Ordinal);
        var members = Initializable(parts);
        List<ExpressionSyntax> expressions = constructor switch
        {
            { Body: { } body } when body.Statements.All(statement => statement is ExpressionStatementSyntax) =>
                body.Statements.Cast<ExpressionStatementSyntax>().Select(statement => statement.Expression).ToList(),
            { Body: not null } => [],
            { ExpressionBody: { } arrow } => [arrow.Expression],
            _ => [],
        };

        return expressions.Count > 0 && expressions.All(expression => IsMemberAssignment(expression, parameters, members));
    }

    /// <summary>
    /// Whether the type derives from a class: the first type of its base list is not an interface. A member
    /// initializer runs before the base constructor, an assignment in the body after it, so the conversion would show
    /// the base constructor, and an override it calls, the value where it now sees the default.
    /// </summary>
    private static bool DerivesFromAClass(
        TypeDeclarationSyntax type,
        Dictionary<string, bool> interfaces)
    {
        if (type is StructDeclarationSyntax || type.BaseList?.Types.FirstOrDefault() is not { } first) return false;

        return first.Type is not SimpleNameSyntax simple || !IsInterface(simple.Identifier.ValueText, interfaces);
    }

    /// <summary>
    /// Each type name the sources declare, with whether every declaration of it is an interface. A base-list type
    /// counts as an interface only where it is written as a bare name, no file makes that name an alias, and every
    /// declaration of it is an interface. Anything else (a type declared elsewhere, such as a framework's
    /// <c>IOException</c>, a qualified name, an alias, a name declared both ways) counts as a class, whose derived
    /// constructors the rule leaves alone.
    /// </summary>
    private static Dictionary<string, bool> Interfaces(IEnumerable<SyntaxNode> roots)
    {
        var nodes = roots.SelectMany(root => root.DescendantNodes()).ToList();
        var interfaces = nodes.OfType<BaseTypeDeclarationSyntax>()
            .GroupBy(type => type.Identifier.ValueText, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => group.All(type => type is InterfaceDeclarationSyntax),
                StringComparer.Ordinal);
        var aliases = nodes.OfType<UsingDirectiveSyntax>()
            .Select(directive => directive.Alias)
            .OfType<NameEqualsSyntax>();
        foreach (var alias in aliases)
        {
            interfaces[alias.Name.Identifier.ValueText] = false;
        }

        return interfaces;
    }

    /// <summary>Whether a base-list type of that name is an interface.</summary>
    private static bool IsInterface(
        string name,
        Dictionary<string, bool> interfaces) =>
        interfaces.TryGetValue(name, out var declared) && declared;

    private static HashSet<string> Initializable(IEnumerable<TypeDeclarationSyntax> parts)
    {
        var members = parts.SelectMany(part => part.Members).ToList();
        var fields = members.OfType<FieldDeclarationSyntax>()
            .Where(field => !field.Modifiers.Any(SyntaxKind.StaticKeyword) && !field.Modifiers.Any(SyntaxKind.ConstKeyword))
            .SelectMany(field => field.Declaration.Variables)
            .Select(variable => variable.Identifier.ValueText);
        var properties = members.OfType<PropertyDeclarationSyntax>()
            .Where(property => !property.Modifiers.Any(SyntaxKind.StaticKeyword)
                && !property.Modifiers.Any(SyntaxKind.AbstractKeyword)
                && !property.Modifiers.Any(SyntaxKind.VirtualKeyword)
                && !property.Modifiers.Any(SyntaxKind.OverrideKeyword)
                && !property.Modifiers.Any(SyntaxKind.PartialKeyword)
                && !property.Modifiers.Any(SyntaxKind.ExternKeyword)
                && property.AccessorList is { } accessors
                && accessors.Accessors.All(accessor => accessor is { Body: null, ExpressionBody: null }))
            .Select(property => property.Identifier.ValueText);
        return fields.Concat(properties).ToHashSet(StringComparer.Ordinal);
    }

    private static bool IsMemberAssignment(
        ExpressionSyntax expression,
        HashSet<string> parameters,
        HashSet<string> members)
    {
        if (expression is not AssignmentExpressionSyntax { RawKind: (int)SyntaxKind.SimpleAssignmentExpression } assignment) return false;

        if (assignment.Right is not IdentifierNameSyntax value || !parameters.Contains(value.Identifier.ValueText)) return false;

        var member = assignment.Left switch
        {
            MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax, Name: IdentifierNameSyntax name } => name.Identifier.ValueText,
            IdentifierNameSyntax name when !parameters.Contains(name.Identifier.ValueText) => name.Identifier.ValueText,
            _ => null,
        };
        return member is not null && members.Contains(member);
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
