namespace Fabric.Packs.Tests;

/// <summary>
/// A full run records which option packs each Fabric.Packs.Tests class asked for (#987, rule 5): every shard appends
/// <c>class, option</c> lines to a pack-use file among its reports, and build/test-packs.sh joins them into the record
/// build/test-select.sh reads: the state of the repository it is of, then one line per class the run timed.
/// </summary>
public sealed class TestPacksTests : IDisposable
{
    private const string Packs = "Fabric.Packs.Tests";
    private const string Inputs = "1111111111111111111111111111111111111111111111111111111111111111";

    private readonly string work = Directory.CreateTempSubdirectory("fabric-packs-record-").FullName;

    public void Dispose() => Directory.Delete(work, recursive: true);

    [Fact]
    public void The_record_is_each_timed_class_s_options_from_every_shard_s_file()
    {
        var times = Write(
            "times.tsv",
            $"Fabric.Core.Tests\tFabric.Core.Tests.CoreTests\tparallel\t1.0\t0.00\t1",
            $"{Packs}\t{Packs}.ATests\tparallel\t10.0\t0.00\t2",
            $"{Packs}\t{Packs}.ATests#One\tparallel\t4.0\t0.00\t1",
            $"{Packs}\t{Packs}.ATests#Two\tparallel\t6.0\t0.00\t1",
            $"{Packs}\t{Packs}.BTests\tserial\t20.0\t0.00\t1",
            $"{Packs}\t{Packs}.CTests\tparallel\t30.0\t0.00\t1");
        Write(
            "reports/test-results-1/pack-use-1.tsv",
            $"{Packs}.ATests\tbackend.y",
            $"{Packs}.ATests\tbackend.x",
            $"{Packs}.BTests\tbackend.x",
            "*\tbackend.z");
        Write(
            "reports/test-results-2/pack-use-2.tsv",
            $"{Packs}.ATests\tfrontend.a",
            $"{Packs}.ATests\tbackend.x",
            $"{Packs}.BTests\t*",
            $"{Packs}.UntimedTests\tbackend.x",
            "*\tbackend.w");
        Write("reports/test-results-2/other.tsv", $"{Packs}.CTests\tbackend.x");

        var (exitCode, output) = Shell.Run(Repository.Root, "bash", "build/test-packs.sh", Inputs, times, Path.Combine(work, "reports"));

        exitCode.ShouldBe(0, output);
        var lines = output.Split('\n').Where(line => line.Length > 0).ToArray();
        lines[0].ShouldBe($"# inputs {Inputs}", output);
        lines[1..].Select(line => line.TrimEnd('\t')).ShouldBe(
            [
                $"{Packs}.ATests\tbackend.x backend.y frontend.a",
                $"{Packs}.BTests\t*",
                $"{Packs}.CTests",
                "*\tbackend.w backend.z",
            ],
            ignoreOrder: true,
            output);
    }

    [Fact]
    public void Without_anything_recorded_outside_a_class_the_record_has_no_line_for_it()
    {
        var times = Write("times.tsv", $"{Packs}\t{Packs}.ATests\tparallel\t10.0\t0.00\t1");
        Write("reports/test-results-1/pack-use-1.tsv", $"{Packs}.ATests\tbackend.x");

        var (exitCode, output) = Shell.Run(Repository.Root, "bash", "build/test-packs.sh", Inputs, times, Path.Combine(work, "reports"));

        exitCode.ShouldBe(0, output);
        output.ShouldBe($"# inputs {Inputs}\n{Packs}.ATests\tbackend.x\n");
    }

    [Fact]
    public void The_record_is_what_the_selection_reads()
    {
        // The two scripts share the record's format: a class that used the changed pack, or every pack, is selected;
        // one that used none is not.
        var tree = Path.Combine(work, "tree");
        Write("tree/packs/backend/x/pack.yaml", "option: backend.x");
        foreach (var name in (string[])["ATests", "BTests", "CTests"])
        {
            Write($"tree/tests/{Packs}/{name}.cs", $"public sealed class {name}", "{", "    [Fact]", "    public void It_runs() => Run();", "}");
        }

        var times = Write(
            "times.tsv",
            $"{Packs}\t{Packs}.ATests\tparallel\t10.0\t0.00\t1",
            $"{Packs}\t{Packs}.BTests\tparallel\t10.0\t0.00\t1",
            $"{Packs}\t{Packs}.CTests\tparallel\t10.0\t0.00\t1");
        Write("reports/test-results-1/pack-use-1.tsv", $"{Packs}.ATests\tbackend.x", $"{Packs}.BTests\t*", $"{Packs}.BTests\tbackend.y");
        var (recordExitCode, record) = Shell.Run(Repository.Root, "bash", "build/test-packs.sh", Inputs, times, Path.Combine(work, "reports"));
        recordExitCode.ShouldBe(0, record);
        var changed = Write("changed", "packs/backend/x/t");
        var since = Write("since.txt");

        var (exitCode, output) = Shell.Run(
            Repository.Root, "bash", "build/test-select.sh", "--repository", tree, "--changed", changed, "--since", since, Write("record.tsv", record.TrimEnd('\n')));

        exitCode.ShouldBe(0, output);
        output.ShouldStartWith("selected ", Case.Sensitive, output);
        output.Split('\n').Where(line => line.StartsWith($"{Packs}.", StringComparison.Ordinal)).ShouldBe([$"{Packs}.ATests", $"{Packs}.BTests"], output);
    }

    private string Write(string name, params string[] lines)
    {
        var path = Path.Combine(work, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllLines(path, lines);
        return path;
    }
}
