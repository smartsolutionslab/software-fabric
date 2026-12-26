using Fabric.Core.Catalog;
using Fabric.Core.Generation;
using Fabric.Core.Packs;

namespace Fabric.Cli.Tests;

public sealed class AddModuleCommandTests : IDisposable
{
    private const string OwnNotes = "Our own notes.\n";

    private readonly string project = Path.Combine(Directory.CreateTempSubdirectory("fabric-add-").FullName, "shop");

    public AddModuleCommandTests()
    {
        CliRun.Of("new", project, "--profile", "minimal", "--catalog", Paths.FixtureCatalog, "--packs", Paths.FixturePacks).ExitCode.ShouldBe(0);
    }

    public void Dispose() => Directory.Delete(Path.GetDirectoryName(project)!, recursive: true);

    private CliRun AddModule(params string[] extra) =>
        CliRun.Of(["add-module", .. extra, "--project", project, "--catalog", Paths.FixtureCatalog, "--packs", Paths.FixturePacks]);

    [Fact]
    public void Creates_the_module_and_updates_fabric_yaml()
    {
        var run = AddModule("billing");

        run.ExitCode.ShouldBe(0);
        run.Output.ShouldBe($"added module billing with 1 file.{Environment.NewLine}");
        File.ReadAllText(Path.Combine(project, "src", "billing", "README.md")).ShouldBe("# billing (ddd)\n");
        File.ReadAllText(Path.Combine(project, "fabric.yaml")).ShouldEndWith("modules:\n  billing:\n    module.style: ddd\n");
    }

    [Fact]
    public void Keeps_the_generator_version_and_catalog_hash_in_fabric_yaml()
    {
        var before = Stamp(File.ReadAllText(Path.Combine(project, "fabric.yaml")));

        AddModule("billing").ExitCode.ShouldBe(0);

        before.Length.ShouldBe(2);
        Stamp(File.ReadAllText(Path.Combine(project, "fabric.yaml"))).ShouldBe(before);
    }

    [Fact]
    public void Keeps_a_recorded_root_namespace_in_fabric_yaml()
    {
        var withNamespace = Path.Combine(Path.GetDirectoryName(project)!, "pharma");
        CliRun.Of("new", withNamespace, "--profile", "minimal", "--namespace", "Acme.Pharma", "--catalog", Paths.FixtureCatalog, "--packs", Paths.FixturePacks)
            .ExitCode.ShouldBe(0);

        var run = CliRun.Of("add-module", "billing", "--project", withNamespace, "--catalog", Paths.FixtureCatalog, "--packs", Paths.FixturePacks);

        run.ExitCode.ShouldBe(0, run.Error);
        File.ReadAllText(Path.Combine(withNamespace, "fabric.yaml")).ShouldContain("\nname: pharma\nnamespace: Acme.Pharma\n");
    }

    [Fact]
    public void A_name_over_63_characters_fails_and_writes_nothing()
    {
        var name = "m" + new string('a', 63);
        var before = File.ReadAllText(Path.Combine(project, "fabric.yaml"));

        var run = AddModule(name);

        run.ExitCode.ShouldBe(1);
        run.Error.ShouldContain($"error: module name '{name}' is 64 characters; a module's name is its PostgreSQL schema name, and PostgreSQL identifiers are at most 63 characters.");
        Directory.Exists(Path.Combine(project, "src", name)).ShouldBeFalse();
        File.ReadAllText(Path.Combine(project, "fabric.yaml")).ShouldBe(before);
    }

    [Fact]
    public void Adding_the_same_module_twice_fails()
    {
        AddModule("billing").ExitCode.ShouldBe(0);

        var run = AddModule("billing");

        run.ExitCode.ShouldBe(1);
        run.Error.ShouldContain("error: module 'billing' already exists.");
    }

    [Fact]
    public void A_directory_without_fabric_yaml_fails()
    {
        var run = CliRun.Of("add-module", "billing", "--project", Path.GetDirectoryName(project)!, "--catalog", Paths.FixtureCatalog, "--packs", Paths.FixturePacks);

        run.ExitCode.ShouldBe(1);
        run.Error.ShouldContain("fabric.yaml");
    }

    [Fact]
    public void An_existing_file_at_a_module_path_fails_and_leaves_fabric_yaml_alone()
    {
        Directory.CreateDirectory(Path.Combine(project, "src", "billing"));
        File.WriteAllText(Path.Combine(project, "src", "billing", "README.md"), "mine");
        var before = File.ReadAllText(Path.Combine(project, "fabric.yaml"));

        var run = AddModule("billing");

        run.ExitCode.ShouldBe(1);
        run.Error.ShouldContain("error: src/billing/README.md already exists");
        File.ReadAllText(Path.Combine(project, "fabric.yaml")).ShouldBe(before);
    }

    [Fact]
    public void A_module_without_integration_events_is_refused_and_named()
    {
        var root = Directory.CreateTempSubdirectory("fabric-add-").FullName;
        try
        {
            var shop = Path.Combine(root, "shop");
            CliRun AddModuleToShop(params string[] extra) =>
                CliRun.Of(["add-module", .. extra, "--project", shop, "--catalog", Paths.RepositoryCatalog, "--packs", Paths.RepositoryPacks]);
            CliRun.Of("new", shop, "--profile", "lean-crud", "--catalog", Paths.RepositoryCatalog, "--packs", Paths.RepositoryPacks).ExitCode.ShouldBe(0);
            AddModuleToShop("billing").ExitCode.ShouldBe(0);

            var run = AddModuleToShop("shipping", "--set", "module.communication=");

            run.ExitCode.ShouldBe(1);
            run.Error.ShouldContain("error: module 'shipping': module.communication requires module.communication has integration-events, but module.communication is empty.");
            run.Error.ShouldNotContain("module 'billing'");
            Directory.Exists(Path.Combine(shop, "src", "Modules", "Shipping")).ShouldBeFalse();
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void A_module_of_a_style_new_to_the_project_is_merged_into_it_keeping_its_edits_as_fabric_change_merges()
    {
        Commit("generate");
        Write("README.md", Read("README.md") + OwnNotes);
        Commit("our notes");

        var run = AddModule("billing", "--set", "module.style=crud");

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldStartWith(
            "added module billing to shop, merging in what its packs new to the project write (module.style=crud); nothing is committed.");
        run.Output.ShouldContain("  M README.md");
        run.Output.ShouldContain("  A src/billing/README.md");
        run.Output.ShouldContain("  M fabric.yaml");
        run.Output.ShouldNotContain("conflict");
        Git.Run(project, "ls-files", "-u").ShouldBeEmpty();
        Read("src/billing/README.md").ShouldBe("# billing (crud)\n");
        Read("README.md").ShouldContain("## modules: crud");
        Read("README.md").ShouldEndWith(OwnNotes);
        Read("fabric.yaml").ShouldEndWith("modules:\n  billing:\n    module.style: crud\n");

        var fresh = Fresh();
        fresh["README.md"] += OwnNotes;
        Tree(project).ShouldBe(fresh);
    }

    [Fact]
    public void A_module_of_the_projects_style_after_one_of_a_new_style_is_created_without_a_merge()
    {
        Commit("generate");
        AddModule("billing", "--set", "module.style=crud").ExitCode.ShouldBe(0);
        Commit("add billing");

        var run = AddModule("audit", "--set", "module.style=crud");

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldBe($"added module audit with 1 file.{Environment.NewLine}");
        Read("src/audit/README.md").ShouldBe("# audit (crud)\n");
        Tree(project).ShouldBe(Fresh());
    }

    [Fact]
    public void A_module_of_a_style_new_to_the_project_is_refused_outside_a_git_repository_and_nothing_is_written()
    {
        var before = Tree(project);

        var run = AddModule("billing", "--set", "module.style=crud");

        run.ExitCode.ShouldBe(1);
        run.Error.ShouldContain("module.style=crud is new to the project");
        run.Error.ShouldContain("is not the top of a git repository");
        Tree(project).ShouldBe(before);
    }

    [Fact]
    public void A_module_of_a_style_new_to_the_project_is_refused_with_uncommitted_changes_and_nothing_is_written()
    {
        Commit("generate");
        Write("README.md", Read("README.md") + OwnNotes);
        var before = Tree(project);

        var run = AddModule("billing", "--set", "module.style=crud");

        run.ExitCode.ShouldBe(1);
        run.Error.ShouldContain("has uncommitted changes");
        Tree(project).ShouldBe(before);
    }

    [Fact]
    public void A_module_of_a_style_new_to_the_project_is_refused_in_a_project_another_fabric_wrote()
    {
        var fabricYaml = Read("fabric.yaml");
        Write("fabric.yaml", string.Join('\n', fabricYaml.Split('\n').Select(line => line.StartsWith("generator: ", StringComparison.Ordinal) ? "generator: 0.0.1" : line)));
        Commit("generate with fabric 0.0.1");
        var before = Tree(project);

        var run = AddModule("billing", "--set", "module.style=crud");

        run.ExitCode.ShouldBe(1);
        run.Error.ShouldContain("fabric.yaml was written by fabric 0.0.1");
        run.Error.ShouldContain("run fabric upgrade first");
        Tree(project).ShouldBe(before);
    }

    [Fact]
    public void A_module_that_only_creates_files_is_refused_in_a_project_an_earlier_fabric_wrote_and_nothing_is_written()
    {
        RecordGenerator("generator: 0.0.1\n");
        var before = Tree(project);

        var run = AddModule("billing");

        run.ExitCode.ShouldBe(1, run.Output);
        run.Output.ShouldBeEmpty();
        run.Error.ShouldContain($"error: fabric.yaml was written by fabric 0.0.1, not this fabric {Running}; run fabric upgrade first");
        Tree(project).ShouldBe(before);
    }

    [Fact]
    public void A_module_is_refused_in_a_project_a_newer_fabric_wrote_which_an_upgrade_would_downgrade()
    {
        RecordGenerator("generator: 99.0.0\n");
        var before = Tree(project);

        var run = AddModule("billing");

        run.ExitCode.ShouldBe(1, run.Output);
        run.Error.ShouldContain($"error: fabric.yaml was written by fabric 99.0.0, newer than this fabric {Running}; install fabric 99.0.0 or later");
        run.Error.ShouldNotContain("run fabric upgrade first");
        Tree(project).ShouldBe(before);
    }

    [Theory]
    [InlineData("", "records no generator version")]
    [InlineData("generator: nightly\n", "was written by fabric nightly")]
    public void A_module_is_refused_in_a_project_whose_fabric_cannot_be_told(string generatorLine, string named)
    {
        RecordGenerator(generatorLine);
        var before = Tree(project);

        var run = AddModule("billing");

        run.ExitCode.ShouldBe(1, run.Output);
        run.Error.ShouldContain($"error: fabric.yaml {named}, not this fabric {Running}; run fabric upgrade first");
        Tree(project).ShouldBe(before);
    }

    [Fact]
    public void A_module_that_only_creates_files_needs_no_clean_working_tree()
    {
        Commit("generate");
        Write("README.md", Read("README.md") + OwnNotes);

        var run = AddModule("billing");

        run.ExitCode.ShouldBe(0, run.Error);
        Read("README.md").ShouldEndWith(OwnNotes);
    }

    private static string Running { get; } = CliRun.Of("--version").Output.Trim();

    private void RecordGenerator(string line)
    {
        var fabricYaml = Read("fabric.yaml");
        fabricYaml.ShouldContain($"generator: {Running}\n");
        Write("fabric.yaml", fabricYaml.Replace($"generator: {Running}\n", line, StringComparison.Ordinal));
    }

    private string Read(string path) => File.ReadAllText(Path.Combine(project, path));

    private void Write(string path, string content) => File.WriteAllText(Path.Combine(project, path), content);

    private void Commit(string message)
    {
        if (!Directory.Exists(Path.Combine(project, ".git")))
        {
            Git.Run(project, "init", "-q");
        }

        Git.Commit(project, message);
    }

    /// <summary>What this build writes from scratch for the project's fabric.yaml, as fabric upgrade regenerates it.</summary>
    private SortedDictionary<string, string> Fresh()
    {
        var catalog = CatalogReader.ReadFile(Paths.FixtureCatalog);
        var packs = PackLoader.Load(Paths.FixturePacks, catalog).Packs;
        var record = FabricFile.Read(new StringReader(Read(FabricFile.FileName)), FabricFile.FileName);
        var regenerated = Generator.Regenerate(catalog, packs, record);
        regenerated.Errors.ShouldBeEmpty();
        return new(regenerated.Files.ToDictionary(file => file.Path, file => file.Content), StringComparer.Ordinal);
    }

    private static SortedDictionary<string, string> Tree(string directory) =>
        new(Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(directory, file).Replace('\\', '/'))
            .Where(path => !path.StartsWith(".git/", StringComparison.Ordinal))
            .ToDictionary(path => path, path => File.ReadAllText(Path.Combine(directory, path))), StringComparer.Ordinal);

    /// <summary>The lines of fabric.yaml that say which generator and which catalog wrote it.</summary>
    private static string[] Stamp(string fabricYaml) =>
        [.. fabricYaml.Split('\n').Where(line => line.StartsWith("generator: ", StringComparison.Ordinal) || line.StartsWith("catalog: sha256:", StringComparison.Ordinal))];
    [Fact]
    public void With_authorization_choices_add_module_adds_the_modules_probe_to_the_frontends_openapi_copy()
    {
        var root = Path.GetDirectoryName(project)!;
        var shop = Path.Combine(root, "with-roles");
        CliRun.Of("new", shop, "--name", "shop", "--profile", "lean-crud", "--set", "backend.authorization=roles", "--catalog", Paths.RepositoryCatalog, "--packs", Paths.RepositoryPacks)
            .ExitCode.ShouldBe(0);

        var run = CliRun.Of("add-module", "billing", "--project", shop, "--catalog", Paths.RepositoryCatalog, "--packs", Paths.RepositoryPacks);

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldContain("web/app/openapi.json: added /billing/permissions/manage, /billing/samples, /billing/samples/{id} and the schemas BillingSampleDto, CreateBillingSampleRequest, PagedResultOfBillingSampleDto, PermissionDto.");
        File.ReadAllText(Path.Combine(shop, "web", "app", "openapi.json")).ShouldContain("\"/billing/permissions/manage\"");
    }
}
