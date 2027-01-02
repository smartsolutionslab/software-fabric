using System.Text.Json;
using Fabric.Core.Choices;
using Fabric.Core.Generation;
using Fabric.Core.Rendering;

namespace Fabric.Packs.Tests;

/// <summary>What the generator writes for every profile and every combination of the matrix, each with a module, without building any.</summary>
internal static class GeneratedProjects
{
    private const string Module = "billing";

    private static readonly Lazy<List<(string Project, RenderedFile File)>> Written = new(() => [.. Generate()]);

    /// <summary>
    /// Each file once per content, with the first project that has it; a use of every pack for each class that reads them,
    /// since the packs are only read while the first one asks.
    /// </summary>
    public static IReadOnlyList<(string Project, RenderedFile File)> DistinctFiles
    {
        get
        {
            PackUse.RecordEverything();
            return Written.Value;
        }
    }

    private static IEnumerable<(string Project, RenderedFile File)> Generate() =>
        ChoiceSets()
            .SelectMany(set => Files(set.Profile, set.Overrides).Select(file => (set.Project, File: file)))
            .DistinctBy(written => (written.File.Path, written.File.Content));

    private static IEnumerable<(string Project, string? Profile, IReadOnlyList<string> Overrides)> ChoiceSets()
    {
        foreach (var profile in Repository.Catalog.Profiles.Keys)
        {
            yield return (profile, profile, []);
        }

        using var matrix = JsonDocument.Parse(File.ReadAllText(Path.Combine(Repository.Root, "build", "matrix.json")));
        foreach (var combination in matrix.RootElement.GetProperty("combinations").EnumerateArray())
        {
            var name = combination.GetProperty("name").GetString().ShouldNotBeNull();
            var (overrides, errors) = ChoiceSetFile.Read(combination.GetProperty("choices").GetRawText(), name);
            errors.ShouldBeEmpty();
            yield return (name, null, overrides);
        }
    }

    private static IEnumerable<RenderedFile> Files(string? profile, IReadOnlyList<string> overrides)
    {
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", profile, overrides);
        generated.Errors.ShouldBeEmpty();
        var record = FabricFile.Read(
            new StringReader(generated.Files.Single(file => file.Path == FabricFile.FileName).Content),
            FabricFile.FileName);
        var addition = Generator.AddModule(Repository.Catalog, Repository.GeneratorPacks, record, Module, []);
        addition.Errors.ShouldBeEmpty();
        return addition.Project ?? generated.Files.Concat(addition.Created);
    }
}
