using System.Text.Json;
using System.Text.RegularExpressions;
using Fabric.Core.Choices;
using Fabric.Core.Generation;

namespace Fabric.Packs.Tests;

/// <summary>
/// A module's two samples, <c>module-sample</c> (#734) and <c>ask-the-model</c>, once <c>fabric.yaml</c> records them as
/// removed (ADR-0029, #927): nothing a project is generated with is part of them or refers to them, under every profile
/// and every combination of the matrix, and the project builds and passes its tests.
/// </summary>
[Collection(FixedPorts.Name)]
public sealed partial class RemovedModuleSamplesTests
{
    private const string Module = "billing";

    public static TheoryData<string> Profiles => [.. Repository.Catalog.Profiles.Keys];

    [Theory]
    [MemberData(nameof(Profiles))]
    public void Without_its_samples_a_module_has_no_file_of_them_and_no_file_refers_to_them(string profile)
    {
        LeftOf(profile, []).ShouldBeEmpty();
    }

    /// <summary>The same for each choice set of build/matrix.json, so a pack that adds a file to a sample must say so.</summary>
    [Fact]
    public void No_combination_of_the_matrix_leaves_a_trace_of_a_removed_sample()
    {
        using var matrix = JsonDocument.Parse(File.ReadAllText(Path.Combine(Repository.Root, "build", "matrix.json")));
        List<string> left = [];
        foreach (var combination in matrix.RootElement.GetProperty("combinations").EnumerateArray())
        {
            var name = combination.GetProperty("name").GetString();
            var choices = ChoiceSetFile.Read(combination.GetProperty("choices").GetRawText(), "matrix.json");
            choices.Errors.ShouldBeEmpty();
            left.AddRange(LeftOf(profile: null, choices.Overrides).Select(trace => $"{name}: {trace}"));
        }

        left.ShouldBeEmpty();
    }

    /// <summary>The frontend's copy of the OpenAPI document describes the endpoints the module still has.</summary>
    [Fact]
    public void Without_its_sample_the_openapi_document_keeps_the_modules_permission_probe_only()
    {
        var document = WithoutSamples("saas-ai-react", ["backend.authorization=roles"], "module-sample")["web/app/openapi.json"];

        document.ShouldContain("\"/billing/permissions/manage\"");
        document.ShouldNotContain("samples");
        document.ShouldNotContain("BillingSampleDto");
    }

    /// <summary>The evals' ask-the-model use case stands for a module's and names no module's code, so it stays and the run is never empty.</summary>
    [Fact]
    public void Without_ask_the_model_in_any_module_the_evals_still_have_their_use_case()
    {
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", "saas-ai-react", []);

        var useCases = WithoutSamples("saas-ai-react", [], "ask-the-model")["tests/Evals/UseCases.cs"];

        useCases.ShouldBe(generated.Files.Single(file => file.Path == "tests/Evals/UseCases.cs").Content);
        useCases.ShouldContain("\"ask-the-model\"");
        useCases.ShouldNotContain(".Modules.");
    }

    [Fact]
    public void Agents_md_names_the_command_that_removes_each_sample_and_the_choice_for_a_database_that_has_its_table()
    {
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", "saas-ai-react", []);

        var agents = generated.Files.Single(file => file.Path == "AGENTS.md").Content;

        agents.ShouldContain("fabric remove-sample <module> module-sample");
        agents.ShouldContain("fabric remove-sample <module> ask-the-model");
        agents.ShouldContain("--keep-migration");
        agents.ShouldNotContain("delete every file and folder with `Sample` in its name");
    }

    /// <summary>A model provider and evals (saas-ai-react), and crud: the backend builds without warnings and its tests pass.</summary>
    [Theory]
    [InlineData("saas-ai-react", "tests/Evals.Tests/Evals.Tests.csproj")]
    [InlineData("lean-crud", null)]
    public void A_project_whose_module_removed_its_samples_builds_and_passes_its_tests(string profile, string? alsoTested)
    {
        using var project = new GeneratedProject(profile);
        project.AddModule(Module);
        project.RemoveSamples(Module, SamplesOf(profile));
        project.Build();

        string[] tested = ["tests/Modules/Billing.Tests/Billing.Tests.csproj", "tests/Architecture.Tests/Architecture.Tests.csproj"];
        foreach (var tests in alsoTested is null ? tested : [.. tested, alsoTested])
        {
            var (exitCode, output) = project.Test(tests);
            exitCode.ShouldBe(0, output);
            output.ShouldContain("failed: 0");
            output.ShouldNotContain("succeeded: 0");
        }
    }

    /// <summary>
    /// The web app of a project without samples builds, lints and is formatted, and its tests pass: with each API client,
    /// in React and in Vue, the page is the one a project without the sample's libraries gets.
    /// </summary>
    [Theory]
    [InlineData("saas-ai-react")]
    [InlineData("saas-standard-vue")]
    [InlineData("lean-crud")]
    public void The_web_app_of_a_project_whose_module_removed_its_samples_builds_and_passes_its_tests(string profile)
    {
        using var project = new GeneratedProject(profile);
        project.AddModule(Module);
        project.RemoveSamples(Module, SamplesOf(profile));
        var web = Path.Combine(project.ProjectDirectory, "web");
        foreach (var step in new[] { "install", "build", "lint" })
        {
            var (stepExitCode, stepOutput) = Shell.Run(web, "pnpm", step);
            stepExitCode.ShouldBe(0, $"pnpm {step}:\n{stepOutput}");
        }

        var app = Path.Combine(web, "app");
        var (formatExitCode, formatOutput) = Shell.Run(app, "pnpm", "format:check");
        formatExitCode.ShouldBe(0, $"pnpm format:check:\n{formatOutput}");

        var (testExitCode, testOutput) = Shell.Run(app, "pnpm", "test");
        testExitCode.ShouldBe(0, $"pnpm test:\n{testOutput}");
    }

    /// <summary>
    /// Through the AppHost, on a module without tables or migrations: the MigrationRunner finishes, the host starts, and
    /// the document it serves is the copy the project was generated with.
    /// </summary>
    [Fact]
    public void A_project_whose_module_removed_its_sample_migrates_and_serves_the_openapi_document_it_was_generated_with()
    {
        using var project = new GeneratedProject("lean-crud", "backend.auth=none");
        project.AddModule(Module);
        project.AddModule("shipping");
        project.RemoveSamples(Module, "module-sample");
        project.Build();

        var (exitCode, output) = project.DotNetCommand(
            new Dictionary<string, string>(),
            "test",
            "--project",
            "tests/Integration.Tests/Integration.Tests.csproj",
            "-c",
            "Release",
            "--no-build",
            "--no-ansi",
            "--filter-class",
            "Shop.Integration.Tests.ShippingSamplesTests",
            "--filter-class",
            "Shop.Integration.Tests.OpenApiDocumentTests");

        exitCode.ShouldBe(0, output);
        output.ShouldContain("failed: 0");
        output.ShouldNotContain("succeeded: 0");
    }

    /// <summary>ask-the-model is a sample only a project with a model provider has; recording it elsewhere is harmless.</summary>
    private static string[] SamplesOf(string profile) =>
        profile == "saas-ai-react" ? ["module-sample", "ask-the-model"] : ["module-sample"];

    /// <summary>The project with a module billing that removed these samples, written from the record it would have.</summary>
    private static Dictionary<string, string> WithoutSamples(string? profile, IReadOnlyList<string> overrides, params string[] samples)
    {
        var resolution = ChoiceResolver.Resolve(Repository.Catalog, profile, overrides);
        resolution.Errors.ShouldBeEmpty();
        var resolved = resolution.Choices.ShouldNotBeNull();
        var choices = new ProjectChoices(resolved.Project, resolved.ModuleDefaults, new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string>>>())
        {
            Settings = resolved.Settings,
        };
        var module = ChoiceResolver.ResolveModule(Repository.Catalog, choices, Array.Empty<string>());
        module.Errors.ShouldBeEmpty();
        var regenerated = Generator.Regenerate(
            Repository.Catalog,
            Repository.GeneratorPacks,
            new FabricRecord("shop", profile, choices with
            {
                Modules = new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string>>> { [Module] = module.Values! },
                RemovedSamples = new Dictionary<string, IReadOnlyList<string>> { [Module] = samples },
            }));
        regenerated.Errors.ShouldBeEmpty();
        return regenerated.Files.ToDictionary(file => file.Path, file => file.Content);
    }

    /// <summary>
    /// What is left of the billing module's samples once both are removed: its files named after one, and any file that
    /// names one of their types or routes. AGENTS.md and the ADRs describe the samples for the modules that have them.
    /// </summary>
    private static List<string> LeftOf(string? profile, IReadOnlyList<string> overrides)
    {
        var files = WithoutSamples(profile, overrides, "module-sample", "ask-the-model");
        return [
            .. files.Keys.Where(path => IsBillings(path) && NamedAfterASample().IsMatch(path)),
            .. files
                .Where(file => !file.Key.EndsWith(".md", StringComparison.Ordinal))
                .SelectMany(file => Reference().Matches(file.Value).Select(match => $"{file.Key}: {match.Value}")),
            .. files
                .Where(file => IsBillings(file.Key))
                .SelectMany(file => NamedInBilling().Matches(file.Value).Select(match => $"{file.Key}: {match.Value}")),
        ];
    }

    /// <summary>
    /// A file that would name the module's sample if it used it. The MCP server's own tests have stand-ins they call
    /// samples (<c>SamplePolicies</c>, the tool <c>samples_shout</c>), which are there whatever the module has.
    /// </summary>
    private static bool IsBillings(string path) =>
        OfBilling().IsMatch(path) && !path.StartsWith("tests/Services/Billing/Mcp.Server.Tests/", StringComparison.Ordinal);

    [GeneratedRegex("[Bb]illing")]
    private static partial Regex OfBilling();

    [GeneratedRegex("Sample|samples|AskTheModel")]
    private static partial Regex NamedAfterASample();

    [GeneratedRegex(@"\w*BillingSample\w*|/billing/samples|billing[-_]samples")]
    private static partial Regex Reference();

    /// <summary>Types and texts of the samples; a module's sample policy, <c>billing.manage</c>, is not one of them.</summary>
    [GeneratedRegex(@"AskTheModel\w*|\bI?Sample(?:s|[A-Z]\w*)?\b|\b(?:Create|List|Get)Samples?\w*|\bsamples\b")]
    private static partial Regex NamedInBilling();
}
