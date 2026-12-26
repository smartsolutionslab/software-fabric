namespace Fabric.Cli.Tests;

/// <summary>
/// <c>fabric change --module</c> on the modules a pack brings (ADR-0016 C4, #1056): the pack's choices are the module's
/// starting point, so it makes the same transitions as a module of the project's own, and a project so changed takes every
/// later change, module and upgrade.
/// </summary>
public sealed class ChangeBroughtModuleCommandTests : IDisposable
{
    private const string OldVersion = "0.0.1";

    private static readonly string[] ToStrictDdd = ["--set", "module.style=ddd", "--set", "module.ddd-depth=strict"];

    private readonly string root = Directory.CreateTempSubdirectory("fabric-change-brought-").FullName;

    private readonly string project;

    private readonly string oldFabric;

    public ChangeBroughtModuleCommandTests()
    {
        project = Path.Combine(root, "shop");
        oldFabric = OldFabric.Create(root, OldVersion, Paths.RepositoryCatalog, Paths.RepositoryPacks);
        Fabric([
            "new",
            project,
            "--profile",
            "lean-crud",
            "--set",
            "backend.llm=anthropic",
            "--set",
            "backend.llm.agents=agent-framework",
            "--set",
            "frontend.agent-ui=ag-ui",
            "--set",
            "backend.authorization=roles",
            "--set",
            "frontend.dashboards=user-editable",
        ]).ExitCode.ShouldBe(0);
        Git.Run(project, "init", "-q");
        Git.Commit(project, "generate");
    }

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Theory]
    [InlineData("assistant", "Assistant")]
    [InlineData("dashboards", "Dashboards")]
    public void A_module_a_pack_brings_changes_to_strict_ddd_with_the_summary_of_any_module(string module, string name)
    {
        var oldRule = $"tests/Architecture.Tests/Rules/{name}EntitiesKnowNoPersistence.cs";
        var newRule = $"tests/Architecture.Tests/Rules/{name}HoldsNoPrimitives.cs";

        var run = Change(["--module", module, .. ToStrictDdd]);

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldStartWith(
            $"changed shop's module {module}: module.style from crud to ddd, module.ddd-depth from nothing to strict; nothing is committed.");
        run.Output.ShouldContain($"  D {oldRule}");
        run.Output.ShouldContain($"  A {newRule}");
        run.Output.ShouldContain($"that the code of module {module} is migrated to its new choices (ADR-0016 C4)");
        run.Output.ShouldNotContain("conflicts to resolve");
        Read("fabric.yaml").ShouldContain(
            $"\n  {module}:\n    module.style: ddd\n    module.ddd-depth: strict\n    module.cqrs: logical\n", Case.Sensitive);
    }

    [Fact]
    public void A_file_of_the_packs_the_project_edited_is_a_conflict_where_the_new_style_changes_it()
    {
        const string CountWords = "src/Modules/Assistant/Assistant.Application/Queries/CountWords/CountWords.cs";
        const string OldRule = "tests/Architecture.Tests/Rules/AssistantEntitiesKnowNoPersistence.cs";
        Write(CountWords, Read(CountWords).Replace("(string Text)", "(string Text, string Language)", StringComparison.Ordinal));
        Write(OldRule, Read(OldRule) + "// Our own note.\n");
        Git.Commit(project, "our own edits");

        var run = Change(["--module", "assistant", .. ToStrictDdd]);

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldContain($"  both changed: {CountWords}");
        run.Output.ShouldContain($"  changed by the project, deleted by module.style=ddd module.ddd-depth=strict: {OldRule}");
    }

    [Fact]
    public void A_project_whose_brought_modules_changed_takes_a_later_change_and_a_new_module()
    {
        ChangeBoth();

        var change = Change("--set", "frontend.color-scheme=orange");
        change.ExitCode.ShouldBe(0, change.Error);
        change.Output.ShouldNotContain("src/Modules/");
        Git.Commit(project, "orange");
        var addition = Fabric("add-module", "orders", "--project", project);
        addition.ExitCode.ShouldBe(0, addition.Error);
        Git.Commit(project, "add orders");

        Read("fabric.yaml").ShouldContain("\n  assistant:\n    module.style: ddd\n    module.ddd-depth: strict\n", Case.Sensitive);
        Read("fabric.yaml").ShouldContain("\n  dashboards:\n    module.style: ddd\n    module.ddd-depth: strict\n", Case.Sensitive);
    }

    [Fact]
    public void A_brought_module_changes_one_transition_after_another()
    {
        Change("--module", "assistant", "--set", "module.style=ddd").ExitCode.ShouldBe(0);
        Read("fabric.yaml").ShouldContain("\n  assistant:\n    module.style: ddd\n    module.ddd-depth: light\n", Case.Sensitive);
        Git.Commit(project, "assistant to ddd");

        var run = Change("--module", "assistant", "--set", "module.ddd-depth=strict");

        run.ExitCode.ShouldBe(0, run.Error);
        Read("fabric.yaml").ShouldContain("\n  assistant:\n    module.style: ddd\n    module.ddd-depth: strict\n", Case.Sensitive);
    }

    /// <summary>
    /// The old fabric brings the modules as the packs start them, so it has to change them before what it wrote is the
    /// merge base: an unedited project, on the same packs, then has nothing to take but its version.
    /// </summary>
    [Fact]
    public void A_project_whose_brought_modules_changed_upgrades_from_the_tree_it_has()
    {
        ChangeBoth();
        Write("fabric.yaml", System.Text.RegularExpressions.Regex.Replace(Read("fabric.yaml"), "(?m)^generator: .*$", $"generator: {OldVersion}"));
        Git.Commit(project, "as fabric 0.0.1 wrote it");

        var run = Fabric("upgrade", "--project", project, "--from", oldFabric);

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldContain("(1):\n  M fabric.yaml\n");
        run.Output.ShouldNotContain("conflicts to resolve");
        Git.Run(project, "status", "--porcelain").Trim().ShouldBe("M  fabric.yaml");
    }

    [Theory]
    [InlineData("assistant")]
    [InlineData("dashboards")]
    public void A_transition_the_catalog_does_not_list_is_refused_and_the_project_left_untouched(string module)
    {
        var run = Change("--module", module, "--set", "module.style=event-sourced");

        run.ExitCode.ShouldBe(1);
        run.Error.ShouldContain("module.style cannot change from crud to event-sourced: the catalog lists no such transition (ADR-0016 C4).");
        Git.Run(project, "status", "--porcelain", "--untracked-files=all").ShouldBeEmpty();
    }

    private void ChangeBoth()
    {
        foreach (var module in new[] { "assistant", "dashboards" })
        {
            var run = Change(["--module", module, .. ToStrictDdd]);
            run.ExitCode.ShouldBe(0, run.Error);
            Git.Commit(project, $"{module} to strict ddd");
        }
    }

    private CliRun Change(params string[] arguments) => Fabric(["change", "--project", project, .. arguments]);

    private static CliRun Fabric(params string[] arguments) =>
        CliRun.Of([.. arguments, "--catalog", Paths.RepositoryCatalog, "--packs", Paths.RepositoryPacks]);

    private string Read(string path) => File.ReadAllText(Path.Combine(project, path));

    private void Write(string path, string content) => File.WriteAllText(Path.Combine(project, path), content);
}
