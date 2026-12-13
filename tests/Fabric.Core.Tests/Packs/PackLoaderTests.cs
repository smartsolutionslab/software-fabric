using Fabric.Core.Catalog;
using Fabric.Core.Packs;

namespace Fabric.Core.Tests.Packs;

public sealed class PackLoaderTests : IDisposable
{
    private static readonly CatalogModel Catalog = CatalogReader.Read(
        new StringReader("""
            version: 1
            dimensions:
              backend.database:
                scope: project
                default: postgres
                options: { postgres: { tier: supported }, sqlserver: { tier: supported } }
              frontend.ui-library:
                scope: project
                default: shadcn
                options: { shadcn: { tier: supported } }
              frontend.framework:
                scope: project
                role-slots:
                  web.dependencies: { description: "Entries of the app's dependencies.", separator: ",\n" }
                  web.imports: { description: "Import lines of the entry point." }
                options: { react: { tier: supported }, vue: { tier: supported } }
            """),
        "test.yaml");

    private readonly PackFixture packs = new();

    public void Dispose() => packs.Dispose();

    private PackLoadResult Load() => PackLoader.Load(packs.Root, Catalog);

    private string SingleError()
    {
        var result = Load();
        return result.Errors.ShouldHaveSingleItem();
    }

    [Fact]
    public void Loads_a_complete_pack()
    {
        packs.AddDefault("backend.database.postgres");

        var result = Load();

        result.Errors.ShouldBeEmpty();
        var pack = result.Packs["backend.database.postgres"];
        pack.Dimension.ShouldBe("backend.database");
        pack.OptionName.ShouldBe("postgres");
        pack.Directory.ShouldBe(Path.Combine(packs.Root, "backend", "database", "postgres"));
        pack.Files.ShouldHaveSingleItem().ShouldBe(new PackFile("templates/readme.md.sbn", "docs/readme.md", PerModule: false));
        pack.Slots.ShouldHaveSingleItem().ShouldBe(new SlotContribution("base.readme.sections", "templates/section.md.sbn", Order: 10));
        pack.Agents.AgentsMd.ShouldBe("docs/agents.md");
        pack.Agents.Briefs["backend-engineer"].ShouldBe("docs/engineer.md");
        pack.Adr.ShouldBe("docs/adr.md");
        pack.Gates.ShouldHaveSingleItem().Kind.ShouldBe(GateKind.UnitTest);
    }

    private static string FrameworkManifest(string option, string declarations) => $$"""
        option: {{option}}
        files:
          - { template: templates/readme.md.sbn, target: docs/readme.md, per-module: false }
        declares-slots:
        {{declarations}}
        agents:
          agents-md: docs/agents.md
        adr: docs/adr.md
        gates:
          - { kind: unit-test, describes: "The pack renders.", file: templates/gate.cs.sbn }
        """;

    private static readonly string[] FrameworkFiles = ["templates/readme.md.sbn", "docs/agents.md", "docs/adr.md", "templates/gate.cs.sbn"];

    [Fact]
    public void An_option_pack_that_declares_every_role_slot_of_its_dimension_loads()
    {
        packs.Add(
            "frontend.framework.react",
            FrameworkManifest("frontend.framework.react", """
                  - { slot: web.dependencies, description: "React's dependencies.", separator: ",\n" }
                  - { slot: web.imports, description: "Import lines of main.tsx." }
                """),
            FrameworkFiles);

        Load().Errors.ShouldBeEmpty();
    }

    [Fact]
    public void An_option_pack_missing_a_role_slot_of_its_dimension_is_rejected()
    {
        packs.Add(
            "frontend.framework.vue",
            FrameworkManifest("frontend.framework.vue", """
                  - { slot: web.dependencies, description: "Vue's dependencies.", separator: ",\n" }
                """),
            FrameworkFiles);

        SingleError().ShouldEndWith("does not declare the role slot 'web.imports' that every frontend.framework option declares (catalog).");
    }

    [Fact]
    public void A_role_slot_declared_with_another_separator_is_rejected()
    {
        packs.Add(
            "frontend.framework.vue",
            FrameworkManifest("frontend.framework.vue", """
                  - { slot: web.dependencies, description: "Vue's dependencies." }
                  - { slot: web.imports, description: "Import lines of main.ts." }
                """),
            FrameworkFiles);

        SingleError().ShouldEndWith("declares the role slot 'web.dependencies' joined by a newline; the catalog joins it by ',\\n'.");
    }

    // The end-to-end script is the framework's, and the ag-ui pack and the model providers fill its AppHost arguments
    // whichever framework is chosen (#208).
    [Fact]
    public void A_framework_pack_without_the_end_to_end_scripts_apphost_arguments_is_rejected_by_the_repository_catalog()
    {
        packs.Add(
            "frontend.framework.vue",
            FrameworkManifest("frontend.framework.vue", RepositoryFrameworkRoleSlots(apphostArgumentsDeclared: false)),
            FrameworkFiles);

        PackLoader.Load(packs.Root, RepositoryCatalog).Errors.ShouldHaveSingleItem()
            .ShouldEndWith("does not declare the role slot 'e2e.apphost-arguments' that every frontend.framework option declares (catalog).");
    }

    [Fact]
    public void The_end_to_end_scripts_apphost_arguments_are_joined_by_a_space_in_the_repository_catalog()
    {
        packs.Add(
            "frontend.framework.vue",
            FrameworkManifest("frontend.framework.vue", RepositoryFrameworkRoleSlots(apphostArgumentsDeclared: true)),
            FrameworkFiles);

        PackLoader.Load(packs.Root, RepositoryCatalog).Errors.ShouldHaveSingleItem()
            .ShouldEndWith("declares the role slot 'e2e.apphost-arguments' joined by a newline; the catalog joins it by ' '.");
    }

    // The workspace's package list belongs to whichever workspace tool is chosen; the architecture and design-system
    // packs fill it with pnpm-workspaces and with nx alike (#283).
    [Fact]
    public void A_workspace_pack_without_the_workspace_packages_slot_is_rejected_by_the_repository_catalog()
    {
        packs.Add(
            "frontend.workspace.nx",
            FrameworkManifest("frontend.workspace.nx", Declaration("web.workspace-files", separator: null) + "\n" + Declaration("web.pnpm-overrides", ",\n")),
            FrameworkFiles);

        PackLoader.Load(packs.Root, RepositoryCatalog).Errors.ShouldHaveSingleItem()
            .ShouldEndWith("does not declare the role slot 'web.workspace-packages' that every frontend.workspace option declares (catalog).");
    }

    // pnpm reads overrides only from the workspace root, which the workspace tool owns; a pack pinning a transitive
    // dependency fills them whichever tool is chosen (#569).
    [Fact]
    public void A_workspace_pack_without_the_pnpm_overrides_slot_is_rejected_by_the_repository_catalog()
    {
        packs.Add(
            "frontend.workspace.nx",
            FrameworkManifest("frontend.workspace.nx", Declaration("web.workspace-packages", separator: null)),
            FrameworkFiles);

        PackLoader.Load(packs.Root, RepositoryCatalog).Errors.ShouldHaveSingleItem()
            .ShouldEndWith("does not declare the role slot 'web.pnpm-overrides' that every frontend.workspace option declares (catalog).");
    }

    private static readonly CatalogModel RepositoryCatalog = CatalogReader.ReadFile(RepositoryRoot.File("catalog", "catalog.yaml"));

    /// <summary>
    /// The repository catalog's role slots of frontend.framework as a pack declares them, but e2e.apphost-arguments
    /// with no separator, a newline, when <paramref name="apphostArgumentsDeclared"/>, or not at all.
    /// </summary>
    private static string RepositoryFrameworkRoleSlots(bool apphostArgumentsDeclared)
    {
        List<string> declarations = [];
        foreach (var role in RepositoryCatalog.Dimensions["frontend.framework"].RoleSlots.Values.Where(role => role.Slot != "e2e.apphost-arguments"))
        {
            declarations.Add(Declaration(role.Slot, role.Separator));
        }

        if (apphostArgumentsDeclared)
        {
            declarations.Add(Declaration("e2e.apphost-arguments", separator: null));
        }

        return string.Join("\n", declarations);
    }

    // A JSON string is a YAML double-quoted scalar.
    private static string Declaration(string slot, string? separator) =>
        $"  - {{ slot: {slot}, description: \"The slot.\"{(separator is null ? string.Empty : $", separator: {System.Text.Json.JsonSerializer.Serialize(separator)}")} }}";

    [Fact]
    public void Packs_are_keyed_by_option_and_ordered_by_it()
    {
        packs.AddDefault("frontend.ui-library.shadcn").AddDefault("backend.database.sqlserver").AddDefault("backend.database.postgres");

        Load().Packs.Keys.ShouldBe(["backend.database.postgres", "backend.database.sqlserver", "frontend.ui-library.shadcn"]);
    }

    [Fact]
    public void Reads_declared_slots_with_their_cardinality()
    {
        packs.Add(
            "base.core",
            PackFixture.DefaultManifest("base.core") + """

                declares-slots:
                  - { slot: base.readme.sections, description: "Sections of the README.", cardinality: zero-or-more }
                  - { slot: apphost.database, description: "The database resource.", cardinality: exactly-one }
                """,
            PackFixture.DefaultFiles);

        var declared = Load().Packs["base.core"].DeclaredSlots;

        declared.Select(slot => slot.Cardinality).ShouldBe([SlotCardinality.ZeroOrMore, SlotCardinality.ExactlyOne]);
    }

    [Fact]
    public void A_base_pack_needs_no_catalog_option()
    {
        packs.AddDefault("base.core");

        Load().Errors.ShouldBeEmpty();
    }

    [Fact]
    public void Rejects_a_pack_without_a_gate()
    {
        packs.Add(
            "backend.database.postgres",
            PackFixture.DefaultManifest("backend.database.postgres").Replace(
                """
                gates:
                  - { kind: unit-test, describes: "The pack renders.", file: templates/gate.cs.sbn }
                """,
                "gates: []",
                StringComparison.Ordinal),
            PackFixture.DefaultFiles);

        SingleError().ShouldStartWith("backend/database/postgres/pack.yaml: /gates:");
    }

    [Fact]
    public void Rejects_a_pack_without_files()
    {
        packs.Add(
            "backend.database.postgres",
            PackFixture.DefaultManifest("backend.database.postgres").Replace(
                """
                files:
                  - { template: templates/readme.md.sbn, target: docs/readme.md, per-module: false }

                """,
                string.Empty,
                StringComparison.Ordinal),
            PackFixture.DefaultFiles);

        SingleError().ShouldContain("files");
    }

    [Fact]
    public void A_pack_that_only_fills_slots_writes_files_as_an_empty_list()
    {
        packs.Add(
            "backend.database.postgres",
            PackFixture.DefaultManifest("backend.database.postgres").Replace(
                "  - { template: templates/readme.md.sbn, target: docs/readme.md, per-module: false }\n",
                string.Empty,
                StringComparison.Ordinal).Replace("files:\n", "files: []\n", StringComparison.Ordinal),
            PackFixture.DefaultFiles);

        Load().Errors.ShouldBeEmpty();
    }

    [Fact]
    public void Rejects_a_pack_without_an_adr()
    {
        packs.Add(
            "backend.database.postgres",
            PackFixture.DefaultManifest("backend.database.postgres").Replace("adr: docs/adr.md\n", string.Empty, StringComparison.Ordinal),
            PackFixture.DefaultFiles);

        SingleError().ShouldContain("adr");
    }

    [Fact]
    public void Rejects_an_unknown_field()
    {
        packs.Add(
            "backend.database.postgres",
            PackFixture.DefaultManifest("backend.database.postgres") + "\ncolour: red\n",
            PackFixture.DefaultFiles);

        SingleError().ShouldContain("colour");
    }

    [Fact]
    public void Rejects_a_gate_of_unknown_kind()
    {
        packs.Add(
            "backend.database.postgres",
            PackFixture.DefaultManifest("backend.database.postgres").Replace("kind: unit-test", "kind: vibe-check", StringComparison.Ordinal),
            PackFixture.DefaultFiles);

        SingleError().ShouldStartWith("backend/database/postgres/pack.yaml: /gates/0/kind:");
    }

    private const string RuleManifest = """
        option: backend.database.postgres
        files:
          - { template: templates/readme.md.sbn, target: docs/readme.md }
          - { template: templates/HoldsNoPrimitives.cs.sbn, target: tests/Architecture.Tests/Rules/HoldsNoPrimitives.cs }
        agents:
          agents-md: docs/agents.md
        adr: docs/adr.md
        gates:
          - { kind: architecture-test, describes: "Holds no primitives.", file: templates/HoldsNoPrimitives.cs.sbn, enforced-from: 0.13.0 }
        """;

    private static readonly string[] RuleFiles = ["templates/readme.md.sbn", "templates/HoldsNoPrimitives.cs.sbn", "templates/Other.cs.sbn", "docs/agents.md", "docs/adr.md"];

    [Fact]
    public void Reads_the_release_an_architecture_rule_is_enforced_from()
    {
        packs.Add("backend.database.postgres", RuleManifest, RuleFiles);

        var result = Load();

        result.Errors.ShouldBeEmpty();
        result.Packs["backend.database.postgres"].Gates.ShouldHaveSingleItem().EnforcedFrom.ShouldBe("0.13.0");
    }

    [Theory]
    [InlineData("0.13")]
    [InlineData("0.13.1")]
    [InlineData("v0.13.0")]
    [InlineData("0.13.0-dev")]
    public void Rejects_an_enforced_from_that_is_not_a_minor_release(string release)
    {
        packs.Add("backend.database.postgres", RuleManifest.Replace("enforced-from: 0.13.0", $"enforced-from: \"{release}\"", StringComparison.Ordinal), RuleFiles);

        var error = SingleError();
        error.ShouldStartWith("backend/database/postgres/pack.yaml: /gates/0/enforced-from:");
        error.ShouldContain("regular expression");
    }

    [Fact]
    public void Rejects_enforced_from_on_a_gate_that_is_not_an_architecture_test()
    {
        packs.Add("backend.database.postgres", RuleManifest.Replace("kind: architecture-test", "kind: unit-test", StringComparison.Ordinal), RuleFiles);

        SingleError().ShouldBe(
            "backend/database/postgres/pack.yaml: gate 'Holds no primitives.' has enforced-from, which only an architecture-test gate " +
            "whose file the pack renders to a .cs file may have (ADR-0021).");
    }

    [Fact]
    public void Rejects_enforced_from_on_a_gate_whose_file_the_pack_does_not_render()
    {
        packs.Add("backend.database.postgres", RuleManifest.Replace("file: templates/HoldsNoPrimitives.cs.sbn", "file: templates/Other.cs.sbn", StringComparison.Ordinal), RuleFiles);

        SingleError().ShouldBe(
            "backend/database/postgres/pack.yaml: gate 'Holds no primitives.' has enforced-from, which only an architecture-test gate " +
            "whose file the pack renders to a .cs file may have (ADR-0021).");
    }

    [Fact]
    public void Rejects_enforced_from_on_a_gate_without_a_file()
    {
        packs.Add("backend.database.postgres", RuleManifest.Replace(" file: templates/HoldsNoPrimitives.cs.sbn,", string.Empty, StringComparison.Ordinal), RuleFiles);

        SingleError().ShouldBe(
            "backend/database/postgres/pack.yaml: gate 'Holds no primitives.' has enforced-from, which only an architecture-test gate " +
            "whose file the pack renders to a .cs file may have (ADR-0021).");
    }

    [Fact]
    public void Loads_an_end_to_end_gate()
    {
        packs.Add(
            "backend.database.postgres",
            PackFixture.DefaultManifest("backend.database.postgres").Replace("kind: unit-test", "kind: end-to-end-test", StringComparison.Ordinal),
            PackFixture.DefaultFiles);

        var result = Load();

        result.Errors.ShouldBeEmpty();
        result.Packs["backend.database.postgres"].Gates.ShouldHaveSingleItem().Kind.ShouldBe(GateKind.EndToEndTest);
    }

    [Fact]
    public void Rejects_a_value_of_the_wrong_type()
    {
        packs.Add(
            "backend.database.postgres",
            PackFixture.DefaultManifest("backend.database.postgres").Replace("order: 10", "order: \"10\"", StringComparison.Ordinal),
            PackFixture.DefaultFiles);

        SingleError().ShouldStartWith("backend/database/postgres/pack.yaml: /slots/0/order:");
    }

    [Fact]
    public void Rejects_a_referenced_file_that_does_not_exist()
    {
        packs.Add("backend.database.postgres", PackFixture.DefaultManifest("backend.database.postgres"), [.. PackFixture.DefaultFiles.Where(file => file != "docs/adr.md")]);

        SingleError().ShouldBe("backend/database/postgres/pack.yaml: 'docs/adr.md' does not exist in the pack.");
    }

    [Fact]
    public void Rejects_a_path_that_leaves_the_pack_directory()
    {
        packs.Add(
            "backend.database.postgres",
            PackFixture.DefaultManifest("backend.database.postgres").Replace("adr: docs/adr.md", "adr: ../../shared/adr.md", StringComparison.Ordinal),
            PackFixture.DefaultFiles);

        SingleError().ShouldBe("backend/database/postgres/pack.yaml: '../../shared/adr.md' points outside the pack.");
    }

    [Fact]
    public void Rejects_an_option_that_does_not_match_its_directory()
    {
        packs.AddAt(["backend", "database", "postgres"], PackFixture.DefaultManifest("backend.database.sqlserver"), PackFixture.DefaultFiles);

        SingleError().ShouldBe("backend/database/postgres/pack.yaml: declares option 'backend.database.sqlserver', but its directory says 'backend.database.postgres'.");
    }

    [Fact]
    public void Rejects_a_pack_for_an_option_not_in_the_catalog()
    {
        packs.AddDefault("backend.database.oracle");

        SingleError().ShouldBe("backend/database/oracle/pack.yaml: 'oracle' is not an option of backend.database in the catalog.");
    }

    [Fact]
    public void Reports_every_broken_pack_not_only_the_first()
    {
        packs.AddDefault("backend.database.oracle").AddDefault("frontend.ui-library.mui");

        Load().Errors.Count.ShouldBe(2);
    }

    [Fact]
    public void A_relative_packs_directory_loads_like_an_absolute_one()
    {
        packs.AddDefault("backend.database.postgres");
        var relative = Path.GetRelativePath(Environment.CurrentDirectory, packs.Root);

        var result = PackLoader.Load(relative, Catalog);

        result.Errors.ShouldBeEmpty();
        result.Packs["backend.database.postgres"].Directory.ShouldBe(Path.Combine(packs.Root, "backend", "database", "postgres"));
    }
}
