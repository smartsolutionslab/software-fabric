using System.Reflection;

namespace Fabric.Cli.Tests;

/// <summary>
/// A generated file the project deleted does not come back under another name without a word (#1095, ADR-0016 D8). "fabric
/// 0.0.1" writes the files of <see cref="OldFiles"/> into every module, this build those of <see cref="NewFiles"/>; the
/// project deletes some of billing's, and shipping keeps its own.
/// </summary>
public sealed class DeletedFileUpgradeTests : IDisposable
{
    private const string OldVersion = "0.0.1";

    private const string Module = "src/{{ module.name }}/";

    /// <summary>A file named after its type, which most of its lines name.</summary>
    private const string RenamedId =
        "public sealed record SampleId\nprivate SampleId(Guid value) => Value = value;\npublic static SampleId New() => new();\n" +
        "public Guid Value { get; }\n";

    private const string RenamedIdentifier =
        "public sealed record SampleIdentifier\nprivate SampleIdentifier(Guid value) => Value = value;\n" +
        "public static SampleIdentifier New() => new();\npublic Guid Value { get; }\npublic bool IsOld => false;\n";

    /// <summary>What a file about the renamed type keeps: the lines that do not name it, a third of the text.</summary>
    private const string Kept = "public void An_identifier_is_never_empty()\nShould.Throw<ArgumentException>(Act);\n";

    private const string TestsOfId = Kept + "SampleId.New().Value.ShouldNotBe(Guid.Empty);\nvar first = SampleId.New();\nvoid Act() => SampleId.From(Guid.Empty);\n";

    private const string TestsOfIdentifier =
        Kept + "SampleIdentifier.New().Value.ShouldNotBe(Guid.Empty);\nvar first = SampleIdentifier.New();\n" +
        "void Act() => SampleIdentifier.From(Guid.Empty);\n";

    private static readonly Dictionary<string, string> OldFiles = new()
    {
        ["samples/SampleId.txt"] = RenamedId,
        ["samples/Sample.txt"] = "A sample.\n",
        ["samples/SampleIdTests.txt"] = TestsOfId,
        ["notes/Long.txt"] = "First of three lines.\nSecond of three lines.\nThird of three lines.\n",
        ["notes/Same.txt"] = "The same text in every module.\n",
        ["parts/Old.txt"] = "Nothing alike.\n",
        ["parts/Stays.txt"] = "A part that stays.\n",
        ["parts/Unchanged.txt"] = "A part nobody changes.\n",
        ["ask/Ask.txt"] = "Ask the model.\n",
    };

    private static readonly Dictionary<string, string> NewFiles = new()
    {
        ["samples/SampleIdentifier.txt"] = RenamedIdentifier,
        ["samples/Sample.txt"] = "A sample.\n",
        ["samples/SampleIdentifierTests.txt"] = TestsOfIdentifier,
        ["texts/Longer.txt"] = "First of three lines.\nSecond of three lines.\nThe third line is another.\n",
        ["texts/Same.txt"] = "The same text in every module.\n",
        ["parts/New.txt"] = "Quite another text.\n",
        ["parts/Stays.txt"] = "A part that stays.\n",
        ["parts/Unchanged.txt"] = "A part nobody changes.\n",
        ["ask/Ask.txt"] = "Ask the model.\n",
        ["ask/Answer.txt"] = "The answer.\n",
        ["ask/deeper/Question.txt"] = "The question.\n",
    };

    private static readonly string Running =
        typeof(FabricCli).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;

    private readonly string root = Directory.CreateTempSubdirectory("fabric-upgrade-deleted-").FullName;

    private readonly string project;

    private readonly string newPacks;

    private readonly string oldFabric;

    public DeletedFileUpgradeTests()
    {
        project = Path.Combine(root, "shop");
        newPacks = Packs("packs", NewFiles);
        oldFabric = OldFabric.Create(root, OldVersion, Paths.FixtureCatalog, Packs("old-packs", OldFiles));
        Run("new", project, "--profile", "minimal");
        Run("add-module", "billing", "--project", project);
        Run("add-module", "shipping", "--project", project);
        Git.Run(project, "init", "-q");
        Git.Commit(project, "generate with fabric 0.0.1");
    }

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Theory]
    [InlineData("samples/SampleId.txt", "samples/SampleIdentifier.txt")]
    [InlineData("samples/SampleIdTests.txt", "samples/SampleIdentifierTests.txt")]
    [InlineData("notes/Long.txt", "texts/Longer.txt")]
    public void A_deleted_file_the_generator_renamed_and_changed_is_a_conflict_at_its_new_name(string old, string renamed)
    {
        Delete(old);

        var output = Upgrade();

        Exists($"src/billing/{renamed}").ShouldBeFalse();
        Stages($"src/billing/{renamed}").ShouldBe(["1", "3"]);
        Stages($"src/billing/{old}").ShouldBeEmpty();
        output.ShouldContain($"  deleted by the project as src/billing/{old}, renamed and changed by fabric {Running}: src/billing/{renamed}\n");
        output.ShouldNotContain($"  A src/billing/{renamed}\n");

        // Shipping deleted nothing, so its rename arrives as any other change.
        output.ShouldContain($"  A src/shipping/{renamed}\n");
        output.ShouldContain($"  D src/shipping/{old}\n");
        Exists($"src/shipping/{renamed}").ShouldBeTrue();
    }

    [Fact]
    public void A_deleted_file_the_generator_only_renamed_stays_deleted_and_the_summary_says_so()
    {
        Delete("notes/Same.txt");

        var output = Upgrade();

        Exists("src/billing/texts/Same.txt").ShouldBeFalse();
        Unmerged().ShouldBeEmpty();
        output.ShouldContain(
            "left out, since the project had deleted them under their old names (1):\n  src/billing/texts/Same.txt, once src/billing/notes/Same.txt\n");
        Exists("src/shipping/texts/Same.txt").ShouldBeTrue();
    }

    [Fact]
    public void A_new_file_beside_a_deleted_one_the_generator_no_longer_writes_arrives_and_is_named()
    {
        Delete("parts/Old.txt");

        var output = Upgrade();

        Exists("src/billing/parts/New.txt").ShouldBeTrue();
        output.ShouldContain("  A src/billing/parts/New.txt\n");
        output.ShouldContain(
            "added beside files the project had deleted; git rm those that belong to what it deleted (1):\n" +
            $"  src/billing/parts/New.txt: the project deleted src/billing/parts/Old.txt, which fabric {Running} no longer writes\n");
    }

    [Fact]
    public void New_files_in_a_folder_the_project_deleted_arrive_and_are_named()
    {
        Delete("ask/Ask.txt");

        var output = Upgrade();

        Exists("src/billing/ask/Answer.txt").ShouldBeTrue();
        output.ShouldContain(
            "added beside files the project had deleted; git rm those that belong to what it deleted (2):\n" +
            "  src/billing/ask/Answer.txt: the project deleted every file of src/billing/ask/\n" +
            "  src/billing/ask/deeper/Question.txt: the project deleted every file of src/billing/ask/\n");
    }

    [Fact]
    public void A_new_file_that_has_nothing_to_do_with_a_deleted_one_arrives_as_any_other()
    {
        Delete("parts/Unchanged.txt");

        var output = Upgrade();

        Unmerged().ShouldBeEmpty();
        Exists("src/billing/parts/New.txt").ShouldBeTrue();
        Exists("src/billing/samples/SampleIdentifier.txt").ShouldBeTrue();
        Exists("src/billing/parts/Unchanged.txt").ShouldBeFalse();
        output.ShouldNotContain("the project had deleted");
    }

    /// <summary>The fixture packs, with <paramref name="files"/> written into every module.</summary>
    private string Packs(string name, Dictionary<string, string> files)
    {
        var packs = Path.Combine(root, name);
        foreach (var file in Directory.EnumerateFiles(Paths.FixturePacks, "*", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(packs, Path.GetRelativePath(Paths.FixturePacks, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }

        var pack = Path.Combine(packs, "module", "style", "ddd");
        var entries = string.Empty;
        foreach (var (path, content) in files)
        {
            var template = path.Replace('/', '-') + ".sbn";
            File.WriteAllText(Path.Combine(pack, "templates", template), content);
            entries += $"  - {{ template: templates/{template}, target: \"{Module}{path}\", per-module: true }}\n";
        }

        var manifest = Path.Combine(pack, "pack.yaml");
        File.WriteAllText(manifest, File.ReadAllText(manifest).Replace("files:\n", "files:\n" + entries, StringComparison.Ordinal));
        return packs;
    }

    private void Delete(string path)
    {
        File.Delete(Path.Combine(project, "src", "billing", path));
        Git.Commit(project, $"delete billing's {path}");
    }

    private string Upgrade()
    {
        var run = CliRun.Of("upgrade", "--project", project, "--from", oldFabric, "--catalog", Paths.FixtureCatalog, "--packs", newPacks);
        run.ExitCode.ShouldBe(0, run.Error);
        return run.Output;
    }

    private void Run(params string[] arguments)
    {
        var (exitCode, output, error) = Programs.Run(oldFabric, root, arguments);
        exitCode.ShouldBe(0, output + error);
    }

    private bool Exists(string path) => File.Exists(Path.Combine(project, path));

    private string Unmerged() => Git.Run(project, "ls-files", "-u");

    /// <summary>The stages git holds for an unmerged path: 1 base, 2 the project, 3 the generator.</summary>
    private List<string> Stages(string path) =>
        [.. Unmerged().Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Where(line => line.EndsWith("\t" + path, StringComparison.Ordinal))
            .Select(line => line.Split('\t')[0].Split(' ')[2])];
}
