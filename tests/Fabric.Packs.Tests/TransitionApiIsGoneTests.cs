using System.Text.Json;
using Fabric.Core.Choices;
using Fabric.Core.Generation;
using Fabric.Core.Rendering;

namespace Fabric.Packs.Tests;

/// <summary>
/// ADR-0016 C5: fabric 0.13.0 alone wrote the API of <c>typed-outcomes</c> and <c>option</c> into projects with
/// <c>union</c> and <c>nullable</c>. No file, rule or text a project gets names it since: checked on what the generator
/// writes for every profile with both options, every combination of the pairwise matrix, and a module of each style.
/// </summary>
public sealed class TransitionApiIsGoneTests
{
    private const string Union = "backend.result-style=union";

    private const string Nullable = "backend.absence=nullable";

    /// <summary>What only the transition was called; "codemod" is the command that moved code off it.</summary>
    private static readonly string[] TransitionNames =
    [
        "ResultTransition",
        "AbsenceTransition",
        "OldResultApiIsReplaced",
        "OldAbsenceApiIsReplaced",
        "transition API",
        "moved from `typed-outcomes`",
        "moved from `option`",
        "moved from <c>typed-outcomes</c>",
        "moved from <c>option</c>",
        "codemod",
    ];

    /// <summary>The members of the old result that the union has none of.</summary>
    private static readonly string[] OldResultMembers = [".IsSuccess", ".IsFailure", "MapError", " Success(", " Failure("];

    private static readonly string[] Everything =
    [
        Union,
        Nullable,
        "backend.api-protocols=rest,grpc",
        "backend.llm=anthropic",
        "backend.llm.agents=agent-framework",
        "backend.mcp=server",
    ];

    [Fact]
    public void No_file_rule_or_text_a_project_gets_names_the_transition_api()
    {
        List<string> findings = [];
        foreach (var (name, profile, overrides) in ChoiceSets())
        {
            foreach (var file in Generated(profile, overrides))
            {
                findings.AddRange(TransitionNames
                    .Where(transition => file.Path.Contains(transition, StringComparison.Ordinal)
                        || file.Content.Contains(transition, StringComparison.OrdinalIgnoreCase))
                    .Select(transition => $"{name}: {file.Path} names {transition}"));
            }
        }

        findings.ShouldBeEmpty();
    }

    [Fact]
    public void Nothing_written_with_nullable_absence_declares_or_names_an_option()
    {
        List<string> findings = [];
        foreach (var (name, profile, overrides) in ChoiceSets().Where(set => Chooses(set, Nullable)))
        {
            findings.AddRange(Generated(profile, overrides)
                .Where(file => file.Path.EndsWith(".cs", StringComparison.Ordinal) && !IsRule(file))
                .Where(file => file.Path.EndsWith("/Option.cs", StringComparison.Ordinal)
                    || file.Path.Contains("OptionJsonConverter", StringComparison.Ordinal)
                    || file.Content.Contains("Option<", StringComparison.Ordinal)
                    || file.Content.Contains("OptionJsonConverter", StringComparison.Ordinal))
                .Select(file => $"{name}: {file.Path}"));
        }

        findings.ShouldBeEmpty();
    }

    [Fact]
    public void Nothing_written_with_union_results_uses_a_member_of_the_old_result()
    {
        List<string> findings = [];
        foreach (var (name, profile, overrides) in ChoiceSets().Where(set => Chooses(set, Union)))
        {
            foreach (var file in Generated(profile, overrides).Where(file => file.Path.EndsWith(".cs", StringComparison.Ordinal)
                && (file.Path.StartsWith("src/", StringComparison.Ordinal) || file.Path.StartsWith("tests/Kernel/", StringComparison.Ordinal))))
            {
                findings.AddRange(OldResultMembers
                    .Where(member => file.Content.Contains(member, StringComparison.Ordinal))
                    .Select(member => $"{name}: {file.Path} uses {member}"));
            }
        }

        findings.ShouldBeEmpty();
    }

    [Fact]
    public void The_domains_result_is_declared_as_a_union_without_a_suppression()
    {
        var kernel = Generated("lean-crud", [Union, Nullable]).Where(file => file.Path.StartsWith("src/Kernel/", StringComparison.Ordinal)).ToList();

        kernel.Single(file => file.Path == "src/Kernel/Result{T,TError}.cs").Content
            .ShouldContain("public union Result<T, TError>(\n    T,\n    TError)\n    where T : notnull\n    where TError : notnull\n");
        kernel.ShouldAllBe(file => !file.Content.Contains("#pragma", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("backend.result-style")]
    [InlineData("backend.absence")]
    public void The_catalog_lists_no_change_of_the_result_style_or_of_absence(string dimension) =>
        Repository.Catalog.Dimensions[dimension].HasTransitions.ShouldBeFalse();

    private static bool Chooses(
        (string Name, string? Profile, IReadOnlyList<string> Overrides) set,
        string choice) => set.Overrides.Contains(choice);

    /// <summary>The rule that refuses an <c>Option&lt;T&gt;</c> names it.</summary>
    private static bool IsRule(RenderedFile file) => file.Path == "tests/Architecture.Tests/Rules/AbsenceIsANullableReference.cs";

    private static IEnumerable<(string Name, string? Profile, IReadOnlyList<string> Overrides)> ChoiceSets()
    {
        foreach (var profile in Repository.Catalog.Profiles.Keys)
        {
            yield return (profile, profile, []);
            yield return ($"{profile} with union and nullable", profile, [Union, Nullable]);
            yield return ($"{profile} with union", profile, [Union]);
            yield return ($"{profile} with nullable", profile, [Nullable]);
        }

        yield return ("grpc, agents and an MCP server", "lean-crud", Everything);
        yield return ("grpc, agents and an MCP server on Wolverine", "saas-standard-react", [.. Everything, "backend.mediator=wolverine"]);

        using var matrix = JsonDocument.Parse(File.ReadAllText(Path.Combine(Repository.Root, "build", "matrix.json")));
        foreach (var combination in matrix.RootElement.GetProperty("combinations").EnumerateArray())
        {
            var name = combination.GetProperty("name").GetString().ShouldNotBeNull();
            var (overrides, errors) = ChoiceSetFile.Read(combination.GetProperty("choices").GetRawText(), name);
            errors.ShouldBeEmpty();
            yield return (name, null, overrides);
        }
    }

    /// <summary>The files of a project with a module billing of the choices' own style.</summary>
    private static IEnumerable<RenderedFile> Generated(
        string? profile,
        IReadOnlyList<string> overrides)
    {
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", profile, overrides);
        generated.Errors.ShouldBeEmpty();
        var record = FabricFile.Read(
            new StringReader(generated.Files.Single(file => file.Path == FabricFile.FileName).Content),
            FabricFile.FileName);
        var module = Generator.AddModule(Repository.Catalog, Repository.GeneratorPacks, record, "billing", []);
        module.Errors.ShouldBeEmpty();
        return generated.Files.Concat(module.Created);
    }
}
