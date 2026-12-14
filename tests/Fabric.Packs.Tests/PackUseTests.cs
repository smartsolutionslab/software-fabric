using Fabric.Core.Choices;
using Fabric.Core.Packs;

namespace Fabric.Packs.Tests;

/// <summary>
/// A full run records which option packs each test class asked for (#987, rule 5), so a pull request that changes one
/// pack runs the classes that used it. The repository's packs are handed out as <see cref="RecordedPacks"/>: a lookup
/// by option records that option for the test class that is running, found or not, and reading all of them records
/// <c>*</c>, every pack; except through the dictionary the generator is given, which reads all of them only to find
/// the base packs. A <see cref="PackUseLog"/> keeps the pairs, and appends each once to its file when it has one.
/// </summary>
public sealed class PackUseTests : IDisposable
{
    private static readonly string Class = typeof(PackUseTests).FullName!;

    private readonly string work = Directory.CreateTempSubdirectory("fabric-pack-use-").FullName;
    private readonly StandIns standIns = new();

    public void Dispose()
    {
        standIns.Dispose();
        Directory.Delete(work, recursive: true);
    }

    [Fact]
    public void A_generated_project_records_exactly_the_options_its_profile_chooses_for_the_class_that_generated_it()
    {
        var choices = ChoiceResolver.Resolve(Repository.Catalog, "lean-crud", []).Choices;
        choices.ShouldNotBeNull();
        string[] chosen = [.. choices.Project.Concat(choices.ModuleDefaults).SelectMany(entry => entry.Value.Select(option => $"{entry.Key}.{option}"))];
        chosen.ShouldNotBeEmpty();

        using var project = new GeneratedProject("lean-crud");

        PackUse.Log.Recorded(Class).ShouldBe(chosen, ignoreOrder: true, "the generator takes each chosen option's pack by key; finding the base packs among all of them is no use of every pack.");
    }

    [Fact]
    public void A_lookup_by_option_records_the_option_for_the_running_test_class_whether_a_pack_is_found_or_not()
    {
        var log = new PackUseLog();
        var packs = Packs(log, enumerationIsUse: true);

        packs["backend.x"].Option.ShouldBe("backend.x");
        packs.TryGetValue("backend.missing", out _).ShouldBeFalse();
        packs.ContainsKey("frontend.missing").ShouldBeFalse();
        packs.ContainsKey("backend.y").ShouldBeTrue();
        packs.TryGetValue("backend.y", out var found).ShouldBeTrue();

        found!.Option.ShouldBe("backend.y");
        log.Recorded(Class).ShouldBe(["backend.x", "backend.missing", "frontend.missing", "backend.y"], ignoreOrder: true, "a pack that is missing today is one a pull request can add.");
        log.Recorded("Fabric.Packs.Tests.AnotherTests").ShouldBeEmpty();
    }

    [Theory]
    [InlineData("enumeration")]
    [InlineData("keys")]
    [InlineData("values")]
    [InlineData("count")]
    public void Reading_all_the_packs_records_every_pack(string reading)
    {
        var log = new PackUseLog();

        Read(Packs(log, enumerationIsUse: true), reading).ShouldBe(2);

        log.Recorded(Class).ShouldBe(["*"]);
    }

    [Theory]
    [InlineData("enumeration")]
    [InlineData("keys")]
    [InlineData("values")]
    [InlineData("count")]
    public void Reading_all_the_packs_the_generator_is_given_records_nothing(string reading)
    {
        var log = new PackUseLog();
        var packs = Packs(log, enumerationIsUse: false);

        Read(packs, reading).ShouldBe(2);
        log.Recorded(Class).ShouldBeEmpty();

        packs.ContainsKey("backend.x").ShouldBeTrue();
        log.Recorded(Class).ShouldBe(["backend.x"], "a lookup by option is recorded in either mode.");
    }

    [Fact]
    public void A_log_with_a_file_appends_each_pair_once_as_class_tab_option()
    {
        var path = Path.Combine(work, "pack-use-1.tsv");
        var log = new PackUseLog(path);
        var packs = Packs(log, enumerationIsUse: true);

        packs.ContainsKey("backend.x").ShouldBeTrue();
        packs["backend.x"].Option.ShouldBe("backend.x");
        packs.ContainsKey("backend.missing").ShouldBeFalse();
        packs.Count.ShouldBe(2);
        packs.Values.Count().ShouldBe(2);
        packs.ContainsKey("backend.x").ShouldBeTrue();

        File.ReadAllLines(path).ShouldBe([$"{Class}\tbackend.x", $"{Class}\tbackend.missing", $"{Class}\t*"]);
        log.Recorded(Class).ShouldBe(["backend.x", "backend.missing", "*"], ignoreOrder: true);
    }

    [Fact]
    public void A_log_without_a_file_keeps_its_pairs_in_memory_only()
    {
        var log = new PackUseLog();

        Packs(log, enumerationIsUse: true).ContainsKey("backend.x").ShouldBeTrue();

        log.Recorded(Class).ShouldBe(["backend.x"]);
        Directory.EnumerateFileSystemEntries(work).ShouldBeEmpty();
    }

    [Fact]
    public async Task Several_logs_on_one_file_written_at_the_same_time_lose_no_line_and_tear_none()
    {
        // The stand-in for several processes (a test runner and the runners it starts inherit FABRIC_PACK_USE): each
        // log has its own lock and opens the file itself, so nothing in this process orders their writes.
        const int Writers = 8;
        const int PairsEach = 2000;
        var path = Path.Combine(work, "pack-use-shared.tsv");
        var logs = Enumerable.Range(0, Writers).Select(_ => new PackUseLog(path)).ToArray();
        using var together = new Barrier(Writers);

        var writers = logs
            .Select((log, writer) => Task.Factory.StartNew(
                () =>
                {
                    together.SignalAndWait();
                    for (var pair = 0; pair < PairsEach; pair++)
                    {
                        log.Record($"Fabric.Packs.Tests.Writer{writer}Tests", $"backend.option-{writer}-{pair}");
                    }
                },
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default))
            .ToArray();
        await Task.WhenAll(writers).WaitAsync(TestContext.Current.CancellationToken);

        var recorded = Enumerable.Range(0, Writers)
            .SelectMany(writer => Enumerable.Range(0, PairsEach).Select(pair => $"Fabric.Packs.Tests.Writer{writer}Tests\tbackend.option-{writer}-{pair}"))
            .ToHashSet(StringComparer.Ordinal);
        var content = File.ReadAllText(path);
        var lines = content.Split('\n')[..^1];
        string[] torn = [.. lines.Where(line => !recorded.Contains(line))];
        string[] lost = [.. recorded.Except(lines, StringComparer.Ordinal).Order(StringComparer.Ordinal)];

        content.ShouldEndWith("\n");
        torn.Length.ShouldBe(0, $"{torn.Length} of {lines.Length} lines are no pair that was recorded; the first: {string.Join(" | ", torn.Take(3))}");
        lost.Length.ShouldBe(0, $"{lost.Length} of {recorded.Count} recorded pairs are not in the file; the first: {string.Join(" | ", lost.Take(3))}");
        lines.Length.ShouldBe(recorded.Count, "each pair is in the file once.");
    }

    /// <summary>Reads all of the packs in one of the ways a dictionary offers, and returns how many there are.</summary>
    private static int Read(RecordedPacks packs, string reading) => reading switch
    {
        "enumeration" => packs.Select(entry => entry.Key).ToList().Count,
        "keys" => packs.Keys.ToList().Count,
        "values" => packs.Values.ToList().Count,
        "count" => packs.Count,
        _ => throw new ArgumentOutOfRangeException(nameof(reading), reading, "not a way to read all the packs."),
    };

    /// <summary>Two packs, backend.x and backend.y, recorded into the log.</summary>
    private RecordedPacks Packs(PackUseLog log, bool enumerationIsUse) =>
        new RecordedPacks(
            new Dictionary<string, PackManifest>(StringComparer.Ordinal) { ["backend.x"] = standIns.For("backend.x"), ["backend.y"] = standIns.For("backend.y") },
            log,
            enumerationIsUse);
}
