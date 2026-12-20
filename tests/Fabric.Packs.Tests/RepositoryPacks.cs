using Fabric.Core.Packs;

namespace Fabric.Packs.Tests;

/// <summary>
/// The repository's packs as loaded, handed out so that what a test class asks of them is recorded (#987): each option
/// asked for by key, every pack when all of them are read, and every pack when the errors of loading them are read,
/// since any pack can add one.
/// </summary>
internal sealed class RepositoryPacks(PackLoadResult loaded, PackUseLog log)
{
    /// <summary>The packs by option; see <see cref="RecordedPacks"/>.</summary>
    public IReadOnlyDictionary<string, PackManifest> Packs { get; } = new RecordedPacks(loaded.Packs, log, enumerationIsUse: true);

    /// <summary>Every problem found while loading; reading it is a use of every pack.</summary>
    public IReadOnlyList<string> Errors
    {
        get
        {
            log.Record(PackUse.TestClass, PackUse.Everything);
            return loaded.Errors;
        }
    }
}
