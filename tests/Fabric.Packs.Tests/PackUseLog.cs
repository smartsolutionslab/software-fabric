namespace Fabric.Packs.Tests;

/// <summary>
/// Which option packs each test class asked for (#987): pairs of a test class and an option, where the option <c>*</c>
/// is every pack and the class <c>*</c> is no test class. With a path, each new pair is also appended to that file once,
/// as <c>&lt;class&gt;&lt;tab&gt;&lt;option&gt;</c>; build/test-packs.sh makes the pack record from the shards' files.
/// </summary>
internal sealed class PackUseLog(string? path = null)
{
    private readonly Lock gate = new();
    private readonly Dictionary<string, HashSet<string>> used = new(StringComparer.Ordinal);

    public void Record(string testClass, string option)
    {
        lock (gate)
        {
            if (!used.TryGetValue(testClass, out var options))
            {
                used[testClass] = options = new HashSet<string>(StringComparer.Ordinal);
            }

            if (options.Add(option) && path is not null)
            {
                File.AppendAllText(path, $"{testClass}\t{option}\n");
            }
        }
    }

    /// <summary>The options recorded for the test class; none for a class that asked for no pack.</summary>
    public IEnumerable<string> Recorded(string testClass)
    {
        lock (gate)
        {
            return used.TryGetValue(testClass, out var options) ? [.. options] : [];
        }
    }
}
