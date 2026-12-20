using System.Collections;
using System.Diagnostics.CodeAnalysis;
using Fabric.Core.Packs;

namespace Fabric.Packs.Tests;

/// <summary>
/// Packs by option that record, for the test class that is running, each option asked for, whether a pack is found or
/// not: a pull request can add the pack that is missing today (#987). Reading all of them is a use of every pack,
/// recorded as <c>*</c>, unless <paramref name="enumerationIsUse"/> is false: the generator reads all of its packs only
/// to find the base packs, which are no option's, and takes every chosen option's pack by key.
/// </summary>
internal sealed class RecordedPacks(IReadOnlyDictionary<string, PackManifest> packs, PackUseLog log, bool enumerationIsUse) : IReadOnlyDictionary<string, PackManifest>
{
    public IEnumerable<string> Keys
    {
        get
        {
            ReadAll();
            return packs.Keys;
        }
    }

    public IEnumerable<PackManifest> Values
    {
        get
        {
            ReadAll();
            return packs.Values;
        }
    }

    public int Count
    {
        get
        {
            ReadAll();
            return packs.Count;
        }
    }

    public PackManifest this[string key]
    {
        get
        {
            log.Record(PackUse.TestClass, key);
            return packs[key];
        }
    }

    public bool ContainsKey(string key)
    {
        log.Record(PackUse.TestClass, key);
        return packs.ContainsKey(key);
    }

    public bool TryGetValue(string key, [MaybeNullWhen(false)] out PackManifest value)
    {
        log.Record(PackUse.TestClass, key);
        return packs.TryGetValue(key, out value);
    }

    public IEnumerator<KeyValuePair<string, PackManifest>> GetEnumerator()
    {
        ReadAll();
        return packs.GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    private void ReadAll()
    {
        if (enumerationIsUse)
        {
            log.Record(PackUse.TestClass, PackUse.Everything);
        }
    }
}
