using Fabric.Core.Catalog;
using Fabric.Core.Generation;
using Fabric.Core.Packs;

namespace Fabric.Core.Tests.Generation;

/// <summary>
/// ADR-0029 (#927): <c>fabric.yaml</c> records per module which samples it removed, and generation leaves out the files a
/// pack declares as part of them. The fixture packs get a sample the crud and the ddd style both have, and a second one.
/// </summary>
public sealed class RemovedSamplesTests : IDisposable
{
    private const string Greeting = "src/billing/Greeting.txt";

    private const string Farewell = "src/billing/Farewell.txt";

    private readonly string packsRoot = Directory.CreateTempSubdirectory("fabric-removed-samples-").FullName;

    public RemovedSamplesTests()
    {
        var source = Path.Combine(Fixtures.MinimalRoot, "packs");
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(packsRoot, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }

        AddFile("base.core", "greeting.sbn", "Hello from {{ module.name }}.", """target: "src/{{ module.name }}/Greeting.txt", per-module: true, sample: greeting""");
        AddFile("base.core", "farewell.sbn", "Goodbye from {{ module.name }}.", """target: "src/{{ module.name }}/Farewell.txt", per-module: true, sample: farewell""");
        AddFile(
            "base.core",
            "page.sbn",
            """{{ if module.removed_samples | array.contains "greeting" }}An empty page.{{ else }}A page of greetings.{{ end }}""",
            """target: "src/{{ module.name }}/Page.txt", per-module: true""");
        AddFile(
            "base.core",
            "index.sbn",
            """{{ for each in modules }}{{ each.name }}: {{ each.removed_samples | array.join "+" }};{{ end }}""",
            "target: index.txt");
    }

    public void Dispose() => Directory.Delete(packsRoot, recursive: true);

    [Fact]
    public void A_module_that_removed_a_sample_is_generated_without_that_samples_files_and_with_every_other()
    {
        var files = Regenerate(Modules("billing: { module.style: crud, removed-samples: [greeting] }", "shipping: { module.style: crud }"));

        files.Keys.ShouldNotContain(Greeting);
        files.Keys.ShouldContain(Farewell);
        files.Keys.ShouldContain("src/billing/README.md");
        files.Keys.ShouldContain("src/shipping/Greeting.txt");
    }

    [Fact]
    public void A_template_sees_which_samples_its_module_and_every_module_removed()
    {
        var files = Regenerate(Modules("billing: { module.style: crud, removed-samples: [greeting, farewell] }", "shipping: { module.style: crud }"));

        files["src/billing/Page.txt"].ShouldBe("An empty page.");
        files["src/shipping/Page.txt"].ShouldBe("A page of greetings.");
    }

    [Fact]
    public void A_project_wide_template_sees_every_modules_removed_samples()
    {
        // Billing's style is new to the project, so adding it renders the project's own files again, with the module.
        var files = Regenerate(Modules("billing: { module.style: crud, removed-samples: [greeting] }"));

        files["index.txt"].ShouldBe("billing: greeting;");
    }

    [Fact]
    public void The_regenerated_fabric_yaml_records_the_removed_samples_it_was_read_with()
    {
        var files = Regenerate(Modules("billing: { module.style: crud, removed-samples: [greeting, farewell] }", "shipping: { module.style: crud }"));

        files[FabricFile.FileName].ShouldEndWith(
            "modules:\n  billing:\n    module.style: crud\n    removed-samples: [greeting, farewell]\n  shipping:\n    module.style: crud\n");
    }

    /// <summary>A catalog without a module-scoped dimension leaves a module nothing to record but its removed samples (#1041).</summary>
    [Theory]
    [InlineData("{ removed-samples: [greeting] }", "  billing:\n    removed-samples: [greeting]\n")]
    [InlineData("{}", "  billing: {}\n")]
    public void A_module_without_choices_is_recorded_so_that_it_reads_back(string recorded, string written)
    {
        var catalog = ProjectScopedCatalog();
        var packs = ProjectScopedPacks(catalog);
        var generated = Generator.New(catalog, packs, "shop", null, []);
        generated.Errors.ShouldBeEmpty();
        var fabricYaml = generated.Files.Single(file => file.Path == FabricFile.FileName).Content;
        var record = Read(fabricYaml.Replace("modules: {}\n", $"modules:\n  billing: {recorded}\n", StringComparison.Ordinal));

        var regenerated = Generator.Regenerate(catalog, packs, record);

        regenerated.Errors.ShouldBeEmpty();
        var rewritten = regenerated.Files.Single(file => file.Path == FabricFile.FileName).Content;
        rewritten.ShouldEndWith($"modules:\n{written}");
        var readBack = Read(rewritten).Choices;
        readBack.Modules["billing"].ShouldBeEmpty();
        readBack.SamplesRemovedFrom("billing").ShouldBe(record.Choices.SamplesRemovedFrom("billing"));
        regenerated.Files.Any(file => file.Path == Greeting).ShouldBe(record.Choices.RemovedSamples.Count == 0);
    }

    [Fact]
    public void A_module_a_pack_brings_is_generated_without_the_samples_it_removed()
    {
        var generated = Generator.New(Fixtures.MinimalCatalog, Packs(), "shop", "everything", []);
        generated.Errors.ShouldBeEmpty();
        var recorded = generated.Files.Single(file => file.Path == FabricFile.FileName).Content + "    removed-samples: [greeting]\n";

        var files = Regenerate(recorded);

        files.Keys.ShouldNotContain("src/archive/Greeting.txt");
        files.Keys.ShouldContain("src/archive/Farewell.txt");
        files[FabricFile.FileName].ShouldBe(recorded);
    }

    [Fact]
    public void Adding_a_module_keeps_what_another_module_removed_and_gives_the_new_one_every_sample()
    {
        var project = Read(Modules("billing: { module.style: crud, removed-samples: [greeting] }"));

        var addition = Generator.AddModule(Fixtures.MinimalCatalog, Packs(), project, "shipping", ["module.style=crud"]);

        addition.Errors.ShouldBeEmpty();
        addition.FabricYaml.ShouldNotBeNull().ShouldContain("  billing:\n    module.style: crud\n    removed-samples: [greeting]\n");
        addition.FabricYaml.ShouldEndWith("  shipping:\n    module.style: crud\n");
        addition.Created.Select(file => file.Path).ShouldContain("src/shipping/Greeting.txt");
    }

    [Fact]
    public void A_removed_sample_no_pack_has_is_an_error_naming_the_module_and_the_samples_there_are()
    {
        var regenerated = Generator.Regenerate(
            Fixtures.MinimalCatalog,
            Packs(),
            Read(Modules("billing: { module.style: crud, removed-samples: [greting] }")));

        var error = regenerated.Errors.ShouldHaveSingleItem();
        error.ShouldContain("module 'billing' records the removed sample 'greting', which no pack has");
        error.ShouldContain("farewell, greeting");
    }

    [Theory]
    [InlineData("greeting", "'removed-samples' of module 'billing' must be a list")]
    [InlineData("[]", "'removed-samples' of module 'billing' is empty; leave it out")]
    [InlineData("[greeting, greeting]", "'removed-samples' of module 'billing' names greeting twice")]
    public void A_removed_samples_entry_that_is_not_a_list_of_distinct_names_is_refused_when_fabric_yaml_is_read(string entry, string problem)
    {
        var read = () => Read(Modules($"billing: {{ module.style: crud, removed-samples: {entry} }}"));

        Should.Throw<FabricFileException>(read).Message.ShouldContain(problem);
    }

    [Theory]
    [InlineData("target: src/all.txt, sample: greeting", "per-module")]
    [InlineData("""target: "src/{{ module.name }}/x.txt", per-module: true, sample: Greeting""", "pattern")]
    [InlineData("""target: "src/{{ module.name }}/x.txt", per-module: true, sample-migration: true""", "sample")]
    public void A_pack_whose_sample_declaration_makes_no_sense_is_rejected(string entry, string problem)
    {
        AddFile("module.style.crud", "extra.sbn", "extra", entry);

        var errors = PackLoader.Load(packsRoot, Fixtures.MinimalCatalog).Errors;

        errors.ShouldNotBeEmpty();
        errors.ShouldAllBe(error => error.StartsWith("module/style/crud/pack.yaml", StringComparison.Ordinal));
        string.Join('\n', errors).ShouldContain(problem);
    }

    /// <summary>A template and its file entry, put first in a fixture pack's <c>files</c>.</summary>
    private void AddFile(string pack, string template, string content, string entry)
    {
        var directory = Path.Combine([packsRoot, .. pack.Split('.')]);
        File.WriteAllText(Path.Combine(directory, "templates", template), content);
        var manifest = Path.Combine(directory, "pack.yaml");
        File.WriteAllText(
            manifest,
            File.ReadAllText(manifest).Replace("files:\n", $"files:\n  - {{ template: templates/{template}, {entry} }}\n", StringComparison.Ordinal));
    }

    private IReadOnlyDictionary<string, PackManifest> Packs()
    {
        var loaded = PackLoader.Load(packsRoot, Fixtures.MinimalCatalog);
        loaded.Errors.ShouldBeEmpty();
        return loaded.Packs;
    }

    /// <summary>The minimal profile's <c>fabric.yaml</c> with these modules recorded.</summary>
    private static string Modules(params string[] modules)
    {
        var generated = Generator.New(Fixtures.MinimalCatalog, Fixtures.MinimalPacks, "shop", "minimal", []);
        var fabricYaml = generated.Files.Single(file => file.Path == FabricFile.FileName).Content;
        return fabricYaml.Replace("modules: {}\n", $"modules:\n{string.Concat(modules.Select(module => $"  {module}\n"))}", StringComparison.Ordinal);
    }

    /// <summary>The minimal catalog's project-scoped dimensions alone.</summary>
    private static CatalogModel ProjectScopedCatalog()
    {
        var catalog = File.ReadAllText(Path.Combine(Fixtures.MinimalRoot, "catalog.yaml")).Replace("\r\n", "\n", StringComparison.Ordinal);
        var withoutStyle = catalog[..catalog.IndexOf("  module.style:\n    scope: module", StringComparison.Ordinal)];
        return CatalogReader.Read(new StringReader(withoutStyle.Replace("    module.style: crud\n", string.Empty, StringComparison.Ordinal)), "catalog.yaml");
    }

    private IReadOnlyDictionary<string, PackManifest> ProjectScopedPacks(CatalogModel catalog)
    {
        Directory.Delete(Path.Combine(packsRoot, "module"), recursive: true);
        var loaded = PackLoader.Load(packsRoot, catalog);
        loaded.Errors.ShouldBeEmpty();
        return loaded.Packs;
    }

    private static FabricRecord Read(string fabricYaml) => FabricFile.Read(new StringReader(fabricYaml), FabricFile.FileName);

    private Dictionary<string, string> Regenerate(string fabricYaml)
    {
        var regenerated = Generator.Regenerate(Fixtures.MinimalCatalog, Packs(), Read(fabricYaml));
        regenerated.Errors.ShouldBeEmpty();
        return regenerated.Files.ToDictionary(file => file.Path, file => file.Content);
    }
}
