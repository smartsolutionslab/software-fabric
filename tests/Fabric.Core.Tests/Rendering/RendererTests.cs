using Fabric.Core.Catalog;
using Fabric.Core.Choices;
using Fabric.Core.Packs;
using Fabric.Core.Rendering;

namespace Fabric.Core.Tests.Rendering;

public sealed class RendererTests : IDisposable
{
    private readonly string packDirectory = Directory.CreateTempSubdirectory("fabric-render-").FullName;

    public void Dispose() => Directory.Delete(packDirectory, recursive: true);

    private static readonly CatalogModel Catalog = CatalogReader.Read(
        new StringReader("""
            version: 1
            dimensions:
              backend.database: { scope: project, options: { postgres: { tier: supported } } }
              backend.api-protocols: { scope: project, multi: true, options: { rest: { tier: supported }, grpc: { tier: supported } } }
              module.style: { scope: module, options: { ddd: { tier: supported } } }
            """),
        "test.yaml");

    private static readonly ProjectChoices Choices = new(
        new Dictionary<string, IReadOnlyList<string>>
        {
            ["backend.database"] = ["postgres"],
            ["backend.api-protocols"] = ["rest", "grpc"],
        },
        new Dictionary<string, IReadOnlyList<string>> { ["module.style"] = ["ddd"] },
        new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string>>>
        {
            ["billing"] = new Dictionary<string, IReadOnlyList<string>> { ["module.style"] = ["ddd"] },
        });

    private PackManifest Pack(string option, params (string Path, string Content)[] templates)
    {
        foreach (var (path, content) in templates)
        {
            File.WriteAllText(Path.Combine(packDirectory, path), content);
        }

        return new PackManifest(
            option,
            packDirectory,
            [],
            [],
            [],
            new PackAgents("agents.md", new Dictionary<string, string>()),
            "adr.md",
            [new PackGate(GateKind.UnitTest, "renders", null)]);
    }

    private static Composition Compose(
        IReadOnlyList<ComposedFile> files,
        Dictionary<string, IReadOnlyList<SlotEntry>>? slots = null) =>
        new([], files, slots ?? [], []);

    private static ComposedFile Composed(PackManifest pack, string template, string target, string? module = null) =>
        new(pack, new PackFile(template, target, module is not null), target, module);

    private RenderedFile RenderSingle(string template)
    {
        var pack = Pack("base.core", ("t.sbn", template));
        var rendered = Renderer.Render(Catalog, Compose([Composed(pack, "t.sbn", "out.txt")]), Choices, "shop");
        rendered.Errors.ShouldBeEmpty();
        return rendered.Files.ShouldHaveSingleItem();
    }

    private string SingleError(string template)
    {
        var pack = Pack("base.core", ("t.sbn", template));
        var rendered = Renderer.Render(Catalog, Compose([Composed(pack, "t.sbn", "out.txt")]), Choices, "shop");
        rendered.Files.ShouldBeEmpty();
        return rendered.Errors.ShouldHaveSingleItem();
    }

    [Fact]
    public void Renders_project_values()
    {
        RenderSingle("Database: {{ project[\"backend.database\"] }}").Content.ShouldBe("Database: postgres");
    }

    [Fact]
    public void Templates_see_the_projects_settings_by_key()
    {
        var pack = Pack("base.core", ("t.sbn", "deadline={{ settings[\"backend.api-protocols.grpc.deadline-seconds\"] }}"));
        var choices = Choices with { Settings = new Dictionary<string, decimal> { ["backend.api-protocols.grpc.deadline-seconds"] = 2.5m } };

        var rendered = Renderer.Render(Catalog, Compose([Composed(pack, "t.sbn", "out.txt")]), choices, "shop");

        rendered.Errors.ShouldBeEmpty();
        rendered.Files.ShouldHaveSingleItem().Content.ShouldBe("deadline=2.5");
    }

    [Fact]
    public void Templates_see_the_project_s_report_only_rules_and_a_per_module_file_its_module_s()
    {
        var pack = RulesPack();
        var composition = Compose([
            Composed(pack, "t.sbn", "out.txt"),
            Composed(pack, "m.sbn", "billing.txt", module: "billing"),
            Composed(pack, "NamesIdentifiers.cs.sbn", "tests/Rules/NamesIdentifiers.cs"),
            Composed(pack, "HoldsNoPrimitives.cs.sbn", "tests/Rules/BillingHoldsNoPrimitives.cs", module: "billing"),
        ]) with
        {
            ReportOnlyRules = [new ReportOnlyRule("BillingHoldsNoPrimitives", "0.13.0", "billing"), new ReportOnlyRule("NamesIdentifiers", "0.14.0")],
        };

        var rendered = Renderer.Render(Catalog, composition, Choices, "shop");

        rendered.Errors.ShouldBeEmpty();
        rendered.Files.Single(file => file.Path == "out.txt").Content.ShouldBe("NamesIdentifiers=0.14.0;");
        rendered.Files.Single(file => file.Path == "billing.txt").Content.ShouldBe("BillingHoldsNoPrimitives=0.13.0;");
        rendered.ReportOnlyRules.ShouldBe(composition.ReportOnlyRules);
    }

    [Fact]
    public void A_report_only_rule_whose_file_s_condition_is_false_is_neither_seen_by_templates_nor_reported()
    {
        var pack = RulesPack();
        var composition = Compose([
            Composed(pack, "t.sbn", "out.txt"),
            Composed(pack, "NamesIdentifiers.cs.sbn", "tests/Rules/NamesIdentifiers.cs"),
            new ComposedFile(pack, new PackFile("Skipped.cs.sbn", "tests/Rules/Skipped.cs", false, "false"), "tests/Rules/Skipped.cs", null),
        ]) with
        {
            ReportOnlyRules = [new ReportOnlyRule("NamesIdentifiers", "0.14.0"), new ReportOnlyRule("Skipped", "0.14.0")],
        };

        var rendered = Renderer.Render(Catalog, composition, Choices, "shop");

        rendered.Errors.ShouldBeEmpty();
        rendered.Files.Single(file => file.Path == "out.txt").Content.ShouldBe("NamesIdentifiers=0.14.0;");
        rendered.ReportOnlyRules.ShouldBe([new ReportOnlyRule("NamesIdentifiers", "0.14.0")]);
    }

    [Theory]
    [InlineData("object.has_key(slots, \"rules.extras\")")]
    [InlineData("slots[\"rules.extras\"] != \"\"")]
    public void A_report_only_rule_whose_file_s_condition_reads_the_slots_is_reported_when_the_slots_write_it(string condition)
    {
        var pack = RulesPack();
        var contributor = Pack("module.style.ddd", ("extra.sbn", "extra"));
        var composition = Compose(
            [
                Composed(pack, "t.sbn", "out.txt"),
                new ComposedFile(pack, new PackFile("Skipped.cs.sbn", "tests/Rules/Skipped.cs", false, condition), "tests/Rules/Skipped.cs", null),
            ],
            new() { ["rules.extras"] = [new(contributor, new("rules.extras", "extra.sbn", 0))] }) with
        {
            ReportOnlyRules = [new ReportOnlyRule("Skipped", "0.14.0")],
        };

        var rendered = Renderer.Render(Catalog, composition, Choices, "shop");

        rendered.Errors.ShouldBeEmpty();
        rendered.Files.Select(file => file.Path).ShouldContain("tests/Rules/Skipped.cs");
        rendered.Files.Single(file => file.Path == "out.txt").Content.ShouldBe("Skipped=0.14.0;");
        rendered.ReportOnlyRules.ShouldBe([new ReportOnlyRule("Skipped", "0.14.0")]);
    }

    [Fact]
    public void A_rule_file_whose_condition_turns_on_the_report_only_rules_through_a_slot_is_an_error()
    {
        var pack = RulesPack();
        var contributor = Pack("module.style.ddd", ("count.sbn", "{{ report_only_rules.size }}"));
        var composition = Compose(
            [new ComposedFile(pack, new PackFile("Skipped.cs.sbn", "tests/Rules/Skipped.cs", false, "slots[\"rules.count\"] == \"0\""), "tests/Rules/Skipped.cs", null)],
            new() { ["rules.count"] = [new(contributor, new("rules.count", "count.sbn", 0))] }) with
        {
            ReportOnlyRules = [new ReportOnlyRule("Skipped", "0.14.0")],
        };

        var rendered = Renderer.Render(Catalog, composition, Choices, "shop");

        rendered.Files.ShouldBeEmpty();
        rendered.Errors.ShouldHaveSingleItem().ShouldContain("Skipped");
        rendered.Errors.ShouldHaveSingleItem().ShouldContain("report_only_rules");
    }

    private PackManifest RulesPack() =>
        Pack(
            "base.core",
            ("t.sbn", "{{ for rule in report_only_rules }}{{ rule.name }}={{ rule.release }};{{ end }}"),
            ("m.sbn", "{{ for rule in module.report_only_rules }}{{ rule.name }}={{ rule.release }};{{ end }}"),
            ("NamesIdentifiers.cs.sbn", "class NamesIdentifiers;"),
            ("HoldsNoPrimitives.cs.sbn", "class {{ module.namespace }}HoldsNoPrimitives;"),
            ("Skipped.cs.sbn", "class Skipped;")) with
        {
            Gates =
            [
                new(GateKind.ArchitectureTest, "Names identifiers.", "NamesIdentifiers.cs.sbn", "0.14.0"),
                new(GateKind.ArchitectureTest, "Holds no primitives.", "HoldsNoPrimitives.cs.sbn", "0.13.0"),
                new(GateKind.ArchitectureTest, "Skipped.", "Skipped.cs.sbn", "0.14.0"),
            ],
        };

    [Fact]
    public void A_multi_valued_dimension_renders_as_a_list()
    {
        RenderSingle("{{ project[\"backend.api-protocols\"] | array.join \",\" }}").Content.ShouldBe("rest,grpc");
    }

    [Fact]
    public void Module_defaults_and_the_module_list_are_available()
    {
        RenderSingle("{{ module_defaults[\"module.style\"] }} {{ for m in modules }}{{ m.name }}={{ m.values[\"module.style\"] }}{{ end }}")
            .Content.ShouldBe("ddd billing=ddd");
    }

    [Fact]
    public void A_per_module_file_sees_its_module()
    {
        var pack = Pack("module.style.ddd", ("d.sbn", "namespace {{ module.name }}; // {{ module.values[\"module.style\"] }}"));

        var rendered = Renderer.Render(Catalog, Compose([Composed(pack, "d.sbn", "src/billing/Domain.cs", module: "billing")]), Choices, "shop");

        rendered.Files.ShouldHaveSingleItem().Content.ShouldBe("namespace billing; // ddd");
    }

    [Fact]
    public void Slot_contributions_render_in_order_joined_by_newlines()
    {
        var owner = Pack("base.core", ("readme.sbn", "# Readme\n{{ slots[\"readme.sections\"] }}\n"));
        var first = Pack("backend.database.postgres", ("pg.sbn", "## {{ project[\"backend.database\"] }}"));
        var second = Pack("module.style.ddd", ("ddd.sbn", "## DDD"));

        var rendered = Renderer.Render(
            Catalog,
            Compose(
                [Composed(owner, "readme.sbn", "README.md")],
                new() { ["readme.sections"] = [new(first, new("readme.sections", "pg.sbn", 0)), new(second, new("readme.sections", "ddd.sbn", 1))] }),
            Choices,
            "shop");

        rendered.Files.ShouldHaveSingleItem().Content.ShouldBe("# Readme\n## postgres\n## DDD\n");
    }

    [Fact]
    public void An_empty_slot_renders_as_an_empty_string()
    {
        var owner = Pack("base.core", ("readme.sbn", "[{{ slots[\"readme.sections\"] }}]"));

        var rendered = Renderer.Render(Catalog, Compose([Composed(owner, "readme.sbn", "README.md")], new() { ["readme.sections"] = [] }), Choices, "shop");

        rendered.Files.ShouldHaveSingleItem().Content.ShouldBe("[]");
    }

    [Fact]
    public void An_undefined_variable_is_an_error_naming_the_pack_and_template()
    {
        SingleError("{{ projekt }}").ShouldStartWith("base.core: t.sbn: ");
    }

    [Theory]
    [InlineData("{{ date.now }}")]
    [InlineData("{{ timespan.from_days 1 }}")]
    public void Clock_functions_are_not_available(string template)
    {
        SingleError(template).ShouldStartWith("base.core: t.sbn: ");
    }

    /// <summary>Every template shares them, so a template that changed one would change what the next ones see.</summary>
    [Theory]
    [InlineData("{{ string.shout = 'x' }}")]
    [InlineData("{{ array.mine = 1 }}")]
    public void A_template_cannot_change_the_functions_every_template_sees(string template)
    {
        SingleError(template).ShouldStartWith("base.core: t.sbn: ");
    }

    [Fact]
    public void A_template_that_does_not_parse_is_an_error()
    {
        SingleError("{{ if }}").ShouldStartWith("base.core: t.sbn: ");
    }

    [Fact]
    public void Line_endings_are_normalised_to_lf()
    {
        RenderSingle("a\r\nb\r\n").Content.ShouldBe("a\nb\n");
    }

    [Fact]
    public void Files_are_ordered_by_path()
    {
        var pack = Pack("base.core", ("t.sbn", "x"));

        var rendered = Renderer.Render(Catalog, Compose([Composed(pack, "t.sbn", "src/b.txt"), Composed(pack, "t.sbn", "README.md"), Composed(pack, "t.sbn", "src/a.txt")]), Choices, "shop");

        rendered.Files.Select(file => file.Path).ShouldBe(["README.md", "src/a.txt", "src/b.txt"]);
    }

    [Fact]
    public void The_same_input_renders_byte_identical_output()
    {
        var pack = Pack("base.core", ("t.sbn", "{{ for p in project }}{{ p.key }}={{ p.value }}\n{{ end }}"));
        var composition = Compose([Composed(pack, "t.sbn", "out.txt")]);

        var first = Renderer.Render(Catalog, composition, Choices, "shop").Files.ShouldHaveSingleItem().Content;
        var second = Renderer.Render(Catalog, composition, Choices, "shop").Files.ShouldHaveSingleItem().Content;

        second.ShouldBe(first);
        first.ShouldContain("backend.database=postgres");
    }

    [Fact]
    public void Slot_contributions_are_joined_with_the_declared_separator()
    {
        var owner = Pack("base.core", ("pkg.sbn", "{\n{{ slots[\"deps\"] }}\n}"));
        var react = Pack("frontend.framework.react", ("react.sbn", "  \"react\": \"19\""));
        var zod = Pack("frontend.validation.zod", ("zod.sbn", "  \"zod\": \"4\""));

        var rendered = Renderer.Render(
            Catalog,
            new Composition(
                [],
                [Composed(owner, "pkg.sbn", "package.json")],
                new Dictionary<string, IReadOnlyList<SlotEntry>> { ["deps"] = [new(react, new("deps", "react.sbn", 0)), new(zod, new("deps", "zod.sbn", 1))] },
                [],
                new Dictionary<string, string> { ["deps"] = ",\n" }),
            Choices,
            "shop");

        rendered.Files.ShouldHaveSingleItem().Content.ShouldBe("{\n  \"react\": \"19\",\n  \"zod\": \"4\"\n}");
    }

    [Theory]
    [InlineData("")]
    [InlineData(" \n\t\n")]
    public void An_empty_or_whitespace_only_contribution_adds_no_separator(string empty)
    {
        var owner = Pack("base.core", ("pkg.sbn", "[{{ slots[\"deps\"] }}]"));
        var blank = Pack("backend.database.postgres", ("blank.sbn", empty));
        var react = Pack("frontend.framework.react", ("react.sbn", "react"));
        var zod = Pack("frontend.validation.zod", ("zod.sbn", "zod"));

        var rendered = Renderer.Render(
            Catalog,
            new Composition(
                [],
                [Composed(owner, "pkg.sbn", "package.json")],
                new Dictionary<string, IReadOnlyList<SlotEntry>>
                {
                    ["deps"] =
                    [
                        new(blank, new("deps", "blank.sbn", 0)),
                        new(react, new("deps", "react.sbn", 1)),
                        new(blank, new("deps", "blank.sbn", 2)),
                        new(zod, new("deps", "zod.sbn", 3)),
                        new(blank, new("deps", "blank.sbn", 4)),
                    ],
                },
                [],
                new Dictionary<string, string> { ["deps"] = ", " }),
            Choices,
            "shop");

        rendered.Files.ShouldHaveSingleItem().Content.ShouldBe("[react, zod]");
    }

    [Fact]
    public void A_slot_whose_contributions_are_all_empty_renders_as_an_empty_string()
    {
        var owner = Pack("base.core", ("readme.sbn", "[{{ slots[\"readme.sections\"] }}]"));
        var first = Pack("backend.database.postgres", ("empty.sbn", ""));
        var second = Pack("module.style.ddd", ("blank.sbn", "  \n"));

        var rendered = Renderer.Render(
            Catalog,
            Compose(
                [Composed(owner, "readme.sbn", "README.md")],
                new() { ["readme.sections"] = [new(first, new("readme.sections", "empty.sbn", 0)), new(second, new("readme.sections", "blank.sbn", 1))] }),
            Choices,
            "shop");

        rendered.Files.ShouldHaveSingleItem().Content.ShouldBe("[]");
    }

    [Fact]
    public void The_project_name_and_its_namespace_are_available()
    {
        var pack = Pack("base.core", ("t.sbn", "{{ name }} {{ namespace }}"));

        Renderer.Render(Catalog, Compose([Composed(pack, "t.sbn", "out.txt")]), Choices, "smart-shop-2")
            .Files.ShouldHaveSingleItem().Content.ShouldBe("smart-shop-2 SmartShop2");
    }

    [Fact]
    public void A_module_has_a_namespace_too()
    {
        var pack = Pack("module.style.ddd", ("d.sbn", "namespace {{ namespace }}.Modules.{{ module.namespace }};"));

        Renderer.Render(Catalog, Compose([Composed(pack, "d.sbn", "src/billing/Domain.cs", module: "billing")]), Choices, "shop")
            .Files.ShouldHaveSingleItem().Content.ShouldBe("namespace Shop.Modules.Billing;");
    }

    [Fact]
    public void Runs_of_blank_lines_left_by_empty_slots_collapse_to_one()
    {
        var owner = Pack("base.core", ("t.sbn", "a\n\n{{ slots[\"empty\"] }}\n    \n\n{{ slots[\"empty\"] }}\nb\n"));

        var rendered = Renderer.Render(Catalog, Compose([Composed(owner, "t.sbn", "out.txt")], new() { ["empty"] = [] }), Choices, "shop");

        rendered.Files.ShouldHaveSingleItem().Content.ShouldBe("a\n\nb\n");
    }

    [Fact]
    public void Functions_contributed_to_templates_functions_are_available_in_every_template()
    {
        var guards = Pack("backend.guards.ensure-that", ("functions.sbn", "func not_null(name)\n  ret \"Ensure.That(\" + name + \").IsNotNull();\"\nend"));
        var owner = Pack("base.core", ("t.sbn", "{{ not_null \"services\" }}\n"), ("section.sbn", "{{ not_null \"model\" }}"));

        var rendered = Renderer.Render(
            Catalog,
            Compose(
                [Composed(owner, "t.sbn", "a.cs")],
                new()
                {
                    [Composer.TemplateFunctionsSlot] = [new(guards, new(Composer.TemplateFunctionsSlot, "functions.sbn", 0))],
                    ["sections"] = [new(owner, new("sections", "section.sbn", 0))],
                }),
            Choices,
            "shop");

        rendered.Errors.ShouldBeEmpty();
        rendered.Files.ShouldHaveSingleItem().Content.ShouldBe("Ensure.That(services).IsNotNull();\n");
    }

    [Fact]
    public void A_slot_contribution_can_use_the_contributed_functions_too()
    {
        var guards = Pack("backend.guards.ensure-that", ("functions.sbn", "func shout(text)\n  ret text + \"!\"\nend"));
        var owner = Pack("base.core", ("t.sbn", "{{ slots[\"sections\"] }}"), ("section.sbn", "{{ shout \"hi\" }}"));

        var rendered = Renderer.Render(
            Catalog,
            Compose(
                [Composed(owner, "t.sbn", "a.txt")],
                new()
                {
                    [Composer.TemplateFunctionsSlot] = [new(guards, new(Composer.TemplateFunctionsSlot, "functions.sbn", 0))],
                    ["sections"] = [new(owner, new("sections", "section.sbn", 0))],
                }),
            Choices,
            "shop");

        rendered.Files.ShouldHaveSingleItem().Content.ShouldBe("hi!");
    }
    [Fact]
    public void A_file_condition_cannot_call_the_contributed_functions()
    {
        var guards = Pack("backend.guards.ensure-that", ("functions.sbn", "func shout(text)\n  ret text + \"!\"\nend"));
        var owner = Pack("base.core", ("t.sbn", "written"));
        var file = new ComposedFile(owner, new PackFile("t.sbn", "out.txt", PerModule: false, When: "(shout \"hi\") == \"hi!\""), "out.txt", null);

        var rendered = Renderer.Render(
            Catalog,
            Compose([file], new() { [Composer.TemplateFunctionsSlot] = [new(guards, new(Composer.TemplateFunctionsSlot, "functions.sbn", 0))] }),
            Choices,
            "shop");

        rendered.Files.ShouldBeEmpty();
        rendered.Errors.ShouldHaveSingleItem().ShouldStartWith("base.core: t.sbn (out.txt): when '(shout \"hi\") == \"hi!\"': ");
    }

    [Fact]
    public void A_slot_contribution_does_not_see_the_slots()
    {
        var owner = Pack("base.core", ("t.sbn", "{{ slots[\"sections\"] }}"), ("section.sbn", "{{ slots[\"other\"] }}"));

        var rendered = Renderer.Render(
            Catalog,
            Compose(
                [Composed(owner, "t.sbn", "a.txt")],
                new()
                {
                    ["sections"] = [new(owner, new("sections", "section.sbn", 0))],
                    ["other"] = [],
                }),
            Choices,
            "shop");

        rendered.Files.ShouldBeEmpty();
        rendered.Errors.ShouldHaveSingleItem().ShouldStartWith("base.core: section.sbn: ");
    }

    [Theory]
    [InlineData(15)]
    [InlineData(300)]
    public void A_template_may_build_a_list_from_what_every_module_has(int modules)
    {
        // array.add copies the list it adds to, so the iterations Scriban counts grow with the square of the modules (#1089).
        var rendered = RenderWithModules(
            modules,
            "{{ all = []; for m in modules; for part in [\"a\", \"b\", \"c\"]; all = all | array.add (m.name + part); end; end; all | array.size }}");

        rendered.Errors.ShouldBeEmpty();
        rendered.Files.ShouldHaveSingleItem().Content.ShouldBe($"{3 * modules}");
    }

    [Fact]
    public void A_file_with_much_text_for_every_module_is_written_whole()
    {
        var text = new string('x', 10_000);
        var rendered = RenderWithModules(300, $"{{{{ for m in modules }}}}{text}{{{{ end }}}}end");

        rendered.Errors.ShouldBeEmpty();
        var content = rendered.Files.ShouldHaveSingleItem().Content;
        content.Length.ShouldBe(300 * text.Length + 3);
        content.ShouldEndWith("xend");
    }

    [Theory]
    [InlineData("{{ while true }}{{ end }}")]
    [InlineData("{{ while true }}{{ for m in modules }}{{ m.name }}{{ end }}{{ end }}")]
    [InlineData("{{ func again; again; end; again }}")]
    public void A_template_that_never_ends_is_an_error(string template)
    {
        var rendered = RenderWithModules(300, template);

        rendered.Files.ShouldBeEmpty();
        rendered.Errors.ShouldHaveSingleItem().ShouldContain("limit");
    }

    [Fact]
    public void A_file_longer_than_the_limit_is_an_error_and_never_cut_short()
    {
        var text = new string('x', 10_000);

        SingleError($"{{{{ for i in 1..500 }}}}{text}{{{{ end }}}}").ShouldContain("limit", Case.Insensitive);
    }

    private RenderedProject RenderWithModules(int modules, string template)
    {
        var pack = Pack("base.core", ("t.sbn", template));
        var choices = Choices with
        {
            Modules = Enumerable.Range(1, modules).ToDictionary(number => $"module-{number}", _ => Choices.Modules["billing"]),
        };
        return Renderer.Render(Catalog, Compose([Composed(pack, "t.sbn", "out.txt")]), choices, "shop");
    }

    [Theory]
    [InlineData("line one\nline two\n  {{ missing }}\n", "t.sbn(3,6)")]
    [InlineData("line one\nline two\n  {{ end }}\n", "t.sbn(3,8)")]
    [InlineData("{{ missing }}\n", "t.sbn(1,4)")]
    public void An_error_in_a_template_rendered_with_functions_reports_the_template_s_own_line_and_column(string template, string position)
    {
        var guards = Pack(
            "backend.guards.ensure-that",
            ("functions.sbn", "func one(text)\n  ret text\nend\n\nfunc two(text)\n  ret text\nend"));
        var owner = Pack("base.core", ("t.sbn", template));

        var rendered = Renderer.Render(
            Catalog,
            Compose(
                [Composed(owner, "t.sbn", "a.txt")],
                new() { [Composer.TemplateFunctionsSlot] = [new(guards, new(Composer.TemplateFunctionsSlot, "functions.sbn", 0))] }),
            Choices,
            "shop");

        rendered.Errors.ShouldHaveSingleItem().ShouldContain(position);
    }
}
