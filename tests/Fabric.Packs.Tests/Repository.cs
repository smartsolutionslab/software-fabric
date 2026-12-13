using Fabric.Core.Catalog;
using Fabric.Core.Choices;
using Fabric.Core.Packs;

namespace Fabric.Packs.Tests;

internal static class Repository
{
    // In this order: each is read from the one before it.
    private static readonly string RootDirectory = Locate();
    private static readonly CatalogModel LoadedCatalog = CatalogReader.ReadFile(Path.Combine(RootDirectory, "catalog", "catalog.yaml"));
    private static readonly PackLoadResult Loaded = PackLoader.Load(Path.Combine(RootDirectory, "packs"), LoadedCatalog);

    /// <summary>
    /// The repository's directory. A test class that reads the repository's files itself can read any pack's, so asking
    /// for it is recorded as a use of every pack (#987).
    /// </summary>
    public static string Root
    {
        get
        {
            PackUse.RecordEverything();
            return UnrecordedRoot;
        }
    }

    /// <summary>The catalog; reading it is no use of a pack.</summary>
    public static CatalogModel Catalog => LoadedCatalog;

    /// <summary>
    /// The packs. Each option asked for is recorded for the test class that is running, and reading all of them as a use
    /// of every pack (#987).
    /// </summary>
    public static PackLoadResult Packs { get; } = Loaded with { Packs = new RecordedPacks(Loaded.Packs, PackUse.Log, enumerationIsUse: true) };

    /// <summary>
    /// The same packs for the generator, and for nothing else: the packs argument of Generator.New, AddModule and
    /// Regenerate. Reading all of them is not recorded, since the generator does so only to find the base packs and takes
    /// every chosen option's pack by key; PackUseOfTheGeneratorTests fails for any other use.
    /// </summary>
    public static IReadOnlyDictionary<string, PackManifest> GeneratorPacks { get; } = new RecordedPacks(Loaded.Packs, PackUse.Log, enumerationIsUse: false);

    /// <summary>The repository's directory, for the helpers that prepare a generation; asking is not recorded.</summary>
    internal static string UnrecordedRoot => RootDirectory;

    /// <summary>The packs, for the helpers that prepare a generation; nothing asked of them is recorded.</summary>
    internal static IReadOnlyDictionary<string, PackManifest> UnrecordedPacks => Loaded.Packs;

    /// <summary>The catalog's profiles whose resolved project choices include <paramref name="option"/> of <paramref name="dimension"/>.</summary>
    public static IReadOnlyList<string> ProfilesChoosing(string dimension, string option) =>
        [.. Catalog.Profiles.Keys.Where(profile => Chooses(profile, dimension, option))];

    /// <summary>
    /// The catalog's profiles whose resolved project choices do not include <paramref name="option"/> of
    /// <paramref name="dimension"/>, whether the dimension holds another option or is not active.
    /// </summary>
    public static IReadOnlyList<string> ProfilesNotChoosing(string dimension, string option) =>
        [.. Catalog.Profiles.Keys.Where(profile => !Chooses(profile, dimension, option))];

    private static bool Chooses(string profile, string dimension, string option)
    {
        var choices = ChoiceResolver.Resolve(Catalog, profile, []).Choices
            ?? throw new InvalidOperationException($"profile '{profile}' does not resolve.");
        return choices.Project.TryGetValue(dimension, out var options) && options.Contains(option);
    }

    private static string Locate()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Fabric.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Fabric.slnx not found above the test output directory.");
    }
}
