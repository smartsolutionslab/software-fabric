using System.Diagnostics;
using System.Text;

namespace Fabric.Packs.Tests;

/// <summary>
/// Which option packs each test class asked for (#987): pairs of a test class and an option, where the option <c>*</c>
/// is every pack and the class <c>*</c> is no test class. With a path, each new pair is also appended to that file once,
/// as <c>&lt;class&gt;&lt;tab&gt;&lt;option&gt;</c>; build/test-packs.sh makes the pack record from the shards' files.
/// Other logs may append to the same file at the same time, in this process or another (a test runner a test starts
/// inherits the path): each line is written whole, in one write, while the file is open for this writer alone, and a
/// writer that finds it open waits for it, at most <see cref="WaitForTheFile"/>, and fails after that.
/// </summary>
internal sealed class PackUseLog(string? path = null)
{
    private static readonly TimeSpan WaitForTheFile = TimeSpan.FromSeconds(30);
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
                Append(path, Encoding.UTF8.GetBytes($"{testClass}\t{option}\n"));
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

    // FileShare.None is an exclusive lock on every platform; without it two writers on Unix, where FileMode.Append
    // seeks to the end instead of opening with O_APPEND, write over each other's lines. No buffer: one write a line.
    private static void Append(string file, byte[] line)
    {
        var waited = Stopwatch.StartNew();
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                using var stream = new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.None, bufferSize: 0);
                stream.Write(line);
                return;
            }
            catch (IOException exception) when (exception is not DirectoryNotFoundException && waited.Elapsed < WaitForTheFile)
            {
                // Another writer has the file open, for the time one line takes.
                if (attempt < 20)
                {
                    Thread.Yield();
                }
                else
                {
                    Thread.Sleep(1);
                }
            }
        }
    }
}
