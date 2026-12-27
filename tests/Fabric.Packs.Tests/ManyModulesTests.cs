using System.Text.Json.Nodes;
using Fabric.Core.Generation;
using Fabric.Core.Rendering;

namespace Fabric.Packs.Tests;

/// <summary>
/// A project of any sensible size can be generated and given another module (#1089): the templates that loop over the
/// modules, or over what each module contributes to a slot, stay within the renderer's limits. Rendering only; nothing is
/// written or built.
/// </summary>
public sealed class ManyModulesTests
{
    private const int Modules = 60;

    /// <summary>Every profile, and the options whose templates loop over the modules and that no profile chooses.</summary>
    public static TheoryData<string, string[]> Projects
    {
        get
        {
            TheoryData<string, string[]> projects = [];
            foreach (var profile in Repository.Catalog.Profiles.Keys)
            {
                projects.Add(profile, []);
            }

            projects.Add("lean-crud", ["frontend.api-client=openapi-fetch"]);
            projects.Add("saas-ai-react", ["backend.mcp=server"]);
            return projects;
        }
    }

    [Theory]
    [MemberData(nameof(Projects))]
    public void Another_module_is_added_to_a_project_of_many_modules(string profile, string[] overrides)
    {
        var added = Generator.AddModule(Repository.Catalog, Repository.GeneratorPacks, ProjectOfManyModules(profile, overrides), "latest", []);

        added.Errors.ShouldBeEmpty();
        added.Created.ShouldNotBeEmpty();
        added.OpenApi.ShouldNotBeNull().Paths.ShouldContain(path => path.Key == "/latest/samples");
    }

    /// <summary>A module that selects a pack new to the project has every file rendered again, for all the modules (ADR-0005).</summary>
    [Theory]
    [MemberData(nameof(Projects))]
    public void A_module_of_another_style_is_added_to_a_project_of_many_modules(string profile, string[] overrides)
    {
        string[] anotherStyle = profile == "lean-crud" ? ["module.style=ddd"] : ["module.style=crud", "module.cqrs=none"];

        var added = Generator.AddModule(
            Repository.Catalog,
            Repository.GeneratorPacks,
            ProjectOfManyModules(profile, overrides),
            "latest",
            anotherStyle);

        added.Errors.ShouldBeEmpty();
        var files = added.Project.ShouldNotBeNull();
        var document = JsonNode.Parse(Content(files, "web/app/openapi.json")).ShouldNotBeNull();
        var schemas = document["components"].ShouldNotBeNull()["schemas"].ShouldBeOfType<JsonObject>();
        var paths = document["paths"].ShouldBeOfType<JsonObject>();
        foreach (var number in Enumerable.Range(1, Modules))
        {
            schemas.ShouldContainKey($"Module{number}SampleDto");
            paths.ShouldContainKey($"/module-{number}/samples");
        }
    }

    /// <summary>The project a profile generates with one module added, whose choices as many more modules then share.</summary>
    private static FabricRecord ProjectOfManyModules(string profile, string[] overrides)
    {
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", profile, overrides);
        generated.Errors.ShouldBeEmpty();
        var project = Read(Content(generated.Files, FabricFile.FileName));
        var first = Generator.AddModule(Repository.Catalog, Repository.GeneratorPacks, project, "module-1", []);
        first.Errors.ShouldBeEmpty();

        var choices = Read(first.FabricYaml.ShouldNotBeNull()).Choices;
        var modules = new OrderedDictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string>>>(choices.Modules);
        foreach (var number in Enumerable.Range(2, Modules - 1))
        {
            modules.Add($"module-{number}", modules["module-1"]);
        }

        return project with { Choices = choices with { Modules = modules } };
    }

    private static FabricRecord Read(string fabricFile) => FabricFile.Read(new StringReader(fabricFile), FabricFile.FileName);

    private static string Content(IReadOnlyList<RenderedFile> files, string path) =>
        files.Single(file => file.Path == path).Content;
}
