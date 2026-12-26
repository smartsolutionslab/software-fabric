using System.Reflection;

namespace Fabric.Cli.Tests;

/// <summary>
/// <c>fabric upgrade</c> (ADR-0016 E4, D1, D2, D3, D8): the project is generated with "fabric 0.0.1" (the fixture packs),
/// edited, committed, and upgraded to this build with packs that changed: the README's title, a new project file
/// <c>docs/notes.md</c>, and a new per-module file <c>src/&lt;module&gt;/page.test.md</c>. Both write a module page,
/// <c>web/app/src/modules/&lt;module&gt;/&lt;Module&gt;Page.tsx</c>, unchanged between them.
/// </summary>
public sealed class UpgradeCommandTests : IDisposable
{
    private const string OldVersion = "0.0.1";

    private const string ModulePage = "web/app/src/modules/{{ module.name }}/{{ module.namespace }}Page.tsx";

    private const string ProbeTest = "web/app/src/modules/{{ module.name }}/{{ module.namespace }}Page.probe.test.tsx";

    /// <summary>The summary's note on a project's own code that uses the API for .NET projects Aspire 17 drops (#900), before its files.</summary>
    private const string LegacyAspireNote =
        "  - that the project's own code uses Aspire 17's API for .NET projects: AddProject and AddCSharpApp are obsolete (CS0618), " +
        "AddBuiltProject and the Projects types of the AppHost's project references are gone, and a ProjectResource builder or model query " +
        "matches nothing AddDotnetProject adds; add projects with AddDotnetProject(name, path), use DotnetProjectResource (namespace " +
        "Aspire.Hosting.Dotnet) for builders and model queries, and assert such a query is not empty. Files:";

    /// <summary>AppHost wiring of the project's own, written for Aspire 9: AddProject, ProjectResource and a Projects type.</summary>
    private const string OurWiring = """
        using Aspire.Hosting.ApplicationModel;

        namespace Aspire.Hosting;

        public static class OurWiring
        {
            public static IResourceBuilder<ProjectResource> WithOurDefaults(this IResourceBuilder<ProjectResource> project) =>
                project.WithEnvironment("OUR_SETTING", "on");

            public static void AddOurWorker(this IDistributedApplicationBuilder builder) =>
                builder.AddProject<Projects.Shop_Worker>("worker").WithOurDefaults();
        }

        """;

    /// <summary>An integration test of the project's own that queries the app model for ProjectResource, which finds nothing on Aspire 17.</summary>
    private const string OurTests = """
        using Aspire.Hosting.ApplicationModel;

        namespace Integration.Tests;

        public sealed class OurTests(AspireFixture fixture) : IClassFixture<AspireFixture>
        {
            [Fact]
            public void Every_project_has_our_setting()
            {
                foreach (var project in fixture.Model.Resources.OfType<ProjectResource>())
                {
                    project.Annotations.ShouldNotBeEmpty();
                }
            }
        }

        """;

    private static readonly string Running =
        typeof(FabricCli).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;

    private static readonly string[] NewArguments =
        ["--profile", "minimal", "--set", "backend.api-protocols=rest,grpc", "--set", "backend.api-protocols.grpc.deadline-seconds=45"];

    private static readonly string[] Modules = ["shipping", "billing"];

    private readonly string root = Directory.CreateTempSubdirectory("fabric-upgrade-").FullName;

    private readonly string project;

    private readonly string oldPacks;

    private readonly string newPacks;

    private readonly string oldFabric;

    public UpgradeCommandTests()
    {
        project = Path.Combine(root, "shop");
        oldPacks = Path.Combine(root, "old-packs");
        CopyDirectory(Paths.FixturePacks, oldPacks);
        AddFile(Path.Combine(oldPacks, "module", "style", "ddd"), "page.sbn", ModulePage, perModule: true, "export function {{ module.namespace }}Page() {}\n");
        newPacks = Path.Combine(root, "packs");
        CopyDirectory(oldPacks, newPacks);
        Replace(Path.Combine(newPacks, "base", "core", "templates", "readme.md.sbn"), "# Generated project\n", "# Generated project, upgraded\n");
        AddFile(Path.Combine(newPacks, "base", "core"), "notes.md.sbn", "docs/notes.md", perModule: false, "Notes the generator keeps.\n");
        AddFile(Path.Combine(newPacks, "module", "style", "ddd"), "page-test.sbn", "src/{{ module.name }}/page.test.md", perModule: true, "# {{ module.name }} page test\n");

        oldFabric = OldFabric.Create(root, OldVersion, Paths.FixtureCatalog, oldPacks);
        Generate(oldFabric, project);
        Git.Run(project, "init", "-q");
        Git.Commit(project, "generate with fabric 0.0.1");
    }

    public void Dispose() => Directory.Delete(root, recursive: true);

    private static void CopyDirectory(string source, string target)
    {
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }
    }

    private static void Replace(string path, string oldText, string newText)
    {
        var text = File.ReadAllText(path);
        text.ShouldContain(oldText);
        File.WriteAllText(path, text.Replace(oldText, newText, StringComparison.Ordinal));
    }

    private static void AddFile(string pack, string template, string target, bool perModule, string content)
    {
        File.WriteAllText(Path.Combine(pack, "templates", template), content);
        var entry = perModule
            ? $"  - {{ template: templates/{template}, target: \"{target}\", per-module: true }}\n"
            : $"  - {{ template: templates/{template}, target: {target} }}\n";
        Replace(Path.Combine(pack, "pack.yaml"), "files:\n", "files:\n" + entry);
    }

    /// <summary><c>fabric new</c> and <c>add-module</c> for each module, by the script of an old fabric.</summary>
    private static void Generate(string fabric, string directory)
    {
        Run(fabric, ["new", directory, .. NewArguments]);
        foreach (var module in Modules)
        {
            Run(fabric, ["add-module", module, "--project", directory]);
        }
    }

    private static void Run(string fabric, string[] arguments)
    {
        var (exitCode, output, error) = Programs.Run(fabric, Path.GetDirectoryName(fabric)!, arguments);
        exitCode.ShouldBe(0, output + error);
    }

    /// <summary>What this build writes for the project from scratch: the tree an unedited project must upgrade to (D1 b).</summary>
    private Dictionary<string, string> Fresh()
    {
        var fresh = Path.Combine(root, "fresh", "shop");
        CliRun.Of(["new", fresh, .. NewArguments, "--catalog", Paths.FixtureCatalog, "--packs", newPacks]).ExitCode.ShouldBe(0);
        foreach (var module in Modules)
        {
            CliRun.Of("add-module", module, "--project", fresh, "--catalog", Paths.FixtureCatalog, "--packs", newPacks).ExitCode.ShouldBe(0);
        }

        return Tree(fresh);
    }

    private static Dictionary<string, string> Tree(string directory) =>
        Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(directory, file).Replace('\\', '/'))
            .Where(path => !path.StartsWith(".git/", StringComparison.Ordinal))
            .ToDictionary(path => path, path => File.ReadAllText(Path.Combine(directory, path)));

    private CliRun Upgrade(params string[] extra) =>
        CliRun.Of(["upgrade", "--project", project, .. extra, "--catalog", Paths.FixtureCatalog, "--packs", newPacks]);

    private CliRun UpgradeFromOld() => Upgrade("--from", oldFabric);

    private string Read(string path) => Read(project, path);

    private static string Read(string directory, string path) => File.ReadAllText(Path.Combine(directory, path));

    private void Write(string path, string content) => Write(project, path, content);

    private static void Write(string directory, string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(directory, path))!);
        File.WriteAllText(Path.Combine(directory, path), content);
    }

    /// <summary>The same project, generated and committed by a fabric that numbered its pack ADRs, as 0.7.0 and earlier did.</summary>
    private (string Project, string Fabric) NumberedProject()
    {
        var directory = Path.Combine(root, "numbered");
        Directory.CreateDirectory(directory);
        var fabric = OldFabric.Create(directory, OldVersion, Paths.FixtureCatalog, oldPacks, numberedAdrs: true);
        var numbered = Path.Combine(directory, "shop");
        Generate(fabric, numbered);
        Git.Run(numbered, "init", "-q");
        Git.Commit(numbered, "generate with fabric 0.0.1, numbered");
        return (numbered, fabric);
    }

    /// <summary>
    /// The same project, generated and committed by a fabric 0.0.1 whose packs are the old ones changed by
    /// <paramref name="change"/>, in a directory of its own under <paramref name="name"/>.
    /// </summary>
    private (string Project, string Fabric) ProjectFrom(string name, Action<string> change)
    {
        var directory = Path.Combine(root, name);
        var packs = Path.Combine(directory, "old-packs");
        CopyDirectory(oldPacks, packs);
        change(packs);
        var fabric = OldFabric.Create(directory, OldVersion, Paths.FixtureCatalog, packs);
        var generated = Path.Combine(directory, "shop");
        Generate(fabric, generated);
        Git.Run(generated, "init", "-q");
        Git.Commit(generated, $"generate with fabric 0.0.1, {name}");
        return (generated, fabric);
    }

    private string Unmerged() => Git.Run(project, "ls-files", "-u");

    /// <summary>The stages git holds for an unmerged path: 1 base, 2 the project, 3 the generator.</summary>
    private List<string> Stages(string path) =>
        [.. Unmerged().Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Where(line => line.EndsWith("\t" + path, StringComparison.Ordinal))
            .Select(line => line.Split('\t')[0].Split(' ')[2])];

    /// <summary>Adds a base pack to the new packs: every project selects it, so an upgrade adds it.</summary>
    private void AddBasePack(string name)
    {
        var pack = Path.Combine(newPacks, "base", name);
        Directory.CreateDirectory(Path.Combine(pack, "templates"));
        Directory.CreateDirectory(Path.Combine(pack, "docs"));
        File.WriteAllText(Path.Combine(pack, "templates", "gate.sbn"), "// gate\n");
        File.WriteAllText(Path.Combine(pack, "docs", "agents.md"), $"## {name}\n");
        File.WriteAllText(Path.Combine(pack, "docs", "adr.md"), $"# ADR: base.{name}\n");
        File.WriteAllText(
            Path.Combine(pack, "pack.yaml"),
            $"option: base.{name}\nfiles: []\nagents:\n  agents-md: docs/agents.md\nadr: docs/adr.md\n" +
            "gates:\n  - { kind: unit-test, describes: \"Fixture gate.\", file: templates/gate.sbn }\n");
    }

    /// <summary>Every ADR in the project, the generator's and its own, by path.</summary>
    private static List<string> Adrs(string directory) =>
        [.. Tree(directory).Keys.Where(path => path.StartsWith("docs/adr/", StringComparison.Ordinal)).Order(StringComparer.Ordinal)];

    /// <summary>The number an ADR's file name starts with (<c>0006</c> of <c>0006-our-decision.md</c>), if it has one.</summary>
    private static string? Number(string path)
    {
        var name = Path.GetFileName(path);
        return name.Length > 5 && name[..4].All(char.IsAsciiDigit) && name[4] == '-' ? name[..4] : null;
    }

    private void ShouldBeUntouched(string head)
    {
        Git.Run(project, "status", "--porcelain").ShouldBeEmpty();
        Git.Run(project, "rev-parse", "HEAD").ShouldBe(head);
    }

    [Fact]
    public void An_unedited_project_comes_out_exactly_as_this_fabric_writes_it_fresh()
    {
        var run = UpgradeFromOld();

        run.ExitCode.ShouldBe(0, run.Error);
        run.Error.ShouldBeEmpty();
        run.Output.ShouldStartWith($"upgraded shop from fabric {OldVersion} to fabric {Running}; nothing is committed.");
        Tree(project).ShouldBe(Fresh());
        Unmerged().ShouldBeEmpty();
        Read("fabric.yaml").ShouldContain($"\ngenerator: {Running}\n", Case.Sensitive);
        run.Output.ShouldContain("  M README.md");
        run.Output.ShouldContain("  A docs/notes.md");
        run.Output.ShouldContain("  A src/billing/page.test.md");
        run.Output.ShouldNotContain("conflict");
        run.Output.ShouldNotContain("builds");
    }

    [Fact]
    public void A_project_with_a_module_of_a_style_new_did_not_choose_comes_out_exactly_as_this_fabric_writes_it_fresh()
    {
        var mixed = Path.Combine(root, "mixed", "shop");
        Run(oldFabric, ["new", mixed, .. NewArguments]);
        Git.Run(mixed, "init", "-q");
        Git.Commit(mixed, "generate with fabric 0.0.1");
        Run(oldFabric, ["add-module", "audit", "--project", mixed, "--set", "module.style=crud"]);
        Git.Commit(mixed, "add audit with fabric 0.0.1");

        var run = CliRun.Of(["upgrade", "--project", mixed, "--from", oldFabric, "--catalog", Paths.FixtureCatalog, "--packs", newPacks]);

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldStartWith($"upgraded shop from fabric {OldVersion} to fabric {Running}; nothing is committed.");
        run.Output.ShouldContain("  M README.md");
        run.Output.ShouldContain("  A docs/notes.md");
        run.Output.ShouldNotContain("conflict");
        Git.Run(mixed, "ls-files", "-u").ShouldBeEmpty();

        var fresh = Path.Combine(root, "fresh-mixed", "shop");
        CliRun.Of(["new", fresh, .. NewArguments, "--catalog", Paths.FixtureCatalog, "--packs", newPacks]).ExitCode.ShouldBe(0);
        Git.Run(fresh, "init", "-q");
        Git.Commit(fresh, "generate");
        var added = CliRun.Of("add-module", "audit", "--set", "module.style=crud", "--project", fresh, "--catalog", Paths.FixtureCatalog, "--packs", newPacks);
        added.ExitCode.ShouldBe(0, added.Error);
        Tree(mixed).ShouldBe(Tree(fresh));
        Read(mixed, "README.md").ShouldContain("## modules: crud");
    }

    [Fact]
    public void A_namespaced_project_keeps_its_namespace_through_an_add_module_merge_and_upgrades_to_exactly_a_fresh_generation()
    {
        foreach (var packs in (string[])[oldPacks, newPacks])
        {
            AddFile(
                Path.Combine(packs, "module", "style", "crud"),
                "namespace.sbn",
                "src/{{ module.name }}/Namespace.txt",
                perModule: true,
                "{{ namespace }}.Modules.{{ module.namespace }}\n");
        }

        var fresh = Path.Combine(root, "fresh-namespaced-mixed", "shop");
        CliRun.Of(["new", fresh, "--namespace", "Acme.Shop", .. NewArguments, "--catalog", Paths.FixtureCatalog, "--packs", newPacks]).ExitCode.ShouldBe(0);
        Git.Run(fresh, "init", "-q");
        Git.Commit(fresh, "generate in Acme.Shop");
        var added = CliRun.Of("add-module", "audit", "--set", "module.style=crud", "--project", fresh, "--catalog", Paths.FixtureCatalog, "--packs", newPacks);
        added.ExitCode.ShouldBe(0, added.Error);
        added.Output.ShouldContain("merging in what its packs new to the project write");
        Read(fresh, "src/audit/Namespace.txt").ShouldBe("Acme.Shop.Modules.Audit\n");
        Read(fresh, ".claude/agents/backend-engineer.md").ShouldStartWith("# Backend engineer (Acme.Shop)\n");
        Read(fresh, "fabric.yaml").ShouldContain("\nname: shop\nnamespace: Acme.Shop\n");

        var mixed = Path.Combine(root, "namespaced-mixed", "shop");
        Run(oldFabric, ["new", mixed, "--namespace", "Acme.Shop", .. NewArguments]);
        Git.Run(mixed, "init", "-q");
        Git.Commit(mixed, "generate with fabric 0.0.1 in Acme.Shop");
        Run(oldFabric, ["add-module", "audit", "--project", mixed, "--set", "module.style=crud"]);
        Git.Commit(mixed, "add audit with fabric 0.0.1");

        var run = CliRun.Of(["upgrade", "--project", mixed, "--from", oldFabric, "--catalog", Paths.FixtureCatalog, "--packs", newPacks]);

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldNotContain("conflict");
        Git.Run(mixed, "ls-files", "-u").ShouldBeEmpty();
        Tree(mixed).ShouldBe(Tree(fresh));
    }

    [Fact]
    public void An_edit_the_pack_change_does_not_overlap_is_kept_and_the_pack_change_merged_into_it()
    {
        Write("README.md", Read("README.md") + "Our own notes.\n");
        Git.Commit(project, "our notes");

        var run = UpgradeFromOld();

        run.ExitCode.ShouldBe(0, run.Error);
        Read("README.md").ShouldBe(Fresh()["README.md"] + "Our own notes.\n");
        Unmerged().ShouldBeEmpty();
        run.Output.ShouldContain($"merged with the project's edits (1):{Environment.NewLine}  M README.md{Environment.NewLine}");
        run.Output.ShouldContain("that the project builds and passes its tests: it has edits of its own");
    }

    [Fact]
    public void A_conflicting_edit_is_left_as_a_git_conflict_with_both_sides_and_named_in_the_summary()
    {
        Write("README.md", Read("README.md").Replace("# Generated project\n", "# Our shop\n", StringComparison.Ordinal));
        Git.Commit(project, "our title");

        var run = UpgradeFromOld();

        run.ExitCode.ShouldBe(0, run.Error);
        Read("README.md").ShouldStartWith(
            $"<<<<<<< project\n# Our shop\n||||||| fabric {OldVersion}\n# Generated project\n=======\n" +
            $"# Generated project, upgraded\n>>>>>>> fabric {Running}\n\nDatabase: postgres\n");
        Stages("README.md").ShouldBe(["1", "2", "3"]);
        run.Output.ShouldContain($"conflicts to resolve, then git add and commit (1):{Environment.NewLine}  both changed: README.md{Environment.NewLine}");
    }

    [Fact]
    public void A_file_both_sides_added_differently_is_a_conflict_with_both_sides_not_a_failed_merge_of_a_missing_empty_blob()
    {
        Write("docs/notes.md", "Our notes.\n");
        Git.Commit(project, "our notes");

        var run = UpgradeFromOld();

        run.ExitCode.ShouldBe(0, run.Error);
        run.Error.ShouldBeEmpty();
        Read("docs/notes.md").ShouldBe(
            $"<<<<<<< project\nOur notes.\n||||||| fabric {OldVersion}\n=======\nNotes the generator keeps.\n>>>>>>> fabric {Running}\n");
        Stages("docs/notes.md").ShouldBe(["2", "3"]);
        run.Output.ShouldContain("  both added: docs/notes.md");
    }

    [Fact]
    public void A_generated_file_at_a_path_the_project_already_owns_in_a_module_is_a_conflict_the_summary_names()
    {
        Write("src/billing/page.test.md", "Our billing page test.\n");
        Git.Commit(project, "our page test");

        var run = UpgradeFromOld();

        run.ExitCode.ShouldBe(0, run.Error);
        Read("src/billing/page.test.md").ShouldContain("Our billing page test.\n");
        Read("src/billing/page.test.md").ShouldContain("# billing page test\n");
        Stages("src/billing/page.test.md").ShouldBe(["2", "3"]);
        Read("src/shipping/page.test.md").ShouldBe("# shipping page test\n");
        run.Output.ShouldContain("  both added: src/billing/page.test.md");
        run.Output.ShouldContain("  A src/shipping/page.test.md");
    }

    [Fact]
    public void A_file_the_project_deleted_and_the_generator_changed_is_a_conflict_not_a_silent_deletion()
    {
        File.Delete(Path.Combine(project, "README.md"));
        Git.Commit(project, "no readme");

        var run = UpgradeFromOld();

        run.ExitCode.ShouldBe(0, run.Error);
        Stages("README.md").ShouldBe(["1", "3"]);
        run.Output.ShouldContain($"  deleted by the project, changed by fabric {Running}: README.md");
    }

    [Fact]
    public void A_file_the_project_made_a_symlink_is_left_as_a_conflict_and_its_target_never_written()
    {
        var outside = Path.Combine(root, "outside.md");
        File.WriteAllText(outside, "Outside the project.\n");
        File.Delete(Path.Combine(project, "README.md"));
        File.CreateSymbolicLink(Path.Combine(project, "README.md"), outside);
        Git.Commit(project, "readme is a link");

        var run = UpgradeFromOld();

        run.ExitCode.ShouldBe(0, run.Error);
        File.ReadAllText(outside).ShouldBe("Outside the project.\n");
        new FileInfo(Path.Combine(project, "README.md")).LinkTarget.ShouldBe(outside);
        Stages("README.md").ShouldBe(["1", "2", "3"]);
        run.Output.ShouldContain("  both changed: README.md");
    }

    [Fact]
    public void Choices_recorded_in_another_key_order_are_the_same_choices()
    {
        Write("fabric.yaml", Read("fabric.yaml").Replace(
            "  backend.database: postgres\n  backend.api-protocols: [rest, grpc]\n",
            "  backend.api-protocols: [rest, grpc]\n  backend.database: postgres\n",
            StringComparison.Ordinal));
        Git.Commit(project, "keys in another order");

        var run = UpgradeFromOld();

        run.ExitCode.ShouldBe(0, run.Error);
        Unmerged().ShouldBeEmpty();
    }

    [Fact]
    public void An_experimental_option_is_warned_about_as_new_and_add_module_warn()
    {
        var catalog = Path.Combine(root, "catalog.yaml");
        File.WriteAllText(catalog, File.ReadAllText(Paths.FixtureCatalog).Replace(
            "      grpc:\n        tier: supported\n",
            "      grpc:\n        tier: experimental\n",
            StringComparison.Ordinal));

        var run = CliRun.Of("upgrade", "--project", project, "--from", oldFabric, "--catalog", catalog, "--packs", newPacks);

        run.ExitCode.ShouldBe(0, run.Error);
        run.Error.ShouldContain("warning: backend.api-protocols=grpc is experimental (ADR-0003)");
    }

    [Fact]
    public void The_summary_names_a_report_only_rule_of_a_pack_a_new_dimension_s_default_selects()
    {
        var catalog = Path.Combine(root, "catalog.yaml");
        File.WriteAllText(catalog, File.ReadAllText(Paths.FixtureCatalog) + """

              backend.audit:
                scope: project
                default: log
                options:
                  log: { tier: supported }

            """);
        var audit = Path.Combine(newPacks, "backend", "audit", "log");
        Directory.CreateDirectory(Path.Combine(audit, "templates"));
        Directory.CreateDirectory(Path.Combine(audit, "docs"));
        File.WriteAllText(Path.Combine(audit, "templates", "AuditIsKept.cs.sbn"), "public sealed class AuditIsKept;\n");
        File.WriteAllText(Path.Combine(audit, "docs", "adr.md"), "# Audit log\n");
        File.WriteAllText(Path.Combine(audit, "docs", "agents.md"), "## Audit: log\n");
        var release = Fabric.Core.Generation.Releases.NextMinor(Running);
        File.WriteAllText(Path.Combine(audit, "pack.yaml"), $$"""
            option: backend.audit.log
            files:
              - { template: templates/AuditIsKept.cs.sbn, target: tests/Architecture.Tests/Rules/AuditIsKept.cs }
            agents:
              agents-md: docs/agents.md
            adr: docs/adr.md
            gates:
              - { kind: architecture-test, describes: "The audit is kept.", file: templates/AuditIsKept.cs.sbn, enforced-from: {{release}} }
            """);

        var run = CliRun.Of("upgrade", "--project", project, "--from", oldFabric, "--catalog", catalog, "--packs", newPacks);

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldContain("  A tests/Architecture.Tests/Rules/AuditIsKept.cs");
        run.Output.ShouldContain($"  AuditIsKept: fails from fabric {release}");
    }

    [Fact]
    public void Upgrading_the_same_project_twice_gives_the_same_bytes()
    {
        Write("README.md", Read("README.md").Replace("# Generated project\n", "# Our shop\n", StringComparison.Ordinal));
        Write("docs/notes.md", "Our notes.\n");
        Git.Commit(project, "our edits");
        var head = Git.Run(project, "rev-parse", "HEAD");
        var first = UpgradeFromOld();
        first.ExitCode.ShouldBe(0, first.Error);
        Stages("docs/notes.md").ShouldBe(["2", "3"]);
        var firstTree = Tree(project);
        Git.Run(project, "reset", "-q", "--hard", head.Trim());

        var second = UpgradeFromOld();

        second.Output.ShouldBe(first.Output);
        Tree(project).ShouldBe(firstTree);
    }

    [Fact]
    public void Prints_what_d1_does_not_guarantee_only_where_it_applies()
    {
        Write("README.md", Read("README.md") + "Our own notes.\n");
        Git.Commit(project, "our notes");

        var run = UpgradeFromOld();

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldContain("not guaranteed (ADR-0016 D1):");
        run.Output.ShouldContain("that the project builds and passes its tests: it has edits of its own");
        run.Output.ShouldNotContain("pnpm-lock.yaml");
        run.Output.ShouldNotContain("migration");
        run.Output.ShouldNotContain("openapi.json");
        run.Output.ShouldNotContain("baseApi.ts");
    }

    [Fact]
    public void Names_the_openapi_document_and_its_client_when_csharp_under_src_changed_in_a_project_that_has_the_document()
    {
        AddFile(Path.Combine(newPacks, "base", "core"), "openapi.sbn", "web/app/openapi.json", perModule: false, "{}\n");
        AddFile(Path.Combine(newPacks, "module", "style", "ddd"), "endpoint.sbn", "src/{{ module.name }}/Endpoint.cs", perModule: true, "// endpoint\n");

        var run = UpgradeFromOld();

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldContain(
            "  - that web/app/openapi.json and the client generated from it match what the host serves: C# under src/ changed; " +
            "run the integration tests, which rewrite the document, commit it, then run pnpm codegen in web/app and adapt the screens.\n");
    }

    [Fact]
    public void Does_not_name_the_openapi_document_for_a_project_without_one()
    {
        AddFile(Path.Combine(newPacks, "module", "style", "ddd"), "endpoint.sbn", "src/{{ module.name }}/Endpoint.cs", perModule: true, "// endpoint\n");

        var run = UpgradeFromOld();

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldContain("migration");
        run.Output.ShouldNotContain("openapi.json");
    }

    [Fact]
    public void Does_not_name_the_openapi_document_when_no_csharp_under_src_changed()
    {
        AddFile(Path.Combine(newPacks, "base", "core"), "openapi.sbn", "web/app/openapi.json", perModule: false, "{}\n");
        AddFile(Path.Combine(newPacks, "base", "core"), "test.sbn", "tests/Integration.Tests/SomethingTests.cs", perModule: false, "// a test\n");

        var run = UpgradeFromOld();

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldContain("migration");
        run.Output.ShouldNotContain("that web/app/openapi.json");
    }

    [Fact]
    public void Names_the_base_api_and_its_error_type_when_client_code_under_web_app_src_changed_in_a_project_that_has_it()
    {
        AddFile(Path.Combine(newPacks, "base", "core"), "base-api.sbn", "web/app/src/api/baseApi.ts", perModule: false, "export const baseApi = {};\n");
        AddFile(Path.Combine(newPacks, "module", "style", "ddd"), "use-can-manage.sbn", "web/app/src/modules/{{ module.name }}/useCanManage.ts", perModule: true, "// hook\n");

        var run = UpgradeFromOld();

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldContain(
            "  - that generated client code under web/app/src/ works with the project's web/app/src/api/baseApi.ts: it relies on that file's " +
            "exports and its base query's error type as fabric writes them (FetchBaseQueryError with RTK Query); keep them, then run pnpm build in web/app.\n");
    }

    [Fact]
    public void Does_not_name_the_base_api_for_a_project_without_one()
    {
        AddFile(Path.Combine(newPacks, "module", "style", "ddd"), "use-can-manage.sbn", "web/app/src/modules/{{ module.name }}/useCanManage.ts", perModule: true, "// hook\n");

        var run = UpgradeFromOld();

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldContain("useCanManage.ts");
        run.Output.ShouldNotContain("baseApi.ts");
    }

    [Fact]
    public void Does_not_name_the_base_api_when_no_client_code_under_web_app_src_but_the_base_api_itself_changed()
    {
        AddFile(Path.Combine(newPacks, "base", "core"), "base-api.sbn", "web/app/src/api/baseApi.ts", perModule: false, "export const baseApi = {};\n");
        AddFile(Path.Combine(newPacks, "base", "core"), "app.sbn", "web/app/package.json", perModule: false, "{}\n");

        var run = UpgradeFromOld();

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldContain("pnpm-lock.yaml");
        run.Output.ShouldNotContain("that generated client code");
    }

    [Fact]
    public void Names_the_hand_registrations_of_adapters_when_the_upgrade_brings_the_rule_that_fails_on_them()
    {
        AddFile(
            Path.Combine(newPacks, "base", "core"),
            "registered-once.sbn",
            "tests/Architecture.Tests/Rules/EveryModuleServiceIsRegisteredOnce.cs",
            perModule: false,
            "// rule\n");

        var run = UpgradeFromOld();

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldContain(
            "  - that no module registers by hand a store AddModuleAdapters registers by convention: the architecture rule " +
            "EveryModuleServiceIsRegisteredOnce fails on such a second registration, naming it; delete the hand registration.\n");
    }

    [Fact]
    public void Does_not_name_hand_registrations_of_adapters_when_the_upgrade_does_not_touch_the_rule()
    {
        AddFile(Path.Combine(newPacks, "module", "style", "ddd"), "endpoint.sbn", "src/{{ module.name }}/Endpoint.cs", perModule: true, "// endpoint\n");

        var run = UpgradeFromOld();

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldContain("migration");
        run.Output.ShouldNotContain("EveryModuleServiceIsRegisteredOnce");
    }

    [Fact]
    public void Names_the_projects_own_AppHost_and_test_code_that_uses_the_API_Aspire_17_drops()
    {
        Write("src/AppHost/Wiring/OurWiring.cs", OurWiring);
        Write("tests/Integration.Tests/OurTests.cs", OurTests);
        Git.Commit(project, "our AppHost wiring and its tests");

        var run = UpgradeFromOld();

        run.ExitCode.ShouldBe(0, run.Error);
        var nl = Environment.NewLine;
        run.Output.ShouldContain(
            LegacyAspireNote + nl +
            "      src/AppHost/Wiring/OurWiring.cs: AddProject, ProjectResource, Projects.<type>" + nl +
            "      tests/Integration.Tests/OurTests.cs: ProjectResource" + nl,
            Case.Sensitive);
        run.Output.IndexOf(LegacyAspireNote, StringComparison.Ordinal)
            .ShouldBeGreaterThan(run.Output.IndexOf("not guaranteed (ADR-0016 D1):" + nl, StringComparison.Ordinal));
    }

    [Fact]
    public void Does_not_name_code_that_uses_Aspire_17s_API_or_mentions_the_old_one_in_comments()
    {
        Write("src/AppHost/Wiring/OurWiring.cs", """
            using Aspire.Hosting.ApplicationModel;
            using Aspire.Hosting.Dotnet;

            namespace Aspire.Hosting;

            /// <summary>Our wiring; it replaced <see cref="ProjectResource"/> and AddProject(name, path) in the upgrade to Aspire 17.</summary>
            public static class OurWiring
            {
                public static IResourceBuilder<DotnetProjectResource> WithOurDefaults(this IResourceBuilder<DotnetProjectResource> project) =>
                    project.WithEnvironment("OUR_SETTING", "on");

                // builder.AddProject<Projects.Old>("old");
                public static void AddOurWorker(this IDistributedApplicationBuilder builder) =>
                    builder.AddDotnetProject("worker", "../Worker/Worker.csproj") /* ProjectResource */ .WithOurDefaults();
            }

            """);
        Write("tests/Integration.Tests/OurTests.cs", """
            namespace Integration.Tests;

            public sealed class OurTests
            {
                [Fact]
                public async Task Every_project_has_our_setting()
                {
                    var builder = await DistributedApplicationTestingBuilder.CreateAsync<Projects.AppHost>();
                    var projects = builder.Resources.GetProjectResources().ToList();
                    projects.ShouldNotBeEmpty();
                }
            }

            """);
        Write("src/Host/Our.cs", "// not the AppHost\npublic static class Our { public static void Add(dynamic builder) => builder.AddProject(\"x\", \"../X/X.csproj\"); }\n");
        Write("src/AppHost/notes.md", "We used to call builder.AddProject<Projects.Shop_Host>(\"host\").\n");
        Git.Commit(project, "our AppHost wiring on Aspire 17");

        var run = UpgradeFromOld();

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldContain("not guaranteed (ADR-0016 D1):");
        run.Output.ShouldNotContain("AddDotnetProject(name, path)");
        run.Output.ShouldNotContain("src/Host/Our.cs");
        run.Output.ShouldNotContain("src/AppHost/notes.md");
    }

    [Fact]
    public void Does_not_name_old_generated_AppHost_code_the_upgrade_replaces()
    {
        const string legacyPath = "src/AppHost/Legacy.cs";
        const string newLegacy = "public static class Legacy { public static void Add(dynamic builder) => builder.AddDotnetProject(\"host\", \"../Host/Host.csproj\"); }\n";
        var (legacy, legacyFabric) = ProjectFrom("legacy-apphost", packs => AddFile(
            Path.Combine(packs, "base", "core"),
            "legacy.sbn",
            legacyPath,
            perModule: false,
            "public static class Legacy { public static IResourceBuilder<ProjectResource> Add(dynamic builder) => builder.AddProject<Projects.Host>(\"host\"); }\n"));
        AddFile(Path.Combine(newPacks, "base", "core"), "legacy.sbn", legacyPath, perModule: false, newLegacy);

        var run = CliRun.Of("upgrade", "--project", legacy, "--from", legacyFabric, "--catalog", Paths.FixtureCatalog, "--packs", newPacks);

        run.ExitCode.ShouldBe(0, run.Error);
        Read(legacy, legacyPath).ShouldBe(newLegacy);
        run.Output.ShouldContain($"  M {legacyPath}");
        run.Output.ShouldNotContain("AddDotnetProject(name, path)");
        run.Output.ShouldNotContain($"{legacyPath}: ");
    }

    [Fact]
    public void Names_the_files_that_use_the_API_Aspire_17_drops_in_path_order_and_the_same_on_every_upgrade()
    {
        Write("tests/Integration.Tests/OurTests.cs", OurTests);
        Write("src/AppHost/alpha.cs", "public static class Alpha { public static void Add(dynamic builder) => builder.AddCSharpApp(\"alpha\", \"../Alpha\"); }\n");
        Write("src/AppHost/Zeta.cs", "public static class Zeta { public static object Metadata => new global::Projects.Shop_Zeta(); }\n");
        Write("src/AppHost/Wiring/OurWiring.cs", OurWiring);
        Git.Commit(project, "our AppHost code");
        var head = Git.Run(project, "rev-parse", "HEAD");
        var first = UpgradeFromOld();
        first.ExitCode.ShouldBe(0, first.Error);
        Git.Run(project, "reset", "-q", "--hard", head.Trim());

        var second = UpgradeFromOld();

        second.Output.ShouldBe(first.Output);
        var nl = Environment.NewLine;
        first.Output.ShouldContain(
            LegacyAspireNote + nl +
            "      src/AppHost/Wiring/OurWiring.cs: AddProject, ProjectResource, Projects.<type>" + nl +
            "      src/AppHost/Zeta.cs: Projects.<type>" + nl +
            "      src/AppHost/alpha.cs: AddCSharpApp" + nl +
            "      tests/Integration.Tests/OurTests.cs: ProjectResource" + nl,
            Case.Sensitive);
    }

    [Fact]
    public void A_probe_test_is_not_added_beside_a_module_page_the_project_rewrote_and_the_summary_names_it()
    {
        AddFile(Path.Combine(newPacks, "module", "style", "ddd"), "probe.sbn", ProbeTest, perModule: true, "// {{ module.namespace }}Page shows Manage\n");
        Write("web/app/src/modules/billing/BillingPage.tsx", "export function BillingPage() { return useAppSelector(selectInvoices); }\n");
        Git.Commit(project, "our billing page");

        var run = UpgradeFromOld();

        run.ExitCode.ShouldBe(0, run.Error);
        Unmerged().ShouldBeEmpty();
        File.Exists(Path.Combine(project, "web/app/src/modules/billing/BillingPage.probe.test.tsx")).ShouldBeFalse();
        Read("web/app/src/modules/shipping/ShippingPage.probe.test.tsx").ShouldBe("// ShippingPage shows Manage\n");
        run.Output.ShouldContain("  A web/app/src/modules/shipping/ShippingPage.probe.test.tsx");
        run.Output.ShouldNotContain("  A web/app/src/modules/billing/BillingPage.probe.test.tsx");
        run.Output.ShouldContain(
            "  - that web/app/src/modules/billing/BillingPage.probe.test.tsx is added: the project's page beside it differs from what " +
            $"fabric {OldVersion} wrote, and the test asserts the generated page; generate it with fabric and add it by hand if the page keeps a Manage section.\n");
        run.Output.ShouldNotContain("ShippingPage.probe.test.tsx is added");
    }

    [Fact]
    public void A_probe_test_is_added_beside_every_module_page_an_unedited_project_left_as_generated()
    {
        AddFile(Path.Combine(newPacks, "module", "style", "ddd"), "probe.sbn", ProbeTest, perModule: true, "// {{ module.namespace }}Page shows Manage\n");

        var run = UpgradeFromOld();

        run.ExitCode.ShouldBe(0, run.Error);
        Tree(project).ShouldBe(Fresh());
        run.Output.ShouldContain("  A web/app/src/modules/billing/BillingPage.probe.test.tsx");
        run.Output.ShouldContain("  A web/app/src/modules/shipping/ShippingPage.probe.test.tsx");
        run.Output.ShouldNotContain("is added: the project's page");
    }

    [Fact]
    public void An_upgrade_that_adds_a_pack_renames_no_pack_adr_and_writes_none_under_a_number_the_project_uses()
    {
        var packAdrs = Adrs(project);
        var own = $"docs/adr/{packAdrs.Count + 1:0000}-our-own-decision.md";
        Write(own, "# Our own decision\n");
        Git.Commit(project, "our own adr");
        AddBasePack("audit");

        var run = UpgradeFromOld();

        run.ExitCode.ShouldBe(0, run.Error);
        Unmerged().ShouldBeEmpty();
        var after = Adrs(project);
        packAdrs.ShouldBeSubsetOf(after);
        Read(own).ShouldBe("# Our own decision\n");
        after.Except(packAdrs).Except([own]).ShouldHaveSingleItem();
        after.Select(Number).OfType<string>().GroupBy(number => number).Where(group => group.Count() > 1).Select(group => group.Key).ShouldBeEmpty();
    }

    [Fact]
    public void Pack_adrs_an_older_fabric_numbered_move_under_docs_adr_fabric_and_the_projects_own_adrs_stay()
    {
        var (numbered, numberedFabric) = NumberedProject();
        Write(numbered, "docs/adr/0006-our-own-decision.md", "# Our own decision\n");
        Git.Commit(numbered, "our own adr");

        var run = CliRun.Of("upgrade", "--project", numbered, "--from", numberedFabric, "--catalog", Paths.FixtureCatalog, "--packs", newPacks);

        run.ExitCode.ShouldBe(0, run.Error);
        Adrs(numbered).ShouldBe([
            "docs/adr/0006-our-own-decision.md",
            "docs/adr/fabric/backend-api-protocols-grpc.md",
            "docs/adr/fabric/backend-api-protocols-rest.md",
            "docs/adr/fabric/backend-database-postgres.md",
            "docs/adr/fabric/base-core.md",
            "docs/adr/fabric/module-style-ddd.md",
        ]);
        Git.Run(numbered, "ls-files", "-u").ShouldBeEmpty();
        var expected = Fresh();
        expected["docs/adr/0006-our-own-decision.md"] = "# Our own decision\n";
        Tree(numbered).OrderBy(file => file.Key, StringComparer.Ordinal).ShouldBe(expected.OrderBy(file => file.Key, StringComparer.Ordinal));
        run.Output.ShouldContain(
            $"pack ADRs moved under docs/adr/fabric/ (5):{Environment.NewLine}" +
            $"  docs/adr/0001-backend-api-protocols-grpc.md -> docs/adr/fabric/backend-api-protocols-grpc.md{Environment.NewLine}");
        run.Output.ShouldContain("  docs/adr/0004-base-core.md -> docs/adr/fabric/base-core.md");
        run.Output.ShouldContain(
            "  - that the project's own ADRs, docs and code cite the moved pack ADRs by their new names: search for each old file name " +
            "and its number (ADR-NNNN) and point them at the new name under docs/adr/fabric/.");
        run.Output.ShouldNotContain("0006-our-own-decision");
    }

    [Fact]
    public void A_numbered_pack_adr_the_project_edited_is_a_conflict_at_its_old_name_and_the_summary_says_where_the_edits_go()
    {
        var (numbered, numberedFabric) = NumberedProject();
        File.AppendAllText(Path.Combine(numbered, "docs/adr/0003-backend-database-postgres.md"), "Our note.\n");
        Git.Commit(numbered, "our note on the database");

        var run = CliRun.Of("upgrade", "--project", numbered, "--from", numberedFabric, "--catalog", Paths.FixtureCatalog, "--packs", newPacks);

        run.ExitCode.ShouldBe(0, run.Error);
        File.ReadAllText(Path.Combine(numbered, "docs/adr/0003-backend-database-postgres.md")).ShouldContain("Our note.\n");
        File.ReadAllText(Path.Combine(numbered, "docs/adr/fabric/backend-database-postgres.md")).ShouldBe("# ADR: backend.database.postgres\n");
        run.Output.ShouldContain($"  changed by the project, deleted by fabric {Running}: docs/adr/0003-backend-database-postgres.md");
        run.Output.ShouldContain("  docs/adr/0003-backend-database-postgres.md -> docs/adr/fabric/backend-database-postgres.md");
        run.Output.ShouldContain(
            "  - that the project's edits of a moved pack ADR reach its new name: carry them from docs/adr/0003-backend-database-postgres.md " +
            "to docs/adr/fabric/backend-database-postgres.md, then git rm the old file.");
    }

    [Fact]
    public void A_project_recorded_with_a_root_namespace_upgrades_to_exactly_what_this_fabric_writes_fresh_with_it()
    {
        var directory = Path.Combine(root, "namespaced");
        Directory.CreateDirectory(directory);
        var fabric = OldFabric.Create(directory, OldVersion, Paths.FixtureCatalog, oldPacks);
        var namespaced = Path.Combine(directory, "shop");
        Run(fabric, ["new", namespaced, "--namespace", "Acme.Shop", .. NewArguments]);
        foreach (var module in Modules)
        {
            Run(fabric, ["add-module", module, "--project", namespaced]);
        }

        Git.Run(namespaced, "init", "-q");
        Git.Commit(namespaced, "generate with fabric 0.0.1 in Acme.Shop");

        var run = CliRun.Of("upgrade", "--project", namespaced, "--from", fabric, "--catalog", Paths.FixtureCatalog, "--packs", newPacks);

        run.ExitCode.ShouldBe(0, run.Error);
        Git.Run(namespaced, "ls-files", "-u").ShouldBeEmpty();
        var fresh = Path.Combine(root, "fresh-namespaced", "shop");
        CliRun.Of(["new", fresh, "--namespace", "Acme.Shop", .. NewArguments, "--catalog", Paths.FixtureCatalog, "--packs", newPacks]).ExitCode.ShouldBe(0);
        foreach (var module in Modules)
        {
            CliRun.Of("add-module", module, "--project", fresh, "--catalog", Paths.FixtureCatalog, "--packs", newPacks).ExitCode.ShouldBe(0);
        }

        Tree(namespaced).ShouldBe(Tree(fresh));
        File.ReadAllText(Path.Combine(namespaced, "fabric.yaml")).ShouldContain("\nnamespace: Acme.Shop\n");
        File.ReadAllText(Path.Combine(namespaced, ".claude/agents/backend-engineer.md")).ShouldStartWith("# Backend engineer (Acme.Shop)\n");
        run.Output.ShouldNotContain(".claude/agents/backend-engineer.md");
    }

    [Fact]
    public void A_fabric_yaml_without_a_generator_version_is_refused_and_the_project_left_alone()
    {
        Write("fabric.yaml", string.Join('\n', Read("fabric.yaml").Split('\n').Where(line => !line.StartsWith("generator: ", StringComparison.Ordinal))));
        Git.Commit(project, "an old fabric.yaml");
        var head = Git.Run(project, "rev-parse", "HEAD");

        var run = UpgradeFromOld();

        run.ExitCode.ShouldBe(1);
        run.Error.ShouldContain("fabric.yaml records no generator version, so the tree that generated the project cannot be reproduced");
        ShouldBeUntouched(head);
    }

    [Fact]
    public void A_development_version_is_refused_because_it_was_never_published()
    {
        Write("fabric.yaml", Read("fabric.yaml").Replace($"generator: {OldVersion}", "generator: 0.0.1-dev", StringComparison.Ordinal));
        Git.Commit(project, "a development build");
        var head = Git.Run(project, "rev-parse", "HEAD");

        var run = UpgradeFromOld();

        run.ExitCode.ShouldBe(1);
        run.Error.ShouldContain("fabric.yaml was written by fabric 0.0.1-dev, a development build that is never published");
        ShouldBeUntouched(head);
    }

    [Fact]
    public void A_project_a_newer_fabric_wrote_is_refused_instead_of_taken_back_to_this_one()
    {
        var newer = Fabric.Core.Generation.Releases.NextMinor(Running);
        var directory = Path.Combine(root, "newer");
        Directory.CreateDirectory(directory);
        var newerFabric = OldFabric.Create(directory, newer, Paths.FixtureCatalog, oldPacks);
        var written = Path.Combine(directory, "shop");
        Generate(newerFabric, written);
        Git.Run(written, "init", "-q");
        Git.Commit(written, $"generate with fabric {newer}");

        var run = CliRun.Of("upgrade", "--project", written, "--from", newerFabric, "--catalog", Paths.FixtureCatalog, "--packs", newPacks);

        run.ExitCode.ShouldBe(1, run.Output);
        run.Output.ShouldBeEmpty();
        run.Error.ShouldContain($"error: fabric.yaml was written by fabric {newer}, newer than this fabric {Running}; install fabric {newer} or later");
        Git.Run(written, "status", "--porcelain", "--untracked-files=all").ShouldBeEmpty();
    }

    [Fact]
    public void A_newer_development_version_is_refused_as_never_published_not_with_advice_to_install_it()
    {
        var newer = $"{Fabric.Core.Generation.Releases.NextMinor(Running)}-dev";
        Write("fabric.yaml", Read("fabric.yaml").Replace($"generator: {OldVersion}", $"generator: {newer}", StringComparison.Ordinal));
        Git.Commit(project, "a newer development build");
        var head = Git.Run(project, "rev-parse", "HEAD");

        var run = UpgradeFromOld();

        run.ExitCode.ShouldBe(1);
        run.Error.ShouldContain($"fabric.yaml was written by fabric {newer}, a development build that is never published");
        run.Error.ShouldNotContain("install fabric");
        ShouldBeUntouched(head);
    }

    [Fact]
    public void A_catalog_hash_the_recorded_version_does_not_write_is_refused()
    {
        var recorded = Read("fabric.yaml").Split('\n').Single(line => line.StartsWith("catalog: ", StringComparison.Ordinal));
        Write("fabric.yaml", Read("fabric.yaml").Replace(recorded, "catalog: sha256:" + new string('0', 64), StringComparison.Ordinal));
        Git.Commit(project, "another catalog");
        var head = Git.Run(project, "rev-parse", "HEAD");

        var run = UpgradeFromOld();

        run.ExitCode.ShouldBe(1);
        run.Error.ShouldContain($"fabric.yaml records catalog sha256:{new string('0', 64)}, but fabric {OldVersion} writes catalog {recorded["catalog: ".Length..]}");
        ShouldBeUntouched(head);
    }

    [Fact]
    public void An_old_generator_that_is_not_the_recorded_version_is_refused()
    {
        Write("fabric.yaml", Read("fabric.yaml").Replace($"generator: {OldVersion}", "generator: 0.0.2", StringComparison.Ordinal));
        Git.Commit(project, "another version");
        var head = Git.Run(project, "rev-parse", "HEAD");

        var run = UpgradeFromOld();

        run.ExitCode.ShouldBe(1);
        run.Error.ShouldContain($"{oldFabric} is fabric {OldVersion}, but fabric.yaml was written by fabric 0.0.2");
        ShouldBeUntouched(head);
    }

    [Fact]
    public void A_version_that_cannot_be_installed_from_the_feed_is_named_with_the_way_round_it()
    {
        var head = Git.Run(project, "rev-parse", "HEAD");

        var run = Upgrade();

        run.ExitCode.ShouldBe(1);
        run.Error.ShouldContain($"could not install fabric {OldVersion} from https://nuget.pkg.github.com/smartsolutionslab/index.json");
        run.Error.ShouldContain($"--from <path to fabric {OldVersion}>");
        ShouldBeUntouched(head);
    }

    [Fact]
    public void A_project_with_uncommitted_changes_is_refused_and_left_alone()
    {
        Write("README.md", "Not committed.\n");

        var run = UpgradeFromOld();

        run.ExitCode.ShouldBe(1);
        run.Error.ShouldContain("has uncommitted changes; commit or stash them first, so the upgrade is the only change");
        Read("README.md").ShouldBe("Not committed.\n");
    }

    [Fact]
    public void A_project_that_is_not_the_top_of_a_git_repository_is_refused()
    {
        Directory.Delete(Path.Combine(project, ".git"), recursive: true);

        var run = UpgradeFromOld();

        run.ExitCode.ShouldBe(1);
        run.Error.ShouldContain("is not the top of a git repository");
    }
}
