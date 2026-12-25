using YamlDotNet.RepresentationModel;

namespace Fabric.Packs.Tests;

/// <summary>
/// The test shards are balanced by the times the tests took (#711), not by hand: the build job records each class's
/// time (build/tests-all-ran.sh --times) into a short history of recent runs (build/test-history.sh), cached for the
/// next run, and that run's split job assigns the classes to the shards by the median of their recorded times
/// (build/test-split.sh). build/test-shards.txt is the split while no history is cached. Since #987 the plan job does
/// the splitting (build/ci-plan.sh): of every class on a full run, and of only the classes a pull request's change can
/// alter otherwise (--only); and only a full run's times join the history.
/// </summary>
public sealed class TestSplitTests : IDisposable
{
    private const string Packs = "Fabric.Packs.Tests";

    private readonly string work = Directory.CreateTempSubdirectory("fabric-split-").FullName;

    public void Dispose() => Directory.Delete(work, recursive: true);

    [Fact]
    public void The_check_writes_each_class_s_time_and_whether_its_collection_runs_it_alone()
    {
        var reports = Directory.CreateDirectory(Path.Combine(work, "reports")).FullName;
        var methods = Methods();
        var listed = methods.Where(method => method.StartsWith($"{Packs}.{nameof(TestSplitTests)}.", StringComparison.Ordinal)).ToArray();
        var others = methods.Except(listed).ToArray();
        var alone = others[0][..others[0].LastIndexOf('.')];
        var aloneMethods = others.Where(method => method.StartsWith($"{alone}.", StringComparison.Ordinal)).ToArray();
        File.WriteAllText(
            Path.Combine(reports, "report.xunit.xml"),
            $"""<assemblies schema-version="3"><assembly name="/runner/tests/{Packs}/bin/Release/net11.0/{Packs}.dll" total="1">"""
            + $"""<collection name="Test collection for {Packs}.{nameof(TestSplitTests)} (id: 1a2b)">{Tests(listed, "1.5")}</collection>"""
            + $"""<collection name="Fixed ports">{Tests(aloneMethods, "0.5")}</collection>"""
            + $"""<collection name="Test collection for others (id: 3c4d)">{Tests(others.Except(aloneMethods), "0.001")}</collection>"""
            + "</assembly></assemblies>");
        var times = Path.Combine(work, "times.tsv");

        var (exitCode, output) = Shell.Run(Repository.Root, "bash", "build/tests-all-ran.sh", "--times", times, reports, typeof(TestSplitTests).Assembly.Location);

        exitCode.ShouldBe(0, output);
        output.ShouldContain($"{Packs}: {methods.Length} test methods, every one ran", Case.Sensitive, output);
        var lines = File.ReadAllLines(times);
        lines.ShouldContain($"{Packs}\t{Packs}.{nameof(TestSplitTests)}\tparallel\t{Seconds(listed.Length * 1.5)}\t0.00\t1");
        lines.ShouldContain($"{Packs}\t{alone}\tserial\t{Seconds(aloneMethods.Length * 0.5)}\t0.00\t1");
        lines.ShouldContain($"{Packs}\t{Part(listed[0])}\tparallel\t1.5\t0.00\t1");
        lines.ShouldContain($"{Packs}\t{Part(aloneMethods[0])}\tserial\t0.5\t0.00\t1");
        lines.ShouldBe([.. lines.Order(StringComparer.Ordinal)]);
    }

    [Fact]
    public void The_check_writes_each_class_s_load_the_tests_beside_it_in_its_shard_and_how_many_shards_ran_it()
    {
        // TestSplitTests' methods run one after another, 10 s each, from a minute before midnight; one method of
        // another class runs beside the first half of them, and that class's other methods run in a second shard.
        var reports = Directory.CreateDirectory(Path.Combine(work, "reports")).FullName;
        var methods = Methods();
        var listed = methods.Where(method => method.StartsWith($"{Packs}.{nameof(TestSplitTests)}.", StringComparison.Ordinal)).ToArray();
        var beside = methods.Except(listed).GroupBy(method => method[..method.LastIndexOf('.')]).First(group => group.Count() > 1).ToArray();
        var besideClass = beside[0][..beside[0].LastIndexOf('.')];
        var others = methods.Except(listed).Except(beside).ToArray();
        var start = new DateTimeOffset(2026, 11, 18, 23, 59, 0, TimeSpan.Zero);
        var half = listed.Length * 5;
        Directory.CreateDirectory(Path.Combine(reports, "a"));
        Directory.CreateDirectory(Path.Combine(reports, "b"));
        File.WriteAllText(
            Path.Combine(reports, "a", "report.xunit.xml"),
            $"""<assemblies schema-version="3"><assembly name="/runner/tests/{Packs}/bin/Release/net11.0/{Packs}.dll" total="1">"""
            + $"""<collection name="Test collection for {Packs}.{nameof(TestSplitTests)} (id: 1a2b)">"""
            + string.Concat(listed.Select((method, index) => Timed(method, start.AddSeconds(index * 10), 10)))
            + "</collection>"
            + $"""<collection name="Test collection for {besideClass} (id: 5e6f)">{Timed(beside[0], start, half)}</collection>"""
            + "</assembly></assemblies>");
        File.WriteAllText(
            Path.Combine(reports, "b", "report.xunit.xml"),
            $"""<assemblies schema-version="3"><assembly name="/runner/tests/{Packs}/bin/Release/net11.0/{Packs}.dll" total="1">"""
            + $"""<collection name="Test collection for {besideClass} (id: 5e6f)">{Tests(beside.Skip(1), "1.0")}</collection>"""
            + $"""<collection name="Test collection for others (id: 3c4d)">{Tests(others, "0.001")}</collection>"""
            + "</assembly></assemblies>");
        var times = Path.Combine(work, "times.tsv");

        var (exitCode, output) = Shell.Run(Repository.Root, "bash", "build/tests-all-ran.sh", "--times", times, reports, typeof(TestSplitTests).Assembly.Location);

        exitCode.ShouldBe(0, output);
        var lines = File.ReadAllLines(times);
        var besideSeconds = half + beside.Length - 1;
        lines.ShouldContain($"{Packs}\t{Packs}.{nameof(TestSplitTests)}\tparallel\t{Seconds(listed.Length * 10)}\t0.50\t1");
        lines.ShouldContain($"{Packs}\t{Part(listed[0])}\tparallel\t10.0\t1.00\t1");
        lines.ShouldContain($"{Packs}\t{Part(listed[^1])}\tparallel\t10.0\t0.00\t1");
        lines.ShouldContain($"{Packs}\t{besideClass}\tparallel\t{Seconds(besideSeconds)}\t{(half / (double)besideSeconds).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}\t2");
        lines.ShouldContain($"{Packs}\t{Part(beside[0])}\tparallel\t{Seconds(half)}\t1.00\t1");
    }

    [Fact]
    public void The_history_keeps_each_class_s_last_five_times_newest_first_each_with_its_load_and_parts()
    {
        var history = Write(
            "history.tsv",
            $"{Packs}\t{Packs}.AgGridTests\tparallel\t10.0 20.0 30.0 40.0 50.0\t0.10 0.20 0.30 0.40 0.50\t1 2 1 3 1",
            $"{Packs}\t{Packs}.AgUiTests\tserial\t60.0\t0.00\t1",
            $"{Packs}\t{Packs}.RemovedTests\tparallel\t70.0\t1.00\t1");
        var times = Write(
            "times.tsv",
            $"{Packs}\t{Packs}.AgGridTests\tparallel\t5.0\t2.75\t4",
            $"{Packs}\t{Packs}.AgUiTests\tserial\t65.0\t0.25\t1",
            $"Fabric.Core.Tests\tFabric.Core.Tests.NewTests\tparallel\t7.5\t1.50\t1");

        var (exitCode, output) = Shell.Run(Repository.Root, "bash", "build/test-history.sh", history, times);

        exitCode.ShouldBe(0, output);
        output.ShouldBe(
            $"Fabric.Core.Tests\tFabric.Core.Tests.NewTests\tparallel\t7.5\t1.50\t1\n"
            + $"{Packs}\t{Packs}.AgGridTests\tparallel\t5.0 10.0 20.0 30.0 40.0\t2.75 0.10 0.20 0.30 0.40\t4 1 2 1 3\n"
            + $"{Packs}\t{Packs}.AgUiTests\tserial\t65.0 60.0\t0.25 0.00\t1 1\n");
    }

    [Fact]
    public void The_first_history_is_this_run_s_times()
    {
        var times = Write("times.tsv", $"{Packs}\t{Packs}.AgGridTests\tparallel\t5.0\t0.00\t1");

        var (exitCode, output) = Shell.Run(Repository.Root, "bash", "build/test-history.sh", Path.Combine(work, "missing.tsv"), times);

        exitCode.ShouldBe(0, output);
        output.ShouldBe($"{Packs}\t{Packs}.AgGridTests\tparallel\t5.0\t0.00\t1\n");
    }

    [Fact]
    public void Method_times_are_kept_only_for_a_class_whose_time_was_over_the_target_of_15_minutes_in_any_run()
    {
        var history = Write(
            "history.tsv",
            $"{Packs}\t{Packs}.AgGridTests\tparallel\t950.0 800.0\t0.00 0.00\t1 1",
            $"{Packs}\t{Packs}.AgGridTests#A\tparallel\t500.0 400.0\t0.00 0.00\t1 1",
            $"{Packs}\t{Packs}.AgGridTests#Gone\tparallel\t100.0\t0.00\t1",
            $"{Packs}\t{Packs}.AgUiTests\tparallel\t100.0 100.0\t0.00 0.00\t1 1",
            $"{Packs}\t{Packs}.AnthropicTests\tparallel\t100.0 100.0\t0.00 0.00\t1 1");
        var times = Write(
            "times.tsv",
            $"{Packs}\t{Packs}.AgGridTests\tparallel\t100.0\t0.00\t1",
            $"{Packs}\t{Packs}.AgGridTests#A\tparallel\t60.0\t0.00\t1",
            $"{Packs}\t{Packs}.AgGridTests#B\tparallel\t40.0\t0.00\t1",
            $"{Packs}\t{Packs}.AgUiTests\tparallel\t1000.0\t0.00\t1",
            $"{Packs}\t{Packs}.AgUiTests#X\tparallel\t1000.0\t0.00\t1",
            $"{Packs}\t{Packs}.AnthropicTests\tparallel\t899.0\t0.00\t1",
            $"{Packs}\t{Packs}.AnthropicTests#Y\tparallel\t899.0\t0.00\t1");

        var (exitCode, output) = Shell.Run(Repository.Root, "bash", "build/test-history.sh", history, times);

        exitCode.ShouldBe(0, output);
        output.ShouldBe(
            $"{Packs}\t{Packs}.AgGridTests\tparallel\t100.0 950.0 800.0\t0.00 0.00 0.00\t1 1 1\n"
            + $"{Packs}\t{Packs}.AgGridTests#A\tparallel\t60.0 500.0 400.0\t0.00 0.00 0.00\t1 1 1\n"
            + $"{Packs}\t{Packs}.AgGridTests#B\tparallel\t40.0\t0.00\t1\n"
            + $"{Packs}\t{Packs}.AgUiTests\tparallel\t1000.0 100.0 100.0\t0.00 0.00 0.00\t1 1 1\n"
            + $"{Packs}\t{Packs}.AgUiTests#X\tparallel\t1000.0\t0.00\t1\n"
            + $"{Packs}\t{Packs}.AnthropicTests\tparallel\t899.0 100.0 100.0\t0.00 0.00 0.00\t1 1 1\n");
    }

    [Fact]
    public void A_class_with_method_times_runs_in_parts_named_by_method_and_balanced_like_classes()
    {
        var methods = ClassMethods("ModuleScreenAccessibilityTests");
        var history = Write(
            "history.tsv",
            $"{Packs}\t{Packs}.ModuleScreenAccessibilityTests\tparallel\t1800.0\t0.00\t1",
            $"{Packs}\t{methods[0]}\tparallel\t600.0\t0.00\t1",
            $"{Packs}\t{methods[1]}\tparallel\t600.0\t0.00\t1",
            $"{Packs}\t{methods[2]}\tparallel\t600.0\t0.00\t1");

        var (exitCode, output, estimates) = Split(history, Write("shards.txt", "x", "y"));

        exitCode.ShouldBe(0, estimates);
        Shards(output).ShouldBe([methods[0], methods[1]]);
        estimates.ShouldContain("shard  1: est  10.0 min  (parallel  10.0, serial   0.0, classes 1)\n", Case.Sensitive, estimates);
        estimates.ShouldContain("shard  2: est  10.0 min  (parallel  10.0, serial   0.0, classes 1)\n", Case.Sensitive, estimates);
        estimates.ShouldContain("shard  3: est  10.0 min  (parallel  10.0, serial   0.0, classes 1, the rest)\n", Case.Sensitive, estimates);
    }

    [Fact]
    public void Parts_of_one_class_in_one_shard_run_one_after_another_so_they_are_spread()
    {
        var methods = ClassMethods("ModuleScreenAccessibilityTests");
        var history = Write(
            "history.tsv",
            $"{Packs}\t{Packs}.ModuleScreenAccessibilityTests\tparallel\t1600.0\t0.00\t1",
            $"{Packs}\t{methods[0]}\tparallel\t400.0\t0.00\t1",
            $"{Packs}\t{methods[1]}\tparallel\t400.0\t0.00\t1",
            $"{Packs}\t{methods[2]}\tparallel\t400.0\t0.00\t1",
            $"{Packs}\t{methods[3]}\tparallel\t400.0\t0.00\t1");

        var (exitCode, output, estimates) = Split(history, Write("shards.txt", "x"));

        exitCode.ShouldBe(0, estimates);
        Shards(output).ShouldBe([$"{methods[0]} {methods[2]}"]);
        estimates.ShouldContain("shard  1: est  13.3 min  (parallel  13.3, serial   0.0, classes 1)\n", Case.Sensitive, estimates);
        estimates.ShouldContain("shard  2: est  13.3 min  (parallel  13.3, serial   0.0, classes 1, the rest)\n", Case.Sensitive, estimates);
    }

    [Fact]
    public void A_method_whose_source_is_gone_is_not_named()
    {
        var methods = ClassMethods("ModuleScreenAccessibilityTests");
        var history = Write(
            "history.tsv",
            $"{Packs}\t{Packs}.ModuleScreenAccessibilityTests\tparallel\t1000.0\t0.00\t1",
            $"{Packs}\t{Packs}.ModuleScreenAccessibilityTests#No_such_method_anywhere\tparallel\t600.0\t0.00\t1",
            $"{Packs}\t{methods[0]}\tparallel\t400.0\t0.00\t1");

        var (exitCode, output, estimates) = Split(history, Write("shards.txt", "x"));

        exitCode.ShouldBe(0, estimates);
        Shards(output).ShouldBe([methods[0]]);
        output.ShouldNotContain("No_such_method_anywhere");
    }

    [Fact]
    public void A_shard_runs_whole_classes_and_single_methods_together()
    {
        var method = $"{Packs}.{nameof(TestSplitTests)}#{nameof(The_first_history_is_this_run_s_times)}";
        var shards = Write("shards.txt", $"{method} {Packs}.KestrelEndpointsTests");
        var results = Path.Combine(work, "results");

        var (exitCode, output) = Shell.Run(Repository.Root, "bash", "build/test-shard.sh", "1", results, shards);

        exitCode.ShouldBe(0, output);
        var ran = Directory.GetFiles(results, "*.xml", SearchOption.AllDirectories)
            .SelectMany(report => System.Xml.Linq.XDocument.Load(report).Descendants("test"))
            .Select(test => $"{test.Attribute("type")!.Value}.{test.Attribute("method")!.Value}")
            .Order(StringComparer.Ordinal);
        string[] expected = [.. Methods().Where(name => name.StartsWith($"{Packs}.KestrelEndpointsTests.", StringComparison.Ordinal)).Append(method.Replace('#', '.')).Order(StringComparer.Ordinal)];
        ran.ToArray().ShouldBe(expected, output);
    }

    [Fact]
    public void Without_a_history_the_split_is_build_test_shards_txt()
    {
        var shards = Write("shards.txt", "# a comment", $"{Packs}.AgGridTests {Packs}.AgUiTests", $"{Packs}.AnthropicTests");

        var (exitCode, output, estimates) = Split(Path.Combine(work, "missing.tsv"), shards);

        exitCode.ShouldBe(0, estimates);
        Shards(output).ShouldBe([$"{Packs}.AgGridTests {Packs}.AgUiTests", $"{Packs}.AnthropicTests"]);
        estimates.ShouldContain("No test times are cached", Case.Sensitive, estimates);
    }

    [Fact]
    public void Classes_that_run_alone_are_spread_and_the_slowest_shard_is_made_as_light_as_moves_and_swaps_make_it()
    {
        // Greedily, slowest first, each class takes the lighter shard: the 600 s, 300 s and 200 s classes share the
        // first (1100 s), the 500 s and 400 s ones the second. Swapping the 600 s and the 500 s class then brings both
        // to 1000 s. Fabric.Cli.Tests' class runs in the fast stage (#987): it is in no shard and lengthens none.
        var history = Write(
            "history.tsv",
            $"Fabric.Cli.Tests\tFabric.Cli.Tests.CliTests\tparallel\t100.0\t0.00\t1",
            $"{Packs}\t{Packs}.AgGridTests\tserial\t600.0\t0.00\t1",
            $"{Packs}\t{Packs}.AgUiTests\tserial\t500.0\t0.00\t1",
            $"{Packs}\t{Packs}.AgUiVueTests\tserial\t400.0\t0.00\t1",
            $"{Packs}\t{Packs}.AnthropicTests\tserial\t300.0\t0.00\t1",
            $"{Packs}\t{Packs}.AzureOpenAITests\tserial\t200.0\t0.00\t1");

        var (exitCode, output, estimates) = Split(history, Write("shards.txt", "x"));

        exitCode.ShouldBe(0, estimates);
        Shards(output).ShouldBe([$"{Packs}.AgUiTests {Packs}.AnthropicTests {Packs}.AzureOpenAITests"]);
        estimates.ShouldContain("shard  1: est  16.7 min  (parallel   0.0, serial  16.7, classes 3)\n", Case.Sensitive, estimates);
        estimates.ShouldContain("shard  2: est  16.7 min  (parallel   0.0, serial  16.7, classes 2, the rest)\n", Case.Sensitive, estimates);
    }

    [Fact]
    public void Four_parallel_classes_share_a_shard_as_long_as_the_longest_of_them()
    {
        var history = Write(
            "history.tsv",
            $"{Packs}\t{Packs}.AgGridTests\tparallel\t600.0\t0.00\t1",
            $"{Packs}\t{Packs}.AgUiTests\tparallel\t600.0\t0.00\t1",
            $"{Packs}\t{Packs}.AgUiVueTests\tparallel\t600.0\t0.00\t1",
            $"{Packs}\t{Packs}.AnthropicTests\tparallel\t600.0\t0.00\t1",
            $"{Packs}\t{Packs}.AzureOpenAITests\tserial\t600.0\t0.00\t1");

        var (exitCode, output, estimates) = Split(history, Write("shards.txt", "x"));

        exitCode.ShouldBe(0, estimates);
        Shards(output).ShouldBe([$"{Packs}.AgGridTests {Packs}.AgUiTests {Packs}.AgUiVueTests {Packs}.AnthropicTests"]);
        estimates.ShouldContain("shard  1: est  10.0 min  (parallel  10.0, serial   0.0, classes 4)\n", Case.Sensitive, estimates);
        estimates.ShouldContain("shard  2: est  10.0 min  (parallel   0.0, serial  10.0, classes 1, the rest)\n", Case.Sensitive, estimates);
    }

    [Fact]
    public void Parallel_slowdown_is_learned_from_a_class_s_times_at_different_loads_and_slows_every_class_beside_another()
    {
        // AgGridTests took 400 s alone and 1000 s beside 2.5 other tests on average: each one beside it slowed it by
        // 0.6 of its time alone. Three classes in one shard then take 1200 s, not the 600 s of the longest of them: still
        // less than beside the class that runs alone for 900 s. Fabric.Cli.Tests' class is in no shard (#987).
        var history = Write(
            "history.tsv",
            $"Fabric.Cli.Tests\tFabric.Cli.Tests.CliTests\tserial\t900.0\t0.00\t1",
            $"{Packs}\t{Packs}.AgGridTests\tparallel\t1000.0 400.0\t2.50 0.00\t1 1",
            $"{Packs}\t{Packs}.AgUiTests\tparallel\t600.0\t0.00\t1",
            $"{Packs}\t{Packs}.AgUiVueTests\tparallel\t600.0\t0.00\t1",
            $"{Packs}\t{Packs}.AnthropicTests\tserial\t900.0\t0.00\t1");

        var (exitCode, output, estimates) = Split(history, Write("shards.txt", "x"));

        exitCode.ShouldBe(0, estimates);
        Shards(output).ShouldBe([$"{Packs}.AnthropicTests"]);
        estimates.ShouldContain("each other test running beside a class slows it by 0.60 of its time alone", Case.Sensitive, estimates);
        estimates.ShouldContain("shard  1: est  15.0 min  (parallel   0.0, serial  15.0, classes 1)\n", Case.Sensitive, estimates);
        estimates.ShouldContain("shard  2: est  20.0 min  (parallel  20.0, serial   0.0, classes 3, the rest)\n", Case.Sensitive, estimates);
    }

    [Fact]
    public void Setup_per_part_is_learned_from_a_class_run_whole_and_in_parts_and_paid_by_every_part()
    {
        // The class took 1200 s whole and 1440 s in three parts, so each part after the first cost 120 s more. Its
        // three methods, equal by their times, then take a third of the rest each, plus the 120 s every part pays.
        var methods = ClassMethods("ModuleScreenAccessibilityTests");
        var history = Write(
            "history.tsv",
            $"{Packs}\t{Packs}.ModuleScreenAccessibilityTests\tparallel\t1440.0 1200.0\t0.00 0.00\t3 1",
            $"{Packs}\t{methods[0]}\tparallel\t400.0\t0.00\t1",
            $"{Packs}\t{methods[1]}\tparallel\t400.0\t0.00\t1",
            $"{Packs}\t{methods[2]}\tparallel\t400.0\t0.00\t1");

        var (exitCode, output, estimates) = Split(history, Write("shards.txt", "x", "y"));

        exitCode.ShouldBe(0, estimates);
        Shards(output).ShouldBe([methods[0], methods[1]]);
        estimates.ShouldContain("a class run in parts pays 120 s again for every part", Case.Sensitive, estimates);
        estimates.ShouldContain("shard  1: est   8.0 min  (parallel   8.0, serial   0.0, classes 1)\n", Case.Sensitive, estimates);
        estimates.ShouldContain("shard  2: est   8.0 min  (parallel   8.0, serial   0.0, classes 1)\n", Case.Sensitive, estimates);
        estimates.ShouldContain("shard  3: est   8.0 min  (parallel   8.0, serial   0.0, classes 1, the rest)\n", Case.Sensitive, estimates);
    }

    [Fact]
    public void A_class_that_fits_the_target_alone_runs_whole_though_its_methods_have_times()
    {
        // 1500 s beside 2.5 other tests, 600 s alone: its work alone is 600 s, under the 15 minutes, so splitting it
        // would only pay its setup again.
        var methods = ClassMethods("ModuleScreenAccessibilityTests");
        var history = Write(
            "history.tsv",
            $"{Packs}\t{Packs}.ModuleScreenAccessibilityTests\tparallel\t1500.0 600.0\t2.50 0.00\t1 1",
            $"{Packs}\t{methods[0]}\tparallel\t750.0 300.0\t2.50 0.00\t1 1",
            $"{Packs}\t{methods[1]}\tparallel\t750.0 300.0\t2.50 0.00\t1 1");

        var (exitCode, output, estimates) = Split(history, Write("shards.txt", "x"));

        exitCode.ShouldBe(0, estimates);
        Shards(output).ShouldBe([$"{Packs}.ModuleScreenAccessibilityTests"]);
        estimates.ShouldContain("shard  1: est  10.0 min  (parallel  10.0, serial   0.0, classes 1)\n", Case.Sensitive, estimates);
    }

    [Fact]
    public void A_class_whose_work_alone_was_over_the_target_in_any_run_runs_in_parts()
    {
        // Its median, 850 s, fits the 15 minutes, but one run took 1000 s with nothing beside it: a runner that slow
        // again would leave its shard over the target, so it runs in parts.
        var methods = ClassMethods("ModuleScreenAccessibilityTests");
        var history = Write(
            "history.tsv",
            $"{Packs}\t{Packs}.ModuleScreenAccessibilityTests\tparallel\t1000.0 700.0\t0.00 0.00\t1 1",
            $"{Packs}\t{methods[0]}\tparallel\t500.0 350.0\t0.00 0.00\t1 1",
            $"{Packs}\t{methods[1]}\tparallel\t500.0 350.0\t0.00 0.00\t1 1");

        var (exitCode, output, estimates) = Split(history, Write("shards.txt", "x"));

        exitCode.ShouldBe(0, estimates);
        Shards(output).ShouldBe([methods[0]]);
        estimates.ShouldContain("shard  1: est   7.1 min  (parallel   7.1, serial   0.0, classes 1)\n", Case.Sensitive, estimates);
        estimates.ShouldContain("shard  2: est   7.1 min  (parallel   7.1, serial   0.0, classes 1, the rest)\n", Case.Sensitive, estimates);
    }

    [Fact]
    public void A_class_is_balanced_by_the_median_of_its_times_so_one_slow_runner_does_not_move_it()
    {
        var history = Write(
            "history.tsv",
            $"{Packs}\t{Packs}.AgGridTests\tserial\t1800.0 600.0 600.0\t0.00 0.00 0.00\t1 1 1",
            $"{Packs}\t{Packs}.AgUiTests\tserial\t600.0 600.0 1800.0 1800.0\t0.00 0.00 0.00 0.00\t1 1 1 1");

        var (exitCode, _, estimates) = Split(history, Write("shards.txt", "x"));

        exitCode.ShouldBe(0, estimates);
        estimates.ShouldContain("shard  1: est  20.0 min  (parallel   0.0, serial  20.0, classes 1)\n", Case.Sensitive, estimates);
        estimates.ShouldContain("shard  2: est  10.0 min  (parallel   0.0, serial  10.0, classes 1, the rest)\n", Case.Sensitive, estimates);
    }

    [Fact]
    public void Only_classes_of_this_project_whose_source_still_exists_are_named()
    {
        var history = Write(
            "history.tsv",
            $"Fabric.Cli.Tests\tFabric.Cli.Tests.CliTests\tserial\t900.0\t0.00\t1",
            $"{Packs}\t{Packs}.NoSuchClassTests\tserial\t900.0\t0.00\t1",
            $"{Packs}\t{Packs}.AgGridTests\tserial\t60.0\t0.00\t1",
            $"{Packs}\t{Packs}.AgUiTests\tserial\t50.0\t0.00\t1");

        var (exitCode, output, estimates) = Split(history, Write("shards.txt", "x"));

        exitCode.ShouldBe(0, estimates);
        Shards(output).ShouldBe([$"{Packs}.AgGridTests"]);
        output.ShouldNotContain("NoSuchClassTests");
        output.ShouldNotContain("Fabric.Cli.Tests");
        estimates.ShouldContain("shard  1: est   1.0 min  (parallel   0.0, serial   1.0, classes 1)\n", Case.Sensitive, estimates);
        estimates.ShouldContain("shard  2: est   0.8 min  (parallel   0.0, serial   0.8, classes 1, the rest)\n", Case.Sensitive, "the rest shard runs AgUiTests, and no class of another project.");
    }

    [Fact]
    public void A_split_that_would_leave_a_shard_empty_is_build_test_shards_txt()
    {
        var history = Write("history.tsv", $"{Packs}\t{Packs}.AgGridTests\tserial\t60.0\t0.00\t1");
        var shards = Write("shards.txt", $"{Packs}.AgUiTests", $"{Packs}.AnthropicTests");

        var (exitCode, output, estimates) = Split(history, shards);

        exitCode.ShouldBe(0, estimates);
        Shards(output).ShouldBe([$"{Packs}.AgUiTests", $"{Packs}.AnthropicTests"]);
        estimates.ShouldContain("would leave a shard empty", Case.Sensitive, estimates);
    }

    [Fact]
    public void A_shard_runs_the_classes_of_the_split_it_is_given()
    {
        var shards = Write("shards.txt", $"{Packs}.AgGridTests");

        var (exitCode, output) = Shell.Run(Repository.Root, "bash", "build/test-shard.sh", "99", Path.Combine(work, "results"), shards);

        exitCode.ShouldBe(1, output);
        output.ShouldContain("There is no shard 99: the split names 1, and shard 2 runs the rest.", Case.Sensitive, output);
    }

    [Fact]
    public void A_class_of_another_test_project_is_in_no_shard_and_lengthens_none()
    {
        // The other test projects run in the fast stage (#987). Their times still inform the learned model.
        string[] packs =
        [
            $"{Packs}\t{Packs}.AgGridTests\tserial\t600.0\t0.00\t1",
            $"{Packs}\t{Packs}.AgUiTests\tserial\t500.0\t0.00\t1",
            $"{Packs}\t{Packs}.AgUiVueTests\tparallel\t400.0\t0.00\t1",
        ];
        var shards = Write("shards.txt", "x");

        var (exitCode, output, estimates) = Split(Write("history.tsv", packs), shards);
        var (exitCodeWith, outputWith, estimatesWith) = Split(
            Write("history.tsv", [$"Fabric.Core.Tests\tFabric.Core.Tests.Rendering.ConditionalFileTests\tserial\t900.0\t0.00\t1", .. packs, $"Fabric.Cli.Tests\tFabric.Cli.Tests.VersionOptionTests\tparallel\t800.0\t0.00\t1"]),
            shards);

        exitCode.ShouldBe(0, estimates);
        exitCodeWith.ShouldBe(0, estimatesWith);
        outputWith.ShouldNotContain("Fabric.Core.Tests");
        outputWith.ShouldNotContain("Fabric.Cli.Tests");
        Shards(outputWith).ShouldBe(Shards(output));
        Rest(estimates).ShouldNotBeNull(estimates);
        Rest(estimatesWith).ShouldBe(Rest(estimates), "the rest shard runs no class of another test project.");
    }

    [Fact]
    public void Only_the_listed_classes_are_placed_in_the_fewest_shards_that_keep_the_slowest_within_eleven_minutes()
    {
        // Three classes that run alone for 300 s each. Two fit one shard (600 s); three do not (900 s), and two shards do.
        string[] classes = [$"{Packs}.AgGridTests", $"{Packs}.AgUiTests", $"{Packs}.AgUiVueTests"];
        var history = Write("history.tsv", [.. classes.Select(name => $"{Packs}\t{name}\tserial\t300.0\t0.00\t1")]);
        var fallback = Write("shards.txt", "x", "y", "z");

        var (exitCodeOfTwo, two, estimatesOfTwo) = Split(history, fallback, "--only", Write("two.txt", classes[..2]));
        var (exitCodeOfThree, three, estimatesOfThree) = Split(history, fallback, "--only", Write("three.txt", classes));

        exitCodeOfTwo.ShouldBe(0, estimatesOfTwo);
        Shards(two).Length.ShouldBe(1, two);
        Shards(two)[0].Split(' ').ShouldBe(classes[..2], ignoreOrder: true);
        exitCodeOfThree.ShouldBe(0, estimatesOfThree);
        Shards(three).Length.ShouldBe(2, three);
        Shards(three).SelectMany(line => line.Split(' ')).ShouldBe(classes, ignoreOrder: true);
        estimatesOfThree.ShouldNotContain("the rest", Case.Sensitive, "a selective run has no shard for the rest.");
    }

    [Fact]
    public void Listed_classes_never_take_more_shards_than_a_full_run_has()
    {
        // 900 s each: no count keeps the slowest shard within eleven minutes, so they take the full run's two shards.
        string[] classes = [$"{Packs}.AgGridTests", $"{Packs}.AgUiTests", $"{Packs}.AgUiVueTests"];
        var history = Write("history.tsv", [.. classes.Select(name => $"{Packs}\t{name}\tserial\t900.0\t0.00\t1")]);

        var (exitCode, output, estimates) = Split(history, Write("shards.txt", "x"), "--only", Write("only.txt", classes));

        exitCode.ShouldBe(0, estimates);
        Shards(output).Length.ShouldBe(2, output);
        Shards(output).SelectMany(line => line.Split(' ')).ShouldBe(classes, ignoreOrder: true);
    }

    [Fact]
    public void A_listed_class_without_times_is_named_and_weighs_the_median_of_the_classes_with_times()
    {
        // KestrelEndpointsTests has no time yet: beside two classes of 300 s it counts 300 s, so the three take two shards.
        string[] classes = [$"{Packs}.AgGridTests", $"{Packs}.AgUiTests", $"{Packs}.KestrelEndpointsTests"];
        var history = Write(
            "history.tsv",
            $"{Packs}\t{Packs}.AgGridTests\tserial\t300.0\t0.00\t1",
            $"{Packs}\t{Packs}.AgUiTests\tserial\t300.0\t0.00\t1",
            $"{Packs}\t{Packs}.AnthropicTests\tserial\t300.0\t0.00\t1");

        var (exitCode, output, estimates) = Split(history, Write("shards.txt", "x", "y", "z"), "--only", Write("only.txt", classes));

        exitCode.ShouldBe(0, estimates);
        Shards(output).SelectMany(line => line.Split(' ')).ShouldBe(classes, ignoreOrder: true);
        Shards(output).Length.ShouldBe(2, output);
        output.ShouldNotContain("AnthropicTests", Case.Sensitive, "a class that is not listed is not placed.");
    }

    [Fact]
    public void A_listed_class_with_method_times_is_never_run_in_parts()
    {
        var methods = ClassMethods("ModuleScreenAccessibilityTests");
        var history = Write(
            "history.tsv",
            $"{Packs}\t{Packs}.ModuleScreenAccessibilityTests\tparallel\t1800.0\t0.00\t1",
            $"{Packs}\t{methods[0]}\tparallel\t600.0\t0.00\t1",
            $"{Packs}\t{methods[1]}\tparallel\t600.0\t0.00\t1",
            $"{Packs}\t{methods[2]}\tparallel\t600.0\t0.00\t1");

        var (exitCode, output, estimates) = Split(history, Write("shards.txt", "x", "y"), "--only", Write("only.txt", $"{Packs}.ModuleScreenAccessibilityTests"));

        exitCode.ShouldBe(0, estimates);
        Shards(output).ShouldBe([$"{Packs}.ModuleScreenAccessibilityTests"], "no shard line is empty, and no shard runs the rest of a class.");
        estimates.ShouldNotContain("No test times are cached", Case.Sensitive, "the history is read, not the list in its place.");
        output.ShouldNotContain('#' + methods[0].Split('#')[1]);
    }

    [Fact]
    public void An_empty_list_of_classes_prints_no_shard()
    {
        var history = Write("history.tsv", $"{Packs}\t{Packs}.AgGridTests\tserial\t300.0\t0.00\t1");

        var (exitCode, output, estimates) = Split(history, Write("shards.txt", "x", "y"), "--only", Write("only.txt"));

        exitCode.ShouldBe(0, estimates);
        Shards(output).ShouldBeEmpty(output);
        estimates.ShouldNotContain("No test times are cached", Case.Sensitive, "the history is read, not the list in its place.");
    }

    [Fact]
    public void Listed_classes_are_not_placed_without_a_history()
    {
        var (exitCode, output, estimates) = Split(Path.Combine(work, "missing.tsv"), Write("shards.txt", "x", "y"), "--only", Write("only.txt", $"{Packs}.AgGridTests"));

        exitCode.ShouldBe(2, output + estimates);
        Shards(output).ShouldBeEmpty(output);
    }

    [Fact]
    public void Nearly_every_class_listed_is_split_in_well_under_a_minute()
    {
        // A pack that most classes use selects most classes: 210 of the 220 of a history. The search for the shard count
        // starts where the estimated work says it can end, not at one shard (R8); from one it took minutes.
        string[] classes = [.. Directory.GetFiles(Path.Combine(Repository.Root, "tests", Packs), "*Tests.cs").Select(Path.GetFileNameWithoutExtension).Order(StringComparer.Ordinal).Take(220).Select(name => $"{Packs}.{name}")];
        classes.Length.ShouldBe(220, "the project has fewer test classes than this case names.");
        var history = Write("history.tsv", [.. classes.Select((name, index) => $"{Packs}\t{name}\t{(index % 3 == 0 ? "serial" : "parallel")}\t{20 + (index * 37 % 580)}.0\t{(index % 4 == 0 ? "0.00" : "1.50")}\t1")]);
        string[] listed = [.. classes.Where((_, index) => index % 22 != 21)];
        listed.Length.ShouldBe(210);
        var full = File.ReadAllLines(Path.Combine(Repository.Root, "build", "test-shards.txt")).Count(line => line.Length > 0 && !line.StartsWith('#')) + 1;
        var watch = System.Diagnostics.Stopwatch.StartNew();

        var (exitCode, output, estimates) = Split(history, Path.Combine(Repository.Root, "build", "test-shards.txt"), "--only", Write("only.txt", listed));

        watch.Stop();
        exitCode.ShouldBe(0, estimates);
        Shards(output).SelectMany(line => line.Split(' ')).ShouldBe(listed, ignoreOrder: true);
        Shards(output).Length.ShouldBeInRange(2, full);
        watch.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(60), "the plan job waits for the split.");
    }

    [Fact]
    public void The_workflow_runs_for_a_pull_request_that_is_opened_pushed_to_reopened_or_marked_ready()
    {
        var pullRequest = ((YamlMappingNode)Workflow()["on"])["pull_request"] as YamlMappingNode;

        pullRequest.ShouldNotBeNull("marking a draft ready for review must start the run that owes the shards (#987).");
        ((YamlSequenceNode)pullRequest["types"]).Children.Select(type => ((YamlScalarNode)type).Value)
            .ShouldBe(["opened", "synchronize", "reopened", "ready_for_review"]);
    }

    [Fact]
    public void The_workflow_plans_once_for_every_shard_from_the_changed_paths_the_diff_s_fingerprint_and_GitHub_s_record_of_runs()
    {
        var jobs = (YamlMappingNode)Workflow()["jobs"];
        jobs.Children.ShouldNotContainKey(new YamlScalarNode("split"), "the plan job splits.");
        jobs.Children.ShouldContainKey(new YamlScalarNode("plan"));
        var plan = Steps(jobs, "plan");
        var tests = (YamlMappingNode)jobs["tests"];
        var text = string.Join('\n', plan.Select(Text));

        Needs(jobs, "plan").ShouldBe(["profiles"]);
        Scalar((YamlMappingNode)jobs["plan"], "if").ShouldNotBeNull().ShouldContain("!cancelled()", Case.Sensitive, "a failed profiles job does not skip the plan.");
        var checkout = plan.First(step => Scalar(step, "uses")?.StartsWith("actions/checkout@", StringComparison.Ordinal) == true);
        Scalar((YamlMappingNode)checkout["with"], "fetch-depth").ShouldBe("0", "the fingerprint is the head's diff against the commit it shares with the base, and of earlier heads too; and the pack record is of an earlier commit of main (#1033).");
        string[] restored = [.. plan.Where(step => Scalar(step, "uses")?.StartsWith("actions/cache/restore@", StringComparison.Ordinal) == true)
            .Select(step => Scalar((YamlMappingNode)step["with"], "restore-keys")!)];
        restored.ShouldBe(["test-times-v2-"], "a cache entry decides nothing that is skipped: only the test times come from the cache.");
        text.ShouldContain("build/diff-fingerprint.sh HEAD^1 HEAD^2");
        text.ShouldNotContain("| sha256sum", Case.Sensitive, "the fingerprint is build/diff-fingerprint.sh's.");
        text.ShouldNotContain("build/test-inputs.sh", Case.Sensitive, "whether the pack record holds is decided by the paths changed since its commit, not by the base's fingerprint (#1033).");
        text.ShouldContain("build/ci-plan.sh");
        text.ShouldContain("--changed");
        text.ShouldContain("--fingerprint");
        text.ShouldContain("--passed");
        text.ShouldContain("--draft");
        text.ShouldContain("github.event.pull_request.draft");
        text.ShouldContain("build/test-shards.txt");

        // The two lookups in GitHub's record of runs, on a pull request, before the plan is made.
        var planning = plan.FindIndex(step => Scalar(step, "id") == "plan");
        var passed = plan.FindIndex(step => Scalar(step, "run") is { } run && run.Contains("build/ci-passed.sh", StringComparison.Ordinal));
        var packs = plan.FindIndex(step => Scalar(step, "run") is { } run && run.Contains("build/test-packs-fetch.sh", StringComparison.Ordinal));
        planning.ShouldBeGreaterThan(-1);
        Scalar(plan[planning], "run").ShouldNotBeNull().ShouldContain("build/ci-plan.sh");
        passed.ShouldBeInRange(0, planning - 1);
        packs.ShouldBeInRange(0, planning - 1);
        foreach (var lookup in (int[])[passed, packs])
        {
            Scalar(plan[lookup], "if").ShouldNotBeNull($"a push to main keeps and selects nothing: {plan[lookup]}").ShouldContain("github.event_name == 'pull_request'");
        }

        // The record is of a commit of main in the base's history, and the plan reads what changed since it (#1033).
        Scalar(plan[packs], "run").ShouldNotBeNull().ShouldContain("build/test-packs-fetch.sh \"$RUNNER_TEMP/test-packs\" HEAD^1");
        Scalar(plan[planning], "run")!.ShouldContain("--since \"$RUNNER_TEMP/test-packs/since.txt\"");
        Text(plan[planning]).ShouldNotContain("--inputs");
        Environment(plan[planning]).ShouldNotContainKey("INPUTS");

        Text(plan[passed]).ShouldContain("github.event.pull_request.number");
        Text(plan[passed]).ShouldContain("HEAD^1");
        Text(plan[passed]).ShouldContain("HEAD^2");

        // What the profiles job answered reaches the script as a value, never as script (R5).
        var script = Scalar(plan[planning], "run")!;
        script.ShouldNotContain("${{", Case.Sensitive, "an expression in the script's text is spliced into it before bash reads it.");
        script.ShouldContain("--affected \"$AFFECTED\"");
        plan[planning].Children.ShouldContainKey(new YamlScalarNode("env"));
        Scalar((YamlMappingNode)plan[planning]["env"], "AFFECTED").ShouldBe("${{ needs.profiles.outputs.affected || 'unknown' }}", "a failed profiles job does not fail the plan.");

        var outputs = (YamlMappingNode)((YamlMappingNode)jobs["plan"])["outputs"];
        foreach (var output in (string[])["selection", "reason", "shards", "matrix", "digest", "heavy"])
        {
            outputs.Children.ShouldContainKey(new YamlScalarNode(output));
        }

        var condition = Scalar(tests, "if").ShouldNotBeNull("the shards run only when the plan says they are owed.");
        condition.ShouldContain("needs.plan.outputs.heavy == 'run'");
        condition.ShouldContain("needs.plan.outputs.matrix != '[]'");
        Steps(jobs, "tests").ShouldContain(step => Scalar(step, "run") != null && Scalar(step, "run")!.Contains("build/test-shard.sh \"${{ matrix.shard }}\" \"$RUNNER_TEMP/test-results\" \"$RUNNER_TEMP/test-shards.txt\"", StringComparison.Ordinal));
    }

    [Fact]
    public void The_workflow_s_token_reads_the_repository_and_only_the_plan_job_s_two_lookups_read_the_runs()
    {
        var workflow = Workflow();
        var jobs = (YamlMappingNode)workflow["jobs"];

        workflow.Children.ShouldContainKey(new YamlScalarNode("permissions"), "without it the token has the repository's default rights.");
        Mapping(workflow["permissions"]).ShouldBe(new Dictionary<string, string> { ["contents"] = "read" });
        ((YamlMappingNode)jobs["plan"]).Children.ShouldContainKey(new YamlScalarNode("permissions"));
        Mapping(((YamlMappingNode)jobs["plan"])["permissions"]).ShouldBe(new Dictionary<string, string> { ["contents"] = "read", ["actions"] = "read" }, ignoreOrder: true);

        Environment(workflow).ShouldNotContainKey("GH_TOKEN");
        List<(string Job, YamlMappingNode Step)> withToken = [];
        foreach (var (name, job) in jobs.Children)
        {
            Environment((YamlMappingNode)job).ShouldNotContainKey("GH_TOKEN", $"the {name} job hands the token to every step.");
            withToken.AddRange(Steps(jobs, ((YamlScalarNode)name).Value!).Where(step => Environment(step).ContainsKey("GH_TOKEN")).Select(step => (((YamlScalarNode)name).Value!, step)));
        }

        withToken.Select(entry => entry.Job).ShouldBe(["plan", "plan"]);
        withToken.ShouldAllBe(entry => Environment(entry.Step)["GH_TOKEN"] == "${{ github.token }}");
        withToken.Count(entry => Scalar(entry.Step, "run") is { } run && run.Contains("build/ci-passed.sh", StringComparison.Ordinal)).ShouldBe(1);
        withToken.Count(entry => Scalar(entry.Step, "run") is { } run && run.Contains("build/test-packs-fetch.sh", StringComparison.Ordinal)).ShouldBe(1);
        withToken.ShouldAllBe(entry => Scalar(entry.Step, "run") != null && !Scalar(entry.Step, "run")!.Contains("build/ci-plan.sh", StringComparison.Ordinal), "the plan itself asks GitHub nothing.");
    }

    [Fact]
    public void The_workflow_lists_changed_paths_without_rename_detection()
    {
        // A moved file lists the path it left and the one it reached; with rename detection only the latter (R4).
        var jobs = (YamlMappingNode)Workflow()["jobs"];
        List<(string Job, string Line)> listings = [];
        foreach (var (name, _) in jobs.Children)
        {
            var job = ((YamlScalarNode)name).Value!;
            listings.AddRange(Steps(jobs, job).Select(step => Scalar(step, "run") ?? string.Empty).SelectMany(run => run.Split('\n'))
                .Where(line => line.Contains("git diff", StringComparison.Ordinal) && line.Contains("--name-only", StringComparison.Ordinal))
                .Select(line => (job, line.Trim())));
        }

        listings.Select(listing => listing.Job).ShouldBe(["plan", "profiles"], ignoreOrder: true);
        listings.ShouldAllBe(listing => listing.Line.Contains(" --no-renames", StringComparison.Ordinal));
    }

    [Fact]
    public void The_build_job_gives_the_verdict_first_and_only_a_full_run_records_times_and_packs_for_the_next_run()
    {
        var jobs = (YamlMappingNode)Workflow()["jobs"];
        var build = Steps(jobs, "build");
        var text = string.Join('\n', build.Select(Text));

        Scalar((YamlMappingNode)jobs["build"], "if").ShouldNotBeNull().ShouldContain("!cancelled()", Case.Sensitive, "a skipped required check would count as passing.");
        var verdict = build.FindIndex(step => Scalar(step, "run") is { } run && run.Contains("build/ci-verdict.sh", StringComparison.Ordinal));
        verdict.ShouldBeGreaterThan(-1);
        build.Take(verdict).ShouldAllBe(step => Scalar(step, "uses") != null && Scalar(step, "uses")!.StartsWith("actions/checkout@", StringComparison.Ordinal), "only the checkout the script comes from goes before the verdict.");
        build.Take(verdict).ShouldAllBe(step => Scalar(step, "if") == null, "the verdict is given on every run.");
        Scalar(build[verdict], "if").ShouldBeNull("the verdict is given on every run.");
        foreach (var result in (string[])["needs.plan.result", "needs.fast.result", "needs.tests.result", "needs.plan.outputs.heavy", "needs.plan.outputs.matrix", "needs.plan.outputs.reason"])
        {
            Text(build[verdict]).ShouldContain(result);
        }

        var check = build.FindIndex(step => Scalar(step, "run") is { } run && run.Contains("build/tests-all-ran.sh", StringComparison.Ordinal));
        var record = build.FindIndex(step => Scalar(step, "run") is { } run && run.Contains("build/test-history.sh", StringComparison.Ordinal));
        var save = build.FindIndex(step => Scalar(step, "uses") is { } uses && uses.StartsWith("actions/cache/save@", StringComparison.Ordinal) && Key(step).StartsWith("test-times-v2-", StringComparison.Ordinal));
        var packs = build.FindIndex(step => Scalar(step, "run") is { } run && run.Contains("build/test-packs.sh \"$(build/test-inputs.sh HEAD)\"", StringComparison.Ordinal));
        var uploadPacks = build.FindIndex(step => Scalar(step, "uses") is { } uses && uses.StartsWith("actions/upload-artifact@", StringComparison.Ordinal) && Scalar((YamlMappingNode)step["with"], "name") == "test-packs");
        check.ShouldBeGreaterThan(verdict);
        record.ShouldBeGreaterThan(check);
        save.ShouldBeGreaterThan(record);
        packs.ShouldBeGreaterThan(check);
        uploadPacks.ShouldBeGreaterThan(packs, "main's pack record is an artifact of its run, which no pull request's job can write (R2).");
        foreach (var step in build.Skip(verdict + 1))
        {
            Scalar(step, "if").ShouldNotBeNull($"a step after the verdict runs only when the reports are to be checked: {step}").ShouldContain("check == 'true'");
        }

        text.ShouldContain("--times");
        text.ShouldContain("--selected Fabric.Packs.Tests");
        foreach (var index in (int[])[record, save, packs, uploadPacks])
        {
            Scalar(build[index], "if")!.ShouldContain("needs.plan.outputs.selection == 'everything'", Case.Sensitive, "only a full run adds to the times and the pack record.");
        }

        Scalar(build[uploadPacks], "if")!.ShouldContain("github.event_name == 'push'", Case.Sensitive, "only main writes the pack record.");
        Scalar(build[save], "if")!.ShouldNotContain("github.event_name == 'push'");
        var upload = (YamlMappingNode)build[uploadPacks]["with"];
        Scalar(upload, "path").ShouldNotBeNull().ShouldEndWith("record.tsv");
        Scalar(upload, "retention-days").ShouldBe("30");
    }

    [Fact]
    public void The_record_job_leaves_a_passed_run_s_digest_as_an_artifact_and_no_cache_entry_decides_what_is_skipped()
    {
        var jobs = (YamlMappingNode)Workflow()["jobs"];
        jobs.Children.ShouldContainKey(new YamlScalarNode("record"));
        var record = Steps(jobs, "record");
        var condition = Scalar((YamlMappingNode)jobs["record"], "if").ShouldNotBeNull();

        Needs(jobs, "record").ShouldBe(["plan", "build", "profile"], ignoreOrder: true);
        condition.ShouldContain("needs.plan.outputs.digest != ''");
        condition.ShouldNotContain("always()", Case.Sensitive, "a record means the owed tests ran and passed.");
        condition.ShouldNotContain("cancelled()", Case.Sensitive, "a record means the owed tests ran and passed.");
        string.Join('\n', record.Select(Text)).ShouldContain("needs.plan.outputs.digest", Case.Sensitive, "the artifact's one file holds the digest.");
        record.ShouldNotContain(step => Scalar(step, "uses") != null && Scalar(step, "uses")!.StartsWith("actions/cache/", StringComparison.Ordinal), "a cache entry can be written by any job of an earlier commit of the pull request (R1).");
        var uploaded = record.SingleOrDefault(step => Scalar(step, "uses")?.StartsWith("actions/upload-artifact@", StringComparison.Ordinal) == true);
        uploaded.ShouldNotBeNull("the digest is kept with the run, in GitHub's record of it.");
        Scalar((YamlMappingNode)uploaded["with"], "name").ShouldBe("ci-passed-${{ needs.plan.outputs.digest }}");
        Scalar((YamlMappingNode)uploaded["with"], "retention-days").ShouldBe("7");

        List<string> keys = [];
        foreach (var (name, _) in jobs.Children)
        {
            keys.AddRange(Steps(jobs, ((YamlScalarNode)name).Value!).Where(step => Scalar(step, "uses") is { } uses && uses.StartsWith("actions/cache", StringComparison.Ordinal))
                .SelectMany(step => ((YamlMappingNode)step["with"]).Children.Where(entry => ((YamlScalarNode)entry.Key).Value is "key" or "restore-keys"))
                .Select(entry => ((YamlScalarNode)entry.Value).Value!));
        }

        keys.ShouldContain("test-times-v2-${{ github.run_id }}-${{ github.run_attempt }}");
        keys.ShouldNotContain(key => key.Contains("test-packs-v1-", StringComparison.Ordinal) || key.Contains("ci-passed-v1-", StringComparison.Ordinal), "the pack record and the kept results are GitHub's artifacts and runs, not cache entries.");
        string[] ofThePlan = [.. Steps(jobs, "plan").Concat(Steps(jobs, "build")).Where(step => Scalar(step, "uses") is { } uses && uses.StartsWith("actions/cache/", StringComparison.Ordinal))
            .SelectMany(step => ((YamlMappingNode)step["with"]).Children.Where(entry => ((YamlScalarNode)entry.Key).Value is "key" or "restore-keys"))
            .Select(entry => ((YamlScalarNode)entry.Value).Value!)];
        ofThePlan.Length.ShouldBe(5);
        ofThePlan.ShouldAllBe(key => key.StartsWith("test-times-v2-", StringComparison.Ordinal), "a history without loads and parts is not read.");
    }

    private static string[] Methods()
    {
        var (exitCode, output) = DotNet.Run(Repository.Root, new Dictionary<string, string>(), typeof(TestSplitTests).Assembly.Location, "-list", "methods");
        exitCode.ShouldBe(0, output);
        return [.. output.Split('\n').Select(line => line.Trim()).Where(line => line.StartsWith("Fabric.", StringComparison.Ordinal))];
    }

    /// <summary>A class's test methods, as the split names a part: <c>Namespace.Class#Method</c>, in order.</summary>
    private static string[] ClassMethods(string type) =>
        [.. Methods().Where(method => method.StartsWith($"{Packs}.{type}.", StringComparison.Ordinal)).Select(Part).Distinct().Order(StringComparer.Ordinal)];

    /// <summary><c>Namespace.Class.Method</c> as the times and the split name it: <c>Namespace.Class#Method</c>.</summary>
    private static string Part(string method) => $"{method[..method.LastIndexOf('.')]}#{method[(method.LastIndexOf('.') + 1)..]}";

    private static string Seconds(double seconds) => seconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);

    private static string Tests(IEnumerable<string> methods, string time) => string.Concat(methods.Select(method =>
    {
        var split = method.LastIndexOf('.');
        return $"""<test name="{method}" result="Pass" time="{time}" type="{method[..split]}" method="{method[(split + 1)..]}" />""";
    }));

    private static string Timed(string method, DateTimeOffset start, int seconds)
    {
        var split = method.LastIndexOf('.');
        var finish = start.AddSeconds(seconds);
        return $"""<test name="{method}" result="Pass" time="{seconds}" start-rtf="{start:yyyy-MM-ddTHH:mm:ss.fffffffzzz}" finish-rtf="{finish:yyyy-MM-ddTHH:mm:ss.fffffffzzz}" type="{method[..split]}" method="{method[(split + 1)..]}" />""";
    }

    /// <summary>The split's shards: its lines that are not comments.</summary>
    private static string[] Shards(string output) =>
        [.. output.Split('\n').Where(line => line.Length > 0 && !line.StartsWith('#'))];

    private static YamlMappingNode Workflow()
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(File.ReadAllText(Path.Combine(Repository.Root, ".github", "workflows", "ci.yml"))));
        return (YamlMappingNode)stream.Documents[0].RootNode;
    }

    /// <summary>The estimate of the shard that runs the rest, as the split prints it to stderr.</summary>
    private static string? Rest(string estimates) =>
        estimates.Split('\n').SingleOrDefault(line => line.EndsWith(", the rest)", StringComparison.Ordinal));

    private static List<YamlMappingNode> Steps(YamlMappingNode jobs, string job) =>
        [.. ((YamlSequenceNode)((YamlMappingNode)jobs[job])["steps"]).Children.Cast<YamlMappingNode>()];

    private static string? Scalar(YamlMappingNode node, string key) =>
        node.Children.TryGetValue(new YamlScalarNode(key), out var value) ? ((YamlScalarNode)value).Value : null;

    /// <summary>The jobs a job needs, whether the workflow names one or lists several.</summary>
    private static string[] Needs(YamlMappingNode jobs, string job) =>
        ((YamlMappingNode)jobs[job]).Children.TryGetValue(new YamlScalarNode("needs"), out var needs)
            ? needs is YamlSequenceNode list ? [.. list.Children.Select(node => ((YamlScalarNode)node).Value!)] : [((YamlScalarNode)needs).Value!]
            : [];

    /// <summary>What a step runs and is given: its script, its condition and the values of its environment.</summary>
    private static string Text(YamlMappingNode step) =>
        string.Join('\n', new[] { Scalar(step, "run"), Scalar(step, "if") }
            .Concat(step.Children.TryGetValue(new YamlScalarNode("env"), out var env) ? ((YamlMappingNode)env).Children.Values.Select(value => ((YamlScalarNode)value).Value) : []));

    /// <summary>A mapping of plain values, such as <c>permissions</c>.</summary>
    private static Dictionary<string, string> Mapping(YamlNode node) =>
        ((YamlMappingNode)node).Children.ToDictionary(entry => ((YamlScalarNode)entry.Key).Value!, entry => ((YamlScalarNode)entry.Value).Value!, StringComparer.Ordinal);

    /// <summary>The <c>env</c> of a workflow, a job or a step; empty where it has none.</summary>
    private static Dictionary<string, string> Environment(YamlMappingNode node) =>
        node.Children.TryGetValue(new YamlScalarNode("env"), out var env) ? Mapping(env) : [];

    /// <summary>The key a cache step saves or restores under.</summary>
    private static string Key(YamlMappingNode step) => Scalar((YamlMappingNode)step["with"], "key") ?? string.Empty;

    /// <summary>Runs the split with the options before the history and the fallback; what it prints to stderr comes back as the estimates.</summary>
    private (int ExitCode, string Output, string Estimates) Split(string history, string shards, params string[] options)
    {
        var estimates = Path.Combine(work, "estimates.txt");
        var (exitCode, output) = Shell.Run(Repository.Root, "bash", ["-c", "build/test-split.sh \"$@\" 2> \"$0\"", estimates, .. options, history, shards]);
        return (exitCode, output, File.Exists(estimates) ? File.ReadAllText(estimates) : string.Empty);
    }

    private string Write(string name, params string[] lines)
    {
        var path = Path.Combine(work, name);
        File.WriteAllLines(path, lines);
        return path;
    }
}
