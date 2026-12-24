namespace Fabric.Packs.Tests;

/// <summary>
/// A pull request runs the tests its change can alter (#987, rule 5). build/test-select.sh places each changed path:
/// documentation selects nothing, a test class's file selects that class and every class whose source names it, an
/// option's pack selects the classes the pack record says used it, and anything else, or anything the record cannot
/// answer, selects everything. A changed test class also selects the classes that read the test sources themselves,
/// by a glob of C# sources, or the test assembly, taken through one of its own test classes.
/// Each case runs the script on a small tree of its own, but the last ones, which ask about this repository's guards.
/// </summary>
public sealed class TestSelectTests : IDisposable
{
    private const string A = "Fabric.Packs.Tests.ATests";
    private const string B = "Fabric.Packs.Tests.BTests";
    private const string C = "Fabric.Packs.Tests.CTests";
    private const string Scan = "Fabric.Packs.Tests.ScanTests";
    private const string Guard = "Fabric.Packs.Tests.GuardTests";
    private const string Inputs = "1111111111111111111111111111111111111111111111111111111111111111";
    private const string StaleRecord = "everything the pack record is missing or of another state of the repository";

    private readonly string work = Directory.CreateTempSubdirectory("fabric-select-").FullName;
    private readonly string tree;

    public TestSelectTests()
    {
        tree = Path.Combine(work, "tree");
        WriteTree("packs/backend/x/pack.yaml", "option: backend.x\n");
        WriteTree("packs/backend/x/t", "a template\n");
        WriteTree("packs/base/core/pack.yaml", "option: base.core\n");
        WriteTree("packs/base/core/t", "a template\n");
        WriteTree("packs/stray.txt", "in no pack\n");
        WriteTree("tests/Fabric.Packs.Tests/ATests.cs", "public sealed class ATests\n{\n    [Fact]\n    public void It_runs() => Helper.Help();\n}\n");
        WriteTree("tests/Fabric.Packs.Tests/BTests.cs", "public sealed class BTests\n{\n    [Theory]\n    [InlineData(1)]\n    public void It_runs(int count) => ATests.Shared(count);\n}\n");
        WriteTree("tests/Fabric.Packs.Tests/CTests.cs", "public sealed class CTests\n{\n    [Fact]\n    public void It_runs() => Helper.Help();\n}\n");
        WriteTree("tests/Fabric.Packs.Tests/Helper.cs", "internal static class Helper\n{\n    public static void Help()\n    {\n    }\n}\n");
    }

    public void Dispose() => Directory.Delete(work, recursive: true);

    [Fact]
    public void Documentation_and_a_Markdown_file_at_the_root_select_nothing()
    {
        var (exitCode, lines, errors) = Select(Changed("docs/a.md", "README.md"), Record(Inputs), "--inputs", Inputs);

        exitCode.ShouldBe(0, errors);
        lines.Length.ShouldBe(1, string.Join('\n', lines));
        lines[0].ShouldStartWith("nothing ", Case.Sensitive, errors);
    }

    [Fact]
    public void A_changed_test_class_selects_itself_and_the_classes_whose_source_names_it()
    {
        var (exitCode, lines, errors) = Select(Changed("tests/Fabric.Packs.Tests/ATests.cs"), Record(Inputs), "--inputs", Inputs);

        exitCode.ShouldBe(0, errors);
        lines[0].ShouldStartWith("selected ", Case.Sensitive, errors);
        lines[0].ShouldContain("ATests", Case.Sensitive, "the reason names the changed file.");
        lines[1..].ShouldBe([A, B]);
    }

    [Fact]
    public void A_class_that_names_a_class_that_names_the_changed_one_is_selected_too()
    {
        WriteTree("tests/Fabric.Packs.Tests/DTests.cs", "public sealed class DTests\n{\n    [Fact]\n    public void It_runs() => new BTests().It_runs(2);\n}\n");

        var (exitCode, lines, errors) = Select(Changed("tests/Fabric.Packs.Tests/ATests.cs"), Record(Inputs), "--inputs", Inputs);

        exitCode.ShouldBe(0, errors);
        lines[0].ShouldStartWith("selected ", Case.Sensitive, errors);
        lines[1..].ShouldBe([A, B, "Fabric.Packs.Tests.DTests"]);
    }

    [Fact]
    public void A_class_named_only_as_part_of_another_word_is_not_a_namer()
    {
        WriteTree("tests/Fabric.Packs.Tests/DTests.cs", "public sealed class DTests\n{\n    [Fact]\n    public void It_runs() => SeparATests.Run();\n}\n");

        var (exitCode, lines, errors) = Select(Changed("tests/Fabric.Packs.Tests/ATests.cs"), Record(Inputs), "--inputs", Inputs);

        exitCode.ShouldBe(0, errors);
        lines[1..].ShouldBe([A, B]);
    }

    [Fact]
    public void A_changed_test_class_also_selects_the_classes_that_read_the_test_sources()
    {
        // A guard that scans every source of the project can be altered by any of them; it is known by the pattern it
        // scans with, the string *.cs in double quotes. A class that only mentions the pattern outside a string is not one.
        WriteScanner();
        WriteTree("tests/Fabric.Packs.Tests/GlobTests.cs", "public sealed class GlobTests\n{\n    // Reads *.cs files of '*.cs' kind.\n    [Fact]\n    public void It_runs() => Helper.Help();\n}\n");
        WriteTree("tests/Fabric.Packs.Tests/Scanner.cs", "internal static class Scanner\n{\n    public const string Pattern = \"*.cs\";\n}\n");

        var (exitCode, lines, errors) = Select(Changed("tests/Fabric.Packs.Tests/ATests.cs"), Record(Inputs), "--inputs", Inputs);

        exitCode.ShouldBe(0, errors);
        lines[0].ShouldStartWith("selected ", Case.Sensitive, errors);
        lines[1..].ShouldBe([A, B, Scan]);
    }

    [Fact]
    public void A_deleted_test_class_also_selects_the_classes_that_read_the_test_sources()
    {
        WriteScanner();
        File.Delete(Path.Combine(tree, "tests", "Fabric.Packs.Tests", "ATests.cs"));

        var (exitCode, lines, errors) = Select(Changed("tests/Fabric.Packs.Tests/ATests.cs"), Record(Inputs), "--inputs", Inputs);

        exitCode.ShouldBe(0, errors);
        lines[1..].ShouldBe([B, Scan]);
    }

    [Fact]
    public void A_changed_test_class_no_other_names_still_selects_the_classes_that_read_the_test_sources()
    {
        WriteScanner();

        var (exitCode, lines, errors) = Select(Changed("tests/Fabric.Packs.Tests/CTests.cs", "docs/a.md"), Record(Inputs), "--inputs", Inputs);

        exitCode.ShouldBe(0, errors);
        lines[1..].ShouldBe([C, Scan]);
    }

    [Fact]
    public void A_change_to_documentation_alone_does_not_select_the_classes_that_read_the_test_sources()
    {
        WriteScanner();

        var (exitCode, lines, errors) = Select(Changed("docs/a.md", "README.md"), Record(Inputs), "--inputs", Inputs);

        exitCode.ShouldBe(0, errors);
        lines.Length.ShouldBe(1, string.Join('\n', lines));
        lines[0].ShouldStartWith("nothing ", Case.Sensitive, errors);
    }

    [Fact]
    public void A_changed_pack_alone_does_not_select_the_classes_that_read_the_test_sources()
    {
        WriteScanner();
        var record = Record(Inputs, $"{A}\tbackend.x", $"{B}\t*", $"{C}\t", $"{Scan}\tbackend.y");

        var (exitCode, lines, errors) = Select(Changed("packs/backend/x/t", "docs/a.md"), record, "--inputs", Inputs);

        exitCode.ShouldBe(0, errors);
        lines[0].ShouldStartWith("selected ", Case.Sensitive, errors);
        lines[1..].ShouldBe([A, B], "no test source changed, so a class that reads them is selected only by the packs it used.");
    }

    [Theory]
    [InlineData("Tests.cs")]
    [InlineData(".Tests.cs")]
    [InlineData("V2.g.cs")]
    public void A_changed_test_class_also_selects_the_classes_that_read_the_sources_with_another_pattern_of_CSharp_files(string ending)
    {
        // TestSplitTests lists the test classes' files by the end of their names: a guard is known by any double-quoted
        // glob of C# sources, an asterisk, then letters, digits and dots, then .cs.
        WriteGuard($"Directory.GetFiles(Sources, \"*{ending}\").ShouldNotBeEmpty()");

        var (exitCode, lines, errors) = Select(Changed("tests/Fabric.Packs.Tests/CTests.cs"), Record(Inputs), "--inputs", Inputs);

        exitCode.ShouldBe(0, errors);
        lines[0].ShouldStartWith("selected ", Case.Sensitive, errors);
        lines[1..].ShouldBe([C, Guard], errors);
    }

    [Theory]
    [InlineData("GuardTests")]
    [InlineData("ATests")]
    public void A_changed_test_class_also_selects_the_classes_that_take_the_test_assembly_through_a_test_class(string through)
    {
        // TestShardTests and TestSplitTests list the assembly's own tests (-list methods): adding, removing or
        // renaming any test alters them.
        WriteGuard($"DotNet.Run(Root, typeof({through}).Assembly.Location, \"-list\", \"methods\").ShouldNotBeNull()");

        var (exitCode, lines, errors) = Select(Changed("tests/Fabric.Packs.Tests/CTests.cs"), Record(Inputs), "--inputs", Inputs);

        exitCode.ShouldBe(0, errors);
        lines[0].ShouldStartWith("selected ", Case.Sensitive, errors);
        lines[1..].ShouldBe([C, Guard], errors);
    }

    [Theory]
    [InlineData("glob")]
    [InlineData("assembly")]
    public void A_deleted_test_class_also_selects_the_classes_that_read_the_test_sources_or_the_test_assembly(string reading)
    {
        // The case of #987's review: the deleted class is still named in build/test-shards.txt, and only the guard
        // that lists the assembly's tests says so.
        WriteGuard(reading == "glob" ? "Directory.GetFiles(Sources, \"*Tests.cs\").ShouldNotBeEmpty()" : $"DotNet.Run(Root, typeof({nameof(Guard)}Tests).Assembly.Location).ShouldNotBeNull()");
        File.Delete(Path.Combine(tree, "tests", "Fabric.Packs.Tests", "CTests.cs"));

        var (exitCode, lines, errors) = Select(Changed("tests/Fabric.Packs.Tests/CTests.cs"), Record(Inputs), "--inputs", Inputs);

        exitCode.ShouldBe(0, errors);
        lines[0].ShouldStartWith("selected ", Case.Sensitive, errors);
        lines[1..].ShouldBe([Guard], errors);
    }

    [Theory]
    [InlineData("Directory.GetFiles(Sources, \"*.csproj\").ShouldNotBeEmpty()")]
    [InlineData("Directory.GetFiles(Sources, \"*.cshtml\").ShouldNotBeEmpty()")]
    [InlineData("Directory.GetFiles(Sources, \"*.ts\").ShouldNotBeEmpty()")]
    [InlineData("Directory.GetFiles(Sources, \"Tests.cs\").ShouldNotBeEmpty()")]
    [InlineData("Helper.Help(); // reads *Tests.cs files of '*Tests.cs' kind")]
    [InlineData("typeof(Helper).Assembly.Location.ShouldNotBeNull()")]
    [InlineData("typeof(string).Assembly.Location.ShouldNotBeNull()")]
    [InlineData("typeof(TestsOfHelper).Assembly.Location.ShouldNotBeNull()")]
    [InlineData("Helper.Assembly.Location.ShouldNotBeNull()")]
    public void A_class_that_reads_neither_the_CSharp_sources_nor_the_test_assembly_is_not_selected_with_a_changed_test_class(string body)
    {
        WriteGuard(body);

        var (exitCode, lines, errors) = Select(Changed("tests/Fabric.Packs.Tests/CTests.cs"), Record(Inputs), "--inputs", Inputs);

        exitCode.ShouldBe(0, errors);
        lines[0].ShouldStartWith("selected ", Case.Sensitive, errors);
        lines[1..].ShouldBe([C], errors);
    }

    [Fact]
    public void A_helper_that_takes_the_test_assembly_is_no_test_class_to_select()
    {
        WriteTree("tests/Fabric.Packs.Tests/Lister.cs", $"internal static class Lister\n{{\n    public static string Tests => typeof({nameof(A)}Tests).Assembly.Location + \"*Tests.cs\";\n}}\n");

        var (exitCode, lines, errors) = Select(Changed("tests/Fabric.Packs.Tests/CTests.cs"), Record(Inputs), "--inputs", Inputs);

        exitCode.ShouldBe(0, errors);
        lines[1..].ShouldBe([C], errors);
    }

    [Fact]
    public void A_changed_pack_or_documentation_alone_does_not_select_the_classes_that_read_the_test_assembly()
    {
        WriteGuard($"DotNet.Run(Root, typeof({nameof(Guard)}Tests).Assembly.Location, Directory.GetFiles(Sources, \"*Tests.cs\")).ShouldNotBeNull()");
        var record = Record(Inputs, $"{A}\tbackend.x", $"{B}\t", $"{C}\t", $"{Guard}\tbackend.y");

        var (exitCode, lines, errors) = Select(Changed("packs/backend/x/t", "docs/a.md"), record, "--inputs", Inputs);

        exitCode.ShouldBe(0, errors);
        lines[0].ShouldStartWith("selected ", Case.Sensitive, errors);
        lines[1..].ShouldBe([A], "no test source changed, so a class that reads the test assembly is selected only by the packs it used.");
    }

    [Fact]
    public void In_this_repository_a_changed_test_class_selects_the_guards_of_the_shards_and_the_split()
    {
        // CoverageGateTests is a class no other names; build/test-shards.txt and the split's times name every class.
        const string Changes = "tests/Fabric.Packs.Tests/CoverageGateTests.cs";
        File.Exists(Path.Combine(Repository.Root, Changes)).ShouldBeTrue();

        var (exitCode, lines, errors) = SelectIn(Repository.Root, Changed(Changes), Record(Inputs), "--inputs", Inputs);

        exitCode.ShouldBe(0, errors);
        lines[0].ShouldBe("selected CoverageGateTests.cs changed", errors);
        lines[1..].ShouldContain("Fabric.Packs.Tests.CoverageGateTests", errors);
        lines[1..].ShouldContain("Fabric.Packs.Tests.PackUseOfTheGeneratorTests", errors);
        lines[1..].ShouldContain("Fabric.Packs.Tests.TestShardTests", errors);
        lines[1..].ShouldContain("Fabric.Packs.Tests.TestSplitTests", errors);
    }

    [Fact]
    public void In_this_repository_a_deleted_test_class_selects_the_guards_of_the_shards_and_the_split()
    {
        // This repository's test classes without the one the change deletes: the copy stands for the pull request.
        const string Deleted = "CoverageGateTests.cs";
        var sources = Path.Combine(Repository.Root, "tests", "Fabric.Packs.Tests");
        var copy = Directory.CreateDirectory(Path.Combine(work, "repository", "tests", "Fabric.Packs.Tests")).FullName;
        foreach (var source in Directory.GetFiles(sources).Where(source => Path.GetExtension(source) == ".cs" && Path.GetFileName(source) != Deleted))
        {
            File.Copy(source, Path.Combine(copy, Path.GetFileName(source)));
        }

        var (exitCode, lines, errors) = SelectIn(Path.Combine(work, "repository"), Changed($"tests/Fabric.Packs.Tests/{Deleted}"), Record(Inputs), "--inputs", Inputs);

        exitCode.ShouldBe(0, errors);
        lines[0].ShouldBe("selected CoverageGateTests.cs changed", errors);
        lines[1..].ShouldNotContain("Fabric.Packs.Tests.CoverageGateTests", errors);
        lines[1..].ShouldContain("Fabric.Packs.Tests.PackUseOfTheGeneratorTests", errors);
        lines[1..].ShouldContain("Fabric.Packs.Tests.TestShardTests", errors);
        lines[1..].ShouldContain("Fabric.Packs.Tests.TestSplitTests", errors);
    }

    [Fact]
    public void A_deleted_test_class_selects_only_the_classes_whose_source_names_it()
    {
        File.Delete(Path.Combine(tree, "tests", "Fabric.Packs.Tests", "ATests.cs"));

        var (exitCode, lines, errors) = Select(Changed("tests/Fabric.Packs.Tests/ATests.cs"), Record(Inputs), "--inputs", Inputs);

        exitCode.ShouldBe(0, errors);
        lines[0].ShouldStartWith("selected ", Case.Sensitive, errors);
        lines[1..].ShouldBe([B]);
    }

    [Fact]
    public void A_file_named_like_a_test_class_that_holds_no_test_selects_everything()
    {
        WriteTree("tests/Fabric.Packs.Tests/SharedTests.cs", "internal static class SharedTests\n{\n    public static void Run()\n    {\n    }\n}\n");

        var (exitCode, lines, errors) = Select(Changed("tests/Fabric.Packs.Tests/SharedTests.cs"), Record(Inputs), "--inputs", Inputs);

        exitCode.ShouldBe(0, errors);
        lines.Length.ShouldBe(1, string.Join('\n', lines));
        lines[0].ShouldStartWith("everything ", Case.Sensitive, errors);
    }

    [Theory]
    [InlineData("tests/Fabric.Packs.Tests/Helper.cs")]
    [InlineData("tests/Fabric.Packs.Tests/Board/ATests.cs")]
    [InlineData("src/x")]
    [InlineData("packs/base/core/t")]
    [InlineData(".github/x")]
    [InlineData("build/x")]
    [InlineData("catalog/catalog.yaml")]
    [InlineData("tests/fixtures/x")]
    [InlineData("packs/stray.txt")]
    [InlineData("src/notes.md")]
    [InlineData("global.json")]
    public void A_path_the_selection_cannot_place_selects_everything_and_is_named(string path)
    {
        var (exitCode, lines, errors) = Select(Changed("docs/a.md", path, "tests/Fabric.Packs.Tests/CTests.cs"), Record(Inputs), "--inputs", Inputs);

        exitCode.ShouldBe(0, errors);
        lines.ShouldBe([$"everything {path} changed"]);
    }

    [Fact]
    public void A_changed_pack_selects_the_classes_the_record_says_used_it_or_every_pack()
    {
        var record = Record(Inputs, $"{A}\tbackend.x backend.y", $"{B}\t*", $"{C}\t", "Fabric.Packs.Tests.GoneTests\tbackend.x", "*\tbase.core");

        var (exitCode, lines, errors) = Select(Changed("packs/backend/x/t"), record, "--inputs", Inputs);

        exitCode.ShouldBe(0, errors);
        lines[0].ShouldStartWith("selected ", Case.Sensitive, errors);
        lines[0].ShouldContain("backend.x", Case.Sensitive, "the reason names the changed option.");
        lines[1..].ShouldBe([A, B], "CTests used no pack, and GoneTests has no source any more.");
    }

    [Fact]
    public void A_class_the_record_does_not_know_is_selected_with_any_changed_pack()
    {
        var record = Record(Inputs, $"{A}\tbackend.x", $"{B}\t*");

        var (exitCode, lines, errors) = Select(Changed("packs/backend/x/t"), record, "--inputs", Inputs);

        exitCode.ShouldBe(0, errors);
        lines[0].ShouldStartWith("selected ", Case.Sensitive, errors);
        lines[1..].ShouldBe([A, B, C]);
    }

    [Fact]
    public void A_changed_pack_no_class_used_selects_nothing()
    {
        var record = Record(Inputs, $"{A}\tbackend.y", $"{B}\t", $"{C}\tfrontend.z");

        var (exitCode, lines, errors) = Select(Changed("packs/backend/x/t"), record, "--inputs", Inputs);

        exitCode.ShouldBe(0, errors);
        lines.Length.ShouldBe(1, string.Join('\n', lines));
        lines[0].ShouldStartWith("nothing ", Case.Sensitive, errors);
        lines[0].ShouldContain("backend.x", Case.Sensitive, "the reason names the changed option.");
    }

    [Fact]
    public void A_changed_pack_and_a_changed_test_class_select_both_their_classes()
    {
        var record = Record(Inputs, $"{A}\tbackend.y", $"{B}\tbackend.y", $"{C}\tbackend.x");

        var (exitCode, lines, errors) = Select(Changed("packs/backend/x/t", "tests/Fabric.Packs.Tests/BTests.cs", "docs/a.md"), record, "--inputs", Inputs);

        exitCode.ShouldBe(0, errors);
        lines[0].ShouldStartWith("selected ", Case.Sensitive, errors);
        lines[1..].ShouldBe([B, C]);
    }

    [Fact]
    public void A_record_of_another_state_of_the_repository_selects_everything()
    {
        var record = Record("2222222222222222222222222222222222222222222222222222222222222222", $"{A}\tbackend.x", $"{B}\t*", $"{C}\t");

        var (exitCode, lines, errors) = Select(Changed("packs/backend/x/t"), record, "--inputs", Inputs);

        exitCode.ShouldBe(0, errors);
        lines.ShouldBe([StaleRecord]);
    }

    [Fact]
    public void Without_a_record_a_changed_pack_selects_everything()
    {
        var (exitCode, lines, errors) = Select(Changed("packs/backend/x/t"), Path.Combine(work, "no-record.tsv"), "--inputs", Inputs);

        exitCode.ShouldBe(0, errors);
        lines.ShouldBe([StaleRecord]);
    }

    [Fact]
    public void Without_the_state_the_record_must_be_of_a_changed_pack_selects_everything()
    {
        var record = Record(Inputs, $"{A}\tbackend.x", $"{B}\t*", $"{C}\t");

        var (exitCode, lines, errors) = Select(Changed("packs/backend/x/t"), record);

        exitCode.ShouldBe(0, errors);
        lines.ShouldBe([StaleRecord]);
    }

    [Fact]
    public void A_pack_that_was_used_outside_any_test_class_selects_everything()
    {
        var record = Record(Inputs, $"{A}\tbackend.x", $"{B}\t*", $"{C}\t", "*\tbackend.x");

        var (exitCode, lines, errors) = Select(Changed("packs/backend/x/t"), record, "--inputs", Inputs);

        exitCode.ShouldBe(0, errors);
        lines.Length.ShouldBe(1, string.Join('\n', lines));
        lines[0].ShouldStartWith("everything ", Case.Sensitive, errors);
    }

    [Fact]
    public void Without_a_list_of_changes_everything_is_selected()
    {
        var record = Record(Inputs, $"{A}\tbackend.x", $"{B}\t*", $"{C}\t");
        var stderr = Path.Combine(work, "stderr.txt");

        var (exitCode, output) = Shell.Run(Repository.Root, "bash", "-c", "build/test-select.sh \"$@\" 2> \"$0\"", stderr, "--repository", tree, "--inputs", Inputs, record);

        exitCode.ShouldBe(0, Errors(stderr));
        output.ShouldBe("everything no list of changes\n", Errors(stderr));
    }

    private static string Errors(string stderr) => File.Exists(stderr) ? File.ReadAllText(stderr) : string.Empty;

    /// <summary>Runs the script on the tree with the changed paths, the options before the record, and the record.</summary>
    private (int ExitCode, string[] Lines, string Errors) Select(string changed, string record, params string[] options) =>
        SelectIn(tree, changed, record, options);

    /// <summary>Runs the script on a repository with the changed paths, the options before the record, and the record.</summary>
    private (int ExitCode, string[] Lines, string Errors) SelectIn(string repository, string changed, string record, params string[] options)
    {
        var stderr = Path.Combine(work, "stderr.txt");
        var (exitCode, output) = Shell.Run(
            Repository.Root,
            "bash",
            ["-c", "build/test-select.sh \"$@\" 2> \"$0\"", stderr, "--repository", repository, "--changed", changed, .. options, record]);
        var errors = Errors(stderr);
        string[] lines = [.. output.Split('\n').Where(line => line.Length > 0)];
        lines.ShouldNotBeEmpty($"exit code {exitCode}: {errors}");
        return (exitCode, lines, $"{output}{errors}");
    }

    private string Changed(params string[] paths)
    {
        var path = Path.Combine(work, "changed");
        File.WriteAllLines(path, paths);
        return path;
    }

    /// <summary>A pack record: the state of the repository it is of, then a line per class of the options it used.</summary>
    private string Record(string inputs, params string[] lines)
    {
        var path = Path.Combine(work, "record.tsv");
        File.WriteAllLines(path, [$"# inputs {inputs}", .. lines]);
        return path;
    }

    /// <summary>A test class that reads the project's sources, as the guards of the real project do.</summary>
    private void WriteScanner() =>
        WriteTree(
            "tests/Fabric.Packs.Tests/ScanTests.cs",
            "public sealed class ScanTests\n{\n    [Fact]\n    public void It_runs() => Directory.EnumerateFiles(Sources, \"*.cs\", SearchOption.AllDirectories).ShouldNotBeEmpty();\n}\n");

    /// <summary>GuardTests, a test class whose one test is the statement; no class of the tree names it, nor it one of them.</summary>
    private void WriteGuard(string statement) =>
        WriteTree("tests/Fabric.Packs.Tests/GuardTests.cs", $"public sealed class GuardTests\n{{\n    [Fact]\n    public void It_runs() => {statement};\n}}\n");

    private void WriteTree(string relativePath, string content)
    {
        var path = Path.Combine(tree, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }
}
