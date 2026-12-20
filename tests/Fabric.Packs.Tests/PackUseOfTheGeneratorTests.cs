using System.Text.RegularExpressions;

namespace Fabric.Packs.Tests;

/// <summary>
/// The repository's packs come in two dictionaries (#987, rule 5). Reading all of the first is a use of every pack. The
/// second, the generator's, records no such reading: the generator reads them all only to find the base packs, and
/// takes every chosen option's pack by key (ADR-0001, ADR-0002), so a class that only generates is recorded for the
/// options it generated. That holds only while nothing but the generator is handed the second dictionary, which this
/// guards in the test sources.
/// </summary>
public sealed partial class PackUseOfTheGeneratorTests
{
    private static readonly string Sources = Path.Combine(Repository.Root, "tests", "Fabric.Packs.Tests");

    [Fact]
    public void The_generator_s_packs_are_only_ever_the_second_argument_of_a_generation()
    {
        List<string> elsewhere = [];
        var handed = 0;
        foreach (var (file, source) in SourceFiles())
        {
            var uses = GeneratorPacks().Count(source);
            var arguments = GeneratorPacksAsTheSecondArgument().Count(source);
            handed += arguments;
            if (uses != arguments)
            {
                elsewhere.Add($"{file}: {uses - arguments}");
            }
        }

        elsewhere.ShouldBeEmpty("the generator's packs record no reading of all of them; anything but Generator.New, AddModule and Regenerate takes Repository.Packs.Packs (AGENTS.md, #987).");
        handed.ShouldBeGreaterThan(0, "no test hands the generator its packs.");
    }

    [Fact]
    public void Every_generation_from_the_repository_s_packs_is_handed_the_generator_s()
    {
        string[] recordingEveryPack = [.. SourceFiles().Where(entry => GenerationFromAllPacks().IsMatch(entry.Source)).Select(entry => $"{entry.File}: {GenerationFromAllPacks().Count(entry.Source)}")];

        recordingEveryPack.ShouldBeEmpty("hand Generator.New, AddModule and Regenerate the repository's GeneratorPacks, not Repository.Packs.Packs: a generation handed the dictionary whose every reading is a use records its class for every pack (AGENTS.md, #987).");
    }

    /// <summary>The test project's sources, each with its path under the project.</summary>
    private static IEnumerable<(string File, string Source)> SourceFiles() =>
        Directory.EnumerateFiles(Sources, "*.cs", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(Sources, file))
            .Where(file => !file.StartsWith("bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal) && !file.StartsWith("obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .Select(file => (file, File.ReadAllText(Path.Combine(Sources, file))));

    [GeneratedRegex(@"\bRepository\s*\.\s*GeneratorPacks\b")]
    private static partial Regex GeneratorPacks();

    [GeneratedRegex(@"\bGenerator\s*\.\s*(?:New|AddModule|Regenerate)\s*\(\s*[^,()]+,\s*Repository\s*\.\s*GeneratorPacks\b")]
    private static partial Regex GeneratorPacksAsTheSecondArgument();

    [GeneratedRegex(@"\bGenerator\s*\.\s*(?:New|AddModule|Regenerate)\s*\(\s*[^,()]+,\s*Repository\s*\.\s*Packs\s*\.\s*Packs\b")]
    private static partial Regex GenerationFromAllPacks();
}
