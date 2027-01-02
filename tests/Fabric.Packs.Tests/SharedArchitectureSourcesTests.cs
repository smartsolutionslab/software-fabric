using System.Text.RegularExpressions;
using Fabric.Core.Generation;

namespace Fabric.Packs.Tests;

/// <summary>
/// The rules of a generated project's tests/Architecture.Tests share two helpers of base.core (#926):
/// <c>Repository.Root</c>, the directory holding build.proj, and <c>Sources.All</c>, every C# source of the project
/// parsed once with <c>LanguageVersion.Preview</c>. A rule that looks the root up itself, or parses the sources again,
/// is one more copy to keep in step; one that parses without Preview reads a C# 15 <c>union</c> as a broken method and
/// misses what is declared in it.
/// </summary>
public sealed partial class SharedArchitectureSourcesTests
{
    private const string ArchitectureTests = "tests/Architecture.Tests/";

    private const string RepositoryFile = ArchitectureTests + "Repository.cs";

    private const string SourcesFile = ArchitectureTests + "Sources.cs";

    private const string MartenModule = "src/Modules/Billing/Billing.Application/";

    /// <summary>
    /// The templates that may parse C# themselves: each looks into the branches of <c>#if</c> that a parse without the
    /// branch's symbols leaves as disabled text, which <c>Sources.All</c>, parsed once without symbols, cannot show.
    /// Every parse they make passes parse options, so it parses with Preview as <c>Sources.All</c> does.
    /// </summary>
    private static readonly string[] OwnParseAllowed =
    [
        "packs/backend/test/assertions/shouldly/templates/NoAssertionIsReachedThroughANullConditional.cs.sbn",
        "packs/backend/test/assertions/awesome-assertions/templates/NoAssertionIsReachedThroughANullConditional.cs.sbn",
        "packs/base/core/templates/tests/StandardResilienceHandlerOnlyInServiceDefaults.cs.sbn",
    ];

    /// <summary>
    /// The pack templates written into tests/Architecture.Tests neither look for build.proj themselves (a private
    /// <c>RepositoryRoot()</c>) nor parse sources themselves, outside the allow-list: they read <c>Repository.Root</c>
    /// and <c>Sources.All</c>.
    /// </summary>
    [Fact]
    public void Architecture_rule_templates_take_the_root_and_the_parsed_sources_from_the_shared_helpers()
    {
        var root = Repository.Root;
        List<string> ownRoot = [];
        List<string> ownParse = [];
        foreach (var (template, target) in Repository.Packs.Packs.Values
            .SelectMany(pack => pack.Files.Select(file => (
                Template: Path.GetRelativePath(root, Path.Combine(pack.Directory, file.Template)).Replace('\\', '/'),
                file.Target)))
            .Where(file => file.Target.StartsWith(ArchitectureTests, StringComparison.Ordinal) && file.Target.EndsWith(".cs", StringComparison.Ordinal))
            .Distinct()
            .OrderBy(file => file.Template, StringComparer.Ordinal))
        {
            var source = File.ReadAllText(Path.Combine(root, template));
            var findsTheRoot = source.Contains("RepositoryRoot(", StringComparison.Ordinal) || source.Contains("\"build.proj\"", StringComparison.Ordinal);
            if (target != RepositoryFile && findsTheRoot)
            {
                ownRoot.Add(template);
            }

            var parses = Parse().Matches(source);
            if (target == SourcesFile || parses.Count == 0) continue;
            if (!OwnParseAllowed.Contains(template, StringComparer.Ordinal) || parses.Any(parse => !HasParseOptions(source, parse.Index + parse.Length)))
            {
                ownParse.Add(template);
            }
        }

        var findings = string.Join(
            Environment.NewLine,
            [
                $"{ownRoot.Count} templates of {ArchitectureTests} look for build.proj themselves; read Repository.Root instead:",
                .. ownRoot,
                $"{ownParse.Count} templates of {ArchitectureTests} parse C# themselves; read Sources.All instead (only the #if-branch rules of the allow-list parse, and always with parse options):",
                .. ownParse,
            ]);
        (ownRoot.Count + ownParse.Count).ShouldBe(0, findings);
    }

    /// <summary>
    /// A generated project has the two helpers: <c>Repository.Root</c>, found from the test output by build.proj, and
    /// <c>Sources.All</c>, parsed with <c>LanguageVersion.Preview</c>.
    /// </summary>
    [Theory]
    [InlineData("saas-standard-react")]
    [InlineData("industrial-event-driven-mfe")]
    public void A_generated_project_has_the_shared_repository_root_and_the_sources_parsed_with_preview(string profile)
    {
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", profile, []);
        generated.Errors.ShouldBeEmpty();
        var files = generated.Files.ToDictionary(file => file.Path, file => file.Content);

        files.ContainsKey(RepositoryFile).ShouldBeTrue($"{profile} has no {RepositoryFile}");
        files[RepositoryFile].ShouldMatch(@"static\s+class\s+Repository\b");
        files[RepositoryFile].ShouldMatch(@"static\s+string\s+Root\b");
        files[RepositoryFile].ShouldContain("\"build.proj\"");
        files[RepositoryFile].ShouldContain("AppContext.BaseDirectory");

        files.ContainsKey(SourcesFile).ShouldBeTrue($"{profile} has no {SourcesFile}");
        files[SourcesFile].ShouldMatch(@"static\s+class\s+Sources\b");
        files[SourcesFile].ShouldMatch(@"\bstatic\b[^;{=]*\bAll\b");
        files[SourcesFile].ShouldContain("LanguageVersion.Preview");
        files[SourcesFile].ShouldContain("Repository.Root");

        files.Where(file => file.Key.StartsWith(ArchitectureTests, StringComparison.Ordinal) && file.Key != RepositoryFile)
            .Where(file => file.Value.Contains("\"build.proj\"", StringComparison.Ordinal))
            .Select(file => file.Key)
            .ShouldBeEmpty("only Repository.cs looks for build.proj");
    }

    /// <summary>
    /// A rule that parses the sources sees what a C# 15 <c>union</c> declares. On Marten, a union whose member stages
    /// with <c>PublishAsync</c> and never commits is reported by <c>MartenWritesAreCommitted</c>, as a class is; parsed
    /// without Preview the union is a broken method, its members belong to no type, and the rule passes it.
    /// </summary>
    [Fact]
    public void A_rule_that_parses_the_sources_sees_the_members_of_a_union()
    {
        using var project = new GeneratedProject("industrial-event-driven-mfe");
        project.AddModule("billing");
        project.Write(MartenModule + "StagedNotice.cs", """
            namespace Shop.Modules.Billing.Application;

            public sealed class StagedNotice(IBillingUnitOfWork unitOfWork)
            {
                public Task AnnounceAsync(Shop.Contracts.IntegrationEvent announcement) => unitOfWork.PublishAsync(announcement);
            }
            """);
        project.Write(MartenModule + "SampleNotice.cs", """
            namespace Shop.Modules.Billing.Application;

            public union SampleNotice(
                Guid,
                string)
            {
                public Task AnnounceAsync(
                    IBillingUnitOfWork unitOfWork,
                    Func<object?, Shop.Contracts.IntegrationEvent> announcement) => unitOfWork.PublishAsync(announcement(Value));
            }
            """);
        project.Build();

        var (exitCode, output) = project.Test("tests/Architecture.Tests/Architecture.Tests.csproj");

        exitCode.ShouldNotBe(0, output);
        output.ShouldContain("Rule_holds(rule: \"MartenWritesAreCommitted\")", customMessage: output);
        output.ShouldContain(MartenModule + "StagedNotice.cs: StagedNotice calls PublishAsync but never CommitAsync", customMessage: output);
        output.ShouldContain(MartenModule + "SampleNotice.cs: SampleNotice calls PublishAsync but never CommitAsync", customMessage: output);
    }

    /// <summary>
    /// Whether the call whose arguments start at <paramref name="start"/> passes more than the text: a comma outside any
    /// nested parentheses or brackets before the call's closing parenthesis.
    /// </summary>
    private static bool HasParseOptions(
        string source,
        int start)
    {
        var depth = 0;
        for (var index = start; index < source.Length; index++)
        {
            switch (source[index])
            {
                case '(' or '[' or '{':
                    depth++;
                    break;
                case ')' or ']' or '}' when depth == 0:
                    return false;
                case ')' or ']' or '}':
                    depth--;
                    break;
                case ',' when depth == 0:
                    return true;
            }
        }

        return false;
    }

    /// <summary>The start of a call that parses C# text into a tree; the match ends after its opening parenthesis.</summary>
    [GeneratedRegex(@"\b(?:CSharpSyntaxTree\.ParseText|SyntaxFactory\.ParseSyntaxTree|SyntaxFactory\.ParseCompilationUnit)\(")]
    private static partial Regex Parse();
}
