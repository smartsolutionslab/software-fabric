namespace Fabric.Cli.Tests;

/// <summary>
/// <c>fabric remove-sample</c> (ADR-0029, #927) on a project of the fixture packs, whose crud modules get a sample here:
/// a record, a page that lists it, and a migration for its table. The command merges what this fabric writes without the
/// sample into the project, as <c>fabric change</c> merges a choice, and records it in <c>fabric.yaml</c>.
/// </summary>
public sealed class RemoveSampleCommandTests : IDisposable
{
    private const string Record = "src/billing/Record.txt";

    private const string RecordTest = "tests/billing/RecordTest.txt";

    private const string Page = "src/billing/Page.txt";

    private const string Migration = "src/billing/Migrations/1_CreateRecords.txt";

    private const string Snapshot = "src/billing/Migrations/Snapshot.txt";

    private readonly string root = Directory.CreateTempSubdirectory("fabric-remove-sample-").FullName;

    private readonly string packs;

    private readonly string project;

    public RemoveSampleCommandTests()
    {
        packs = Path.Combine(root, "packs");
        foreach (var file in Directory.EnumerateFiles(Paths.FixturePacks, "*", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(packs, Path.GetRelativePath(Paths.FixturePacks, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }

        AddFile("record.sbn", "A record of {{ module.name }}.\n", "src/{{ module.name }}/Record.txt", "sample: record");
        AddFile("record-test.sbn", "Tests the record.\n", "tests/{{ module.name }}/RecordTest.txt", "sample: record");
        AddFile("migration.sbn", "create table records\n", "src/{{ module.name }}/Migrations/1_CreateRecords.txt", "sample: record, sample-migration: true");
        AddFile("snapshot.sbn", "table records\n", "src/{{ module.name }}/Migrations/Snapshot.txt", "sample: record, sample-migration: true");
        AddFile("note.sbn", "A note.\n", "src/{{ module.name }}/Note.txt", "sample: note");
        AddFile("absent.sbn", "Never written.\n", "src/{{ module.name }}/Absent.txt", "sample: absent, when: 'module.name == \"elsewhere\"'");
        AddFile("page.sbn", "Page\n{{ if module.removed_samples | array.contains \"record\" }}Nothing yet.{{ else }}Lists the records.{{ end }}\nEnd\n", "src/{{ module.name }}/Page.txt", null);

        project = Path.Combine(root, "shop");
        Run("new", project, "--profile", "minimal").ExitCode.ShouldBe(0);
        Commit("generate");
        foreach (var module in new[] { "billing", "shipping" })
        {
            Run("add-module", module, "--set", "module.style=crud", "--project", project).ExitCode.ShouldBe(0);
            Commit($"add {module}");
        }
    }

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Fact]
    public void The_samples_files_go_what_refers_to_it_is_written_without_it_and_fabric_yaml_records_it()
    {
        var run = Remove("billing", "record");

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldStartWith("removed the sample record from shop's module billing; nothing is committed.");
        run.Output.ShouldContain($"  D {Record}");
        run.Output.ShouldContain($"  D {Migration}");
        run.Output.ShouldNotContain("conflict");
        run.Output.ShouldContain("--keep-migration");
        foreach (var path in new[] { Record, RecordTest, Migration, Snapshot })
        {
            Exists(path).ShouldBeFalse(path);
        }

        Read(Page).ShouldBe("Page\nNothing yet.\nEnd\n");
        Exists("src/billing/Note.txt").ShouldBeTrue();
        Exists("src/shipping/Record.txt").ShouldBeTrue();
        Read("src/shipping/Page.txt").ShouldContain("Lists the records.");
        Read("fabric.yaml").ShouldEndWith(
            "modules:\n  billing:\n    module.style: crud\n    removed-samples: [record]\n  shipping:\n    module.style: crud\n");
        Git.Run(project, "ls-files", "-u").ShouldBeEmpty();
    }

    [Fact]
    public void A_second_sample_is_recorded_after_the_first_and_says_nothing_of_a_migration_it_does_not_have()
    {
        Remove("billing", "record").ExitCode.ShouldBe(0);
        Commit("drop the record");

        var run = Remove("billing", "note");

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldNotContain("migration");
        Read("fabric.yaml").ShouldContain("\n    removed-samples: [record, note]\n");
        Exists("src/billing/Note.txt").ShouldBeFalse();
    }

    /// <summary>Work in a sample's file is never deleted silently: git holds the file as a conflict, its content in place.</summary>
    [Fact]
    public void A_sample_file_the_project_edited_stays_with_its_edit_as_a_conflict_the_summary_names()
    {
        Write(Record, Read(Record) + "Our own line.\n");
        Commit("our own line");

        var run = Remove("billing", "record");

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldContain($"changed by the project, deleted by remove-sample billing record: {Record}");
        Read(Record).ShouldEndWith("Our own line.\n");
        Git.Run(project, "ls-files", "-u").ShouldContain(Record);
        Exists(RecordTest).ShouldBeFalse();
    }

    [Fact]
    public void A_sample_the_project_deleted_or_renamed_by_hand_is_recorded_without_a_conflict()
    {
        File.Move(Path.Combine(project, Record), Path.Combine(project, "src/billing/Invoice.txt"));
        File.Delete(Path.Combine(project, RecordTest));
        Directory.Delete(Path.Combine(project, "src/billing/Migrations"), recursive: true);
        Commit("our own record");

        var run = Remove("billing", "record");

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldNotContain("conflict");
        Read("fabric.yaml").ShouldContain("removed-samples: [record]");
        Exists("src/billing/Invoice.txt").ShouldBeTrue();
        Exists(Migration).ShouldBeFalse();
    }

    /// <summary>A database that has the sample's table needs a migration that drops it, which needs the one that made it.</summary>
    [Fact]
    public void With_keep_migration_the_samples_migration_stays_and_the_summary_asks_for_one_that_drops_the_table()
    {
        var run = Remove("billing", "record", "--keep-migration");

        run.ExitCode.ShouldBe(0, run.Error);
        Exists(Record).ShouldBeFalse();
        Read(Migration).ShouldBe("create table records\n");
        Read(Snapshot).ShouldBe("table records\n");
        run.Output.ShouldNotContain($"D {Migration}");
        run.Output.ShouldContain("add the migration that drops the sample's table");
        Read("fabric.yaml").ShouldContain("removed-samples: [record]");
    }

    /// <summary>Later migrations build on the sample's, so deleting it would break them.</summary>
    [Fact]
    public void A_module_with_migrations_of_its_own_keeps_the_samples_without_being_asked()
    {
        Write("src/billing/Migrations/2_CreateInvoices.txt", "create table invoices\n");
        Write(Snapshot, "table records\ntable invoices\n");
        Commit("our own migration");

        var run = Remove("billing", "record");

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldNotContain("conflict");
        Exists(Record).ShouldBeFalse();
        Exists(Migration).ShouldBeTrue();
        Read(Snapshot).ShouldBe("table records\ntable invoices\n");
        run.Output.ShouldContain("the module has migrations of its own");
    }

    /// <summary>Renaming the sample to a record of one's own leaves none of its migration, only the snapshot at the same path.</summary>
    [Fact]
    public void A_module_whose_own_migrations_replaced_the_samples_keeps_them_and_is_not_asked_to_drop_a_table()
    {
        File.Delete(Path.Combine(project, Migration));
        Write("src/billing/Migrations/2_CreateInvoices.txt", "create table invoices\n");
        Write(Snapshot, "table invoices\n");
        Commit("our own migrations");

        var run = Remove("billing", "record");

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldNotContain("conflict");
        run.Output.ShouldNotContain("migration that drops");
        Read(Snapshot).ShouldBe("table invoices\n");
        Exists("src/billing/Migrations/2_CreateInvoices.txt").ShouldBeTrue();
        Exists(Migration).ShouldBeFalse();
    }

    [Theory]
    [InlineData("orders", "record", "fabric.yaml records no module orders")]
    [InlineData("billing", "recrod", "module billing has no sample recrod; it has note, record.")]
    [InlineData("billing", "absent", "module billing has no sample absent; it has note, record.")]
    public void A_module_or_sample_the_project_does_not_have_is_refused_and_the_project_left_untouched(string module, string sample, string refusal)
    {
        RefusedUntouched(Remove(module, sample)).ShouldContain(refusal);
    }

    [Fact]
    public void A_sample_already_removed_is_refused_and_the_project_left_untouched()
    {
        Remove("billing", "record").ExitCode.ShouldBe(0);
        Commit("drop the record");

        RefusedUntouched(Remove("billing", "record")).ShouldContain("fabric.yaml already records that module billing removed the sample record");
    }

    [Fact]
    public void Keep_migration_for_a_sample_without_one_is_refused_and_the_project_left_untouched()
    {
        RefusedUntouched(Remove("billing", "note", "--keep-migration")).ShouldContain("the sample note has no migration to keep");
    }

    [Fact]
    public void Uncommitted_changes_are_refused_and_left_as_they_are()
    {
        Write(Page, "Our page.\n");

        var run = Remove("billing", "record");

        run.ExitCode.ShouldBe(1);
        run.Error.ShouldContain("has uncommitted changes; commit or stash them first");
        Read(Page).ShouldBe("Our page.\n");
        Exists(Record).ShouldBeTrue();
        Read("fabric.yaml").ShouldNotContain("removed-samples");
    }

    [Fact]
    public void A_project_another_fabric_wrote_is_refused_and_left_untouched()
    {
        Write("fabric.yaml", System.Text.RegularExpressions.Regex.Replace(Read("fabric.yaml"), "(?m)^generator: .*$", "generator: 0.1.0"));
        Commit("written by another fabric");

        RefusedUntouched(Remove("billing", "record")).ShouldContain("run fabric upgrade first");
    }

    [Fact]
    public void A_project_a_newer_fabric_wrote_is_refused_with_the_version_to_install_and_left_untouched()
    {
        Write("fabric.yaml", System.Text.RegularExpressions.Regex.Replace(Read("fabric.yaml"), "(?m)^generator: .*$", "generator: 99.0.0"));
        Commit("written by a newer fabric");

        var error = RefusedUntouched(Remove("billing", "record"));

        error.ShouldContain("fabric.yaml was written by fabric 99.0.0, newer than this fabric ");
        error.ShouldContain("; install fabric 99.0.0 or later");
        error.ShouldNotContain("run fabric upgrade first");
    }

    private void AddFile(string template, string content, string target, string? fields)
    {
        var directory = Path.Combine(packs, "module", "style", "crud");
        File.WriteAllText(Path.Combine(directory, "templates", template), content);
        var manifest = Path.Combine(directory, "pack.yaml");
        var entry = $"  - {{ template: templates/{template}, target: \"{target}\", per-module: true{(fields is null ? string.Empty : $", {fields}")} }}\n";
        File.WriteAllText(manifest, File.ReadAllText(manifest).Replace("files:\n", "files:\n" + entry, StringComparison.Ordinal));
    }

    private CliRun Remove(params string[] arguments) => Run(["remove-sample", .. arguments, "--project", project]);

    private CliRun Run(params string[] arguments) => CliRun.Of([.. arguments, "--catalog", Paths.FixtureCatalog, "--packs", packs]);

    private void Commit(string message)
    {
        Git.Run(project, "init", "-q");
        Git.Commit(project, message);
    }

    /// <summary>The run's errors, once it is shown to have failed and to have left the project as it was.</summary>
    private string RefusedUntouched(CliRun run)
    {
        run.ExitCode.ShouldBe(1);
        run.Output.ShouldBeEmpty();
        Git.Run(project, "status", "--porcelain", "--untracked-files=all").ShouldBeEmpty();
        return run.Error;
    }

    private bool Exists(string path) => File.Exists(Path.Combine(project, path));

    private string Read(string path) => File.ReadAllText(Path.Combine(project, path));

    private void Write(string path, string content) => File.WriteAllText(Path.Combine(project, path), content);
}
