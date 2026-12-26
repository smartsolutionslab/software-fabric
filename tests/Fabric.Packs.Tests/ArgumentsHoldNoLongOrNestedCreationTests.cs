using System.Reflection;
using Fabric.Core.Generation;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Fabric.Packs.Tests;

/// <summary>
/// #939: an argument is a name or a short expression. The base's architecture rule
/// <c>ArgumentsHoldNoLongOrNestedCreation</c> names an argument that is an object creation of more than three lines or
/// that holds another creation, report-only until fabric 0.13.0 (ADR-0021). It reads <c>src/</c> and <c>tests/</c>, and
/// what the generator writes there meets it. The shapes are checked by running the generated rule's own source over
/// probe sources, without building a project.
/// </summary>
public sealed class ArgumentsHoldNoLongOrNestedCreationTests
{
    private const string Rule = "ArgumentsHoldNoLongOrNestedCreation";

    private const string ArchitectureTests = "tests/Architecture.Tests/Architecture.Tests.csproj";

    private const string Probes = "src/Modules/Billing/Billing.Domain/Probes";

    private const string TestProbes = "tests/Modules/Billing.Tests/Probes";

    private const string ProbeFile = "src/Probe.cs";

    private static readonly string[] SourceFolders = ["src", "tests"];

    private static readonly string[] SampleTestsWithACommand = ["CreateSampleTests.cs", "GetSampleTests.cs", "ListSamplesTests.cs"];

    /// <summary>What the rule needs of its project besides its own files: the sources to read, a scope and a guard.</summary>
    private const string Surroundings = """
        global using System;
        global using System.Collections.Generic;
        global using System.IO;
        global using System.Linq;
        global using Shop.Kernel;

        namespace Shop.Kernel
        {
            public static class Ensure
            {
                public static Subject That(object? value) => new(value);

                public sealed record Subject(object? Value)
                {
                    public void IsNotNull() => _ = Value ?? throw new ArgumentException("null");
                }
            }
        }

        namespace Shop.Architecture.Tests
        {
            public sealed class ArchitectureModel;

            public sealed class RuleScope
            {
                public static RuleScope Undeclared { get; } = new();

                public static RuleScope Of<T>(string what, IEnumerable<T> searched) => new();
            }

            public static class Sources
            {
                public static IReadOnlyList<Microsoft.CodeAnalysis.SyntaxTree> All { get; set; } = [];
            }
        }
        """;

    private static readonly CSharpParseOptions ParseOptions = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);

    private static readonly Lazy<Func<IReadOnlyList<(string Path, string Source)>, IReadOnlyList<string>>> LeanRule = new(() =>
    {
        using var project = new GeneratedProject("lean-crud");
        return RuleOf(project);
    });

    [Fact]
    public void The_rule_is_report_only_until_the_next_minor_release()
    {
        var gate = Repository.Packs.Packs["base.core"].Gates
            .Where(gate => gate.File == $"templates/tests/{Rule}.cs.sbn")
            .ShouldHaveSingleItem();

        gate.Kind.ShouldBe(Core.Packs.GateKind.ArchitectureTest);
        gate.EnforcedFrom.ShouldBe("0.13.0");
    }

    [Fact]
    public void AGENTS_md_states_the_rule_and_raises_an_event_from_a_named_local()
    {
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", "industrial-event-driven-mfe", []);
        generated.Errors.ShouldBeEmpty();
        var agents = generated.Files.Single(file => file.Path == "AGENTS.md").Content;

        agents.ShouldContain(Rule);
        agents.ShouldContain("Raise(paid)");
        agents.ShouldNotContain("Raise(new ");
    }

    /// <summary>The rule's text is every project's: it names no factory or method that only some of the choices write.</summary>
    [Fact]
    public void A_project_without_result_wrappers_or_aggregates_reads_of_neither_in_its_rules_and_the_base_adr()
    {
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", "lean-crud", ["backend.result-style=union"]);
        generated.Errors.ShouldBeEmpty();
        var texts = generated.Files
            .Where(file => file.Path == "AGENTS.md" || (file.Path.StartsWith("docs/adr/fabric/", StringComparison.Ordinal) && file.Content.Contains(Rule, StringComparison.Ordinal)))
            .ToList();

        texts.Count.ShouldBe(2);
        foreach (var text in texts)
        {
            foreach (var absent in new[] { "Success(", "Failure(", "`Success`", "`Failure`", "Raise(", "`Raise`" })
            {
                text.Content.ShouldNotContain(absent, Case.Sensitive, $"{text.Path} shows {absent}, which the project does not have.");
            }
        }
    }

    /// <summary>Each argument the rule names, as a statement or expression, with the reasons it gives.</summary>
    [Theory]
    [InlineData("Raise(new Paid(\n    number,\n    amount,\n    paidAt));", "is a creation of 4 lines")]
    [InlineData("Success(new Paid(\n    number,\n    amount,\n    paidAt));", "is a creation of 4 lines")]
    [InlineData("Failure(new Refused(\n    number,\n    amount,\n    paidAt));", "is a creation of 4 lines")]
    [InlineData("Send(new Mail\n{\n    To = to,\n});", "is a creation of 4 lines")]
    [InlineData("Send(new(\n    First(),\n    second,\n    third));", "is a creation of 4 lines")]
    [InlineData("Send(new(\n    first,\n    second,\n    third,\n    fourth));", "is a creation of 5 lines")]
    [InlineData("Send(new(first)\n{\n    To = to,\n});", "is a creation of 4 lines")]
    [InlineData("Send(new\n{\n    first,\n});", "is a creation of 4 lines")]
    [InlineData("Send(new[]\n{\n    first,\n});", "is a creation of 4 lines")]
    [InlineData("Send(new int[]\n{\n    first,\n});", "is a creation of 4 lines")]
    [InlineData("Send((Message)new Mail(\n    first,\n    second,\n    third)!);", "is a creation of 4 lines")]
    [InlineData("Send(message: new Mail(\n    first,\n    second,\n    third));", "is a creation of 4 lines")]
    [InlineData("Send(new Mail(new Address(to)));", "holds another creation")]
    [InlineData("Send(new Mail(new(to)));", "holds another creation")]
    [InlineData("Send(new(new Address(to)));", "holds another creation")]
    [InlineData("Send(new Mail(new[] { to }));", "holds another creation")]
    [InlineData("Send(new Mail(new { to }));", "holds another creation")]
    [InlineData("Send(new Mail { To = new Address(to) });", "holds another creation")]
    [InlineData("Send(new Mail(Address.Of(new Domain(to))));", "holds another creation")]
    [InlineData("Send(new { to = new { name } });", "holds another creation")]
    [InlineData("Send(new[] { new Address(to) });", "holds another creation")]
    [InlineData("Send([new Address(to)]);", "holds another creation")]
    [InlineData("Send([.. others, new(to)]);", "holds another creation")]
    [InlineData("book[new Key(new Name(to))] = 1;", "holds another creation")]
    [InlineData("Send(new Mail(\n    new Address(to),\n    subject,\n    body));", "is a creation of 4 lines and holds another creation")]
    public void The_rule_names_an_argument_that_is_a_long_creation_or_holds_another(
        string statement,
        string reason)
    {
        var finding = LeanRule.Value([(ProbeFile, InMethod(statement))]).ShouldHaveSingleItem();

        finding.ShouldStartWith($"{ProbeFile}:5: the argument {reason}.");
    }

    [Fact]
    public void The_rule_reads_the_statements_of_a_lambda_s_block_like_any_other() =>
        LeanRule.Value([(ProbeFile, InMethod("Map(() =>\n{\n    Send(new Mail(new Address(to)));\n});"))])
            .ShouldHaveSingleItem()
            .ShouldStartWith($"{ProbeFile}:7: the argument holds another creation.");

    [Theory]
    [InlineData("var paid = new Paid(\n    number,\n    amount,\n    paidAt,\n    new Name(to));")]
    [InlineData("return new Mail\n{\n    To = new Address(to),\n    Subject = subject,\n};")]
    [InlineData("Raise(new Paid(number, amount));")]
    [InlineData("Send(new Mail(\n    First(),\n    second));")]
    [InlineData("Send(new());")]
    [InlineData("Send(new(first, 2, customer.Address.City));")]
    [InlineData("Send(new(\n    first,\n    \"two\",\n    customer.Address.City));")]
    [InlineData("Send(new(\n    nameof(Mail),\n    -1,\n    this.city));")]
    [InlineData("Send(new(\n    null,\n    string.Empty,\n    name: Names.First));")]
    [InlineData("Send(new { to });")]
    [InlineData("Send(new[] { 1, 2, 3 });")]
    [InlineData("Send([1, 2, 3]);")]
    [InlineData("Send([\n    first,\n    \"two\",\n    customer.City,\n    4]);")]
    [InlineData("Send(First(second), [.. others]);")]
    [InlineData("services.AddSingleton(provider => new Mail(new Address(to)));")]
    [InlineData("services.AddSingleton(provider => Decorate(new Mail(new Address(to))));")]
    [InlineData("services.AddSingleton(provider => new Mail\n{\n    To = to,\n    Subject = subject,\n});")]
    [InlineData("Send(new Mail(address => new Address(address)));")]
    [InlineData("Send(new Mail(delegate { return new Address(to); }));")]
    [InlineData("Send(new Mail(async (address, _) => new Address(address)));")]
    public void The_rule_leaves_every_other_argument_alone(string statement) =>
        LeanRule.Value([(ProbeFile, InMethod(statement))]).ShouldBeEmpty();

    [Fact]
    public void The_rule_leaves_attributes_alone() =>
        LeanRule.Value([(ProbeFile, """
            [Kinds(new[] { typeof(int), typeof(string) }, Names = new string[]
            {
                nameof(Probe),
                "second",
            })]
            public sealed class Probe;
            """)]).ShouldBeEmpty();

    [Fact]
    public void The_rule_names_each_argument_on_the_way_to_the_innermost_creation_and_the_arguments_of_a_base_call()
    {
        const string source = """
            public sealed class Probe(string to) : Mail(new Address(new Name(to)))
            {
                private readonly Outbox outbox = Outbox.Of(new Mail(new Address(new Name("a"))));

                private readonly Mail mail = new([new Address("a")]);

                private readonly Outbox drafts = Outbox.Of(new Mail([new Address("a")]));
            }
            """;

        LeanRule.Value([(ProbeFile, source)]).Select(finding => finding.Split(". ")[0]).ShouldBe(
        [
            $"{ProbeFile}:1: the argument holds another creation",
            $"{ProbeFile}:3: the argument holds another creation",
            $"{ProbeFile}:3: the argument holds another creation",
            $"{ProbeFile}:5: the argument holds another creation",
            $"{ProbeFile}:7: the argument holds another creation",
            $"{ProbeFile}:7: the argument holds another creation",
        ]);
    }

    [Fact]
    public void The_rule_reads_src_and_tests_and_leaves_generated_code_out()
    {
        var source = InMethod("Send(new Mail(new Address(to)));");

        LeanRule.Value([
            ("src/Modules/Billing/Billing.Application/Mails.cs", source),
            ("src/Modules/Billing/Billing.Infrastructure/Migrations/20260101000000_Create.cs", source),
            ("tests/Modules/Billing.Tests/MailTests.cs", source),
        ]).Select(finding => finding.Split(". ")[0]).ShouldBe(
        [
            "src/Modules/Billing/Billing.Application/Mails.cs:5: the argument holds another creation",
            "tests/Modules/Billing.Tests/MailTests.cs:5: the argument holds another creation",
        ]);
    }

    /// <summary>The sample's tests take the command they send from the module's object mother, which goes with the sample.</summary>
    [Theory]
    [InlineData("module.style=crud")]
    [InlineData("module.style=ddd")]
    [InlineData("module.style=event-sourced")]
    public void A_module_s_sample_tests_take_what_they_build_more_than_once_from_one_object_mother(string style)
    {
        const string Mother = "tests/Modules/Billing.Tests/Samples/SampleMother.cs";
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", "saas-services-vue", [style]);
        generated.Errors.ShouldBeEmpty();
        var record = FabricFile.Read(
            new StringReader(generated.Files.Single(file => file.Path == FabricFile.FileName).Content),
            FabricFile.FileName);

        var addition = Generator.AddModule(Repository.Catalog, Repository.GeneratorPacks, record, "billing", []);

        addition.Errors.ShouldBeEmpty();
        var tests = addition.Created
            .Where(file => file.Path.StartsWith("tests/Modules/Billing.Tests/", StringComparison.Ordinal))
            .ToDictionary(file => file.Path, file => file.Content, StringComparer.Ordinal);
        tests.Keys.Where(path => path.EndsWith("Mother.cs", StringComparison.Ordinal)).ShouldBe([Mother]);
        tests.Where(file => file.Value.Contains("SampleMother.CreateSample(", StringComparison.Ordinal)).Select(file => Path.GetFileName(file.Key)).ShouldBe(SampleTestsWithACommand, ignoreOrder: true);
        tests.Values.ShouldAllBe(content => !content.Contains("new CreateSample(", StringComparison.Ordinal));
    }

    /// <summary>
    /// ADR-0021 R3: what the generator writes meets the rule from its first release. The rows choose, between them, every
    /// option whose templates held such an argument.
    /// </summary>
    [Theory]
    [InlineData("lean-crud", "")]
    [InlineData("lean-crud", "backend.errors=exceptions backend.blob-storage=azure-blob backend.email=smtp")]
    [InlineData("lean-crud", "backend.auth=generic-oidc backend.test.framework=nunit")]
    [InlineData("saas-standard-react", "backend.tenancy=none backend.data-access.reads=dapper backend.api-protocols=rest,grpc backend.test.framework=tunit")]
    [InlineData("saas-standard-react", "")]
    [InlineData("saas-standard-react", "backend.auth=entra-id backend.tenancy=schema-per-tenant")]
    [InlineData("saas-standard-react", "backend.auth=entra-id backend.test.integration=testcontainers")]
    [InlineData("saas-standard-vue", "")]
    [InlineData("saas-strict-react", "")]
    [InlineData("industrial-event-driven-mfe", "")]
    [InlineData("saas-services-vue", "")]
    [InlineData("saas-services-vue", "backend.auth=entra-id backend.llm=azure-openai backend.llm.agents=agent-framework frontend.agent-ui=ag-ui")]
    [InlineData("saas-ai-react", "backend.mcp=server,client")]
    [InlineData("saas-ai-react", "backend.mcp=server,client backend.authorization=roles backend.result-style=minimal")]
    [InlineData("saas-ai-react", "backend.tenancy=schema-per-tenant backend.mediator=wolverine backend.llm=openai backend.llm.embeddings=openai")]
    [InlineData("saas-ai-react", "backend.tenancy=none backend.llm=ollama backend.test.framework=nunit frontend.dashboards=user-editable,generative frontend.agent-ui=ag-ui")]
    public void No_generated_argument_is_a_long_creation_or_holds_another(
        string profile,
        string overrides)
    {
        using var project = new GeneratedProject(profile, overrides.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        project.AddModule("billing");
        var sources = SourceFolders
            .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(project.ProjectDirectory, folder), "*.cs", SearchOption.AllDirectories))
            .Select(path => (Path.GetRelativePath(project.ProjectDirectory, path).Replace('\\', '/'), File.ReadAllText(path)))
            .OrderBy(file => file.Item1, StringComparer.Ordinal)
            .ToList();

        var findings = RuleOf(project)(sources);

        findings.ShouldBeEmpty($"{profile} {overrides}, {findings.Count} arguments:{Environment.NewLine}{string.Join(Environment.NewLine, findings)}");
    }

    /// <summary>
    /// The gate end to end, in a generated project that builds: without a probe it reports nothing; a long and a nested
    /// creation are a skipped test that lists them until 0.13.0, and fail the run once <c>fabric.yaml</c> records it.
    /// </summary>
    [Fact]
    public void The_rule_reports_a_planted_argument_and_fails_on_it_from_the_release_that_enforces_it()
    {
        using var project = new GeneratedProject("lean-crud");
        project.AddModule("billing");
        project.Build();
        var (cleanExitCode, clean) = project.Test(ArchitectureTests);
        cleanExitCode.ShouldBe(0, clean);
        clean.ShouldContain("skipped: 0", customMessage: clean);

        project.WriteTypes(Probes, """
            namespace Shop.Modules.Billing.Domain.Probes;

            public sealed record ProbeAddress(string Street);

            public sealed record ProbeLetter(
                ProbeAddress To,
                string Subject,
                string Body);

            public static class ProbeOutbox
            {
                public static string Nested() => Send(new ProbeLetter(new ProbeAddress("a"), "b", "c"));

                public static string Wrapped(ProbeAddress to) =>
                    Send(new ProbeLetter(
                        to,
                        "b",
                        "c"));

                public static string Exempt(ProbeAddress to) =>
                    Send(new(
                        to,
                        "b",
                        "c"));

                private static string Send(ProbeLetter letter) => letter.Subject;
            }
            """);
        project.WriteTypes(TestProbes, """
            using Shop.Modules.Billing.Domain.Probes;

            namespace Shop.Modules.Billing.Tests.Probes;

            public static class ProbeLetters
            {
                public static string Nested() => Subject(new ProbeLetter(new ProbeAddress("a"), "b", "c"));

                private static string Subject(ProbeLetter letter) => letter.Subject;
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
            $"{Probes}/ProbeOutbox.cs:5: the argument holds another creation.",
            $"{Probes}/ProbeOutbox.cs:8: the argument is a creation of 4 lines.",
            $"{TestProbes}/ProbeLetters.cs:7: the argument holds another creation.",
        ];
        foreach (var finding in findings)
        {
            output.ShouldContain(finding, customMessage: output);
        }

        output.ShouldNotContain("ProbeOutbox.cs:14", customMessage: output);

        RecordGenerator(project, "generator: 0.13.0");
        var (enforcedExitCode, enforced) = project.Test(ArchitectureTests);

        enforcedExitCode.ShouldNotBe(0, enforced);
        enforced.ShouldContain($"failed Shop.Architecture.Tests.ArchitectureRulesTests.Rule_holds(rule: \"{Rule}\")", customMessage: enforced);
        enforced.ShouldContain(findings[0], customMessage: enforced);
    }

    private static string InMethod(string statement) =>
        $"public class Probe\n{{\n    public object Run()\n    {{\n{statement}\n    }}\n}}\n";

    /// <summary>The generated project's rule, compiled from the files it consists of, as a function of the sources it reads.</summary>
    private static Func<IReadOnlyList<(string Path, string Source)>, IReadOnlyList<string>> RuleOf(GeneratedProject project)
    {
        var directory = Path.Combine(project.ProjectDirectory, "tests", "Architecture.Tests");
        var trees = new[] { $"Rules/{Rule}.cs", "GeneratedCode.cs", "IArchitectureRule.cs" }
            .Select(file => File.ReadAllText(Path.Combine(directory, file)))
            .Append(Surroundings)
            .Select(source => CSharpSyntaxTree.ParseText(source, ParseOptions));
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create(
            $"{Rule}-{Guid.NewGuid():N}",
            trees,
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        using var image = new MemoryStream();
        var emitted = compilation.Emit(image);
        emitted.Success.ShouldBeTrue(string.Join(Environment.NewLine, emitted.Diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)));

        var assembly = Assembly.Load(image.ToArray());
        var rule = Activator.CreateInstance(assembly.GetType($"Shop.Architecture.Tests.Rules.{Rule}", throwOnError: true)!)!;
        var all = assembly.GetType("Shop.Architecture.Tests.Sources", throwOnError: true)!.GetProperty("All")!;
        var model = Activator.CreateInstance(assembly.GetType("Shop.Architecture.Tests.ArchitectureModel", throwOnError: true)!);
        return sources =>
        {
            lock (rule)
            {
                all.SetValue(null, sources.Select(file => CSharpSyntaxTree.ParseText(file.Source, ParseOptions, file.Path)).ToList());
                return [.. (IEnumerable<string>)rule.GetType().GetMethod("Violations", [model!.GetType()])!.Invoke(rule, [model])!];
            }
        };
    }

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
