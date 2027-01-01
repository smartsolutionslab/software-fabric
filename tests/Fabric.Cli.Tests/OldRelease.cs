namespace Fabric.Cli.Tests;

/// <summary>
/// The old fabric all tests of a class upgrade from, made once (#1147): its packs are a copy of every file under
/// <c>packs/</c>, which no test writes to afterwards. A class nests its own, which writes the packs as that release had them.
/// </summary>
public abstract class OldRelease : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("fabric-old-release-").FullName;

    /// <param name="version">The version it reports and records.</param>
    /// <param name="writePacks">Writes its packs into the directory given.</param>
    protected OldRelease(string version, Action<string> writePacks)
    {
        ArgumentNullException.ThrowIfNull(writePacks);

        var packs = Path.Combine(root, "packs");
        writePacks(packs);
        Fabric = OldFabric.Create(root, version, Paths.RepositoryCatalog, packs);
    }

    public string Fabric { get; }

    public void Dispose()
    {
        Directory.Delete(root, recursive: true);
        GC.SuppressFinalize(this);
    }
}
