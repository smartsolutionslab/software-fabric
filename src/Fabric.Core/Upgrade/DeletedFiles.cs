namespace Fabric.Core.Upgrade;

/// <summary>
/// What becomes of files the project deleted when the new generator writes them under another name (#1095, ADR-0016 D8).
/// A three-way merge knows a file by its path alone: to it the old name is gone on both sides and the new one is new.
/// </summary>
internal static class DeletedFiles
{
    /// <summary>The part of two files' text that is the same, from which on they are one file renamed: git's own default.</summary>
    private const double Alike = 0.5;

    /// <summary>
    /// The same within one folder, where a small file may name the renamed type in most of its lines: what
    /// <c>SampleIdTests.cs</c> and <c>SampleIdentifierTests.cs</c> share is less than half.
    /// </summary>
    private const double AlikeInOneFolder = 0.3;

    /// <summary>
    /// The files the project deleted that <paramref name="theirs"/> has under another name, by the new name. Each file only
    /// theirs has is matched to the file only the base has that is most like it once the old file's name is written as the
    /// new one's in its text, the nearest path first among equals, so a file every module has is matched within its module.
    /// </summary>
    /// <param name="read">The text of a path in the base (<c>true</c>) or in theirs (<c>false</c>).</param>
    public static IReadOnlyList<DeletedRename> Renamed(
        IReadOnlySet<string> mergeBase,
        IReadOnlySet<string> project,
        IReadOnlySet<string> theirs,
        Func<string, bool, string> read)
    {
        List<string> dropped = [.. mergeBase.Where(path => !theirs.Contains(path)).Order(StringComparer.Ordinal)];
        if (dropped.TrueForAll(project.Contains))
        {
            return [];
        }

        var sources = dropped.ConvertAll(path => (Path: path, Text: read(path, true)));
        List<DeletedRename> renamed = [];
        foreach (var added in theirs.Where(path => !mergeBase.Contains(path) && !project.Contains(path)).Order(StringComparer.Ordinal))
        {
            var lines = Lines(read(added, false));
            var source = sources
                .Select(candidate => (candidate.Path, Similarity: Similarity(Lines(Named(candidate.Text, candidate.Path, added)), lines)))
                .Where(candidate => candidate.Similarity >= (Folder(candidate.Path) == Folder(added) ? AlikeInOneFolder : Alike))
                .OrderByDescending(candidate => candidate.Similarity)
                .ThenByDescending(candidate => candidate.Path.AsSpan().CommonPrefixLength(added))
                .Select(candidate => candidate.Path)
                .FirstOrDefault();
            if (source is not null && !project.Contains(source))
            {
                renamed.Add(new DeletedRename(source, added));
            }
        }

        return renamed;
    }

    /// <summary>
    /// The files among <paramref name="added"/>, which no rename explains, whose nearest folder of the base the project
    /// deleted every file of, or a file the new generator no longer writes.
    /// </summary>
    public static IReadOnlyList<BesideDeleted> Beside(
        IEnumerable<string> added,
        IReadOnlySet<string> mergeBase,
        IReadOnlySet<string> project,
        IReadOnlySet<string> theirs,
        IReadOnlyList<DeletedRename> renamed)
    {
        var explained = renamed.Select(rename => rename.From).ToHashSet(StringComparer.Ordinal);
        List<string> deleted = [.. mergeBase.Where(path => !project.Contains(path)).Order(StringComparer.Ordinal)];
        List<BesideDeleted> beside = [];
        foreach (var path in deleted.Count == 0 ? [] : added)
        {
            var folder = Folder(path);
            while (folder.Length > 0 && !mergeBase.Any(file => file.StartsWith(folder, StringComparison.Ordinal)))
            {
                folder = Folder(folder[..^1]);
            }

            if (folder.Length > 0 && !project.Any(file => file.StartsWith(folder, StringComparison.Ordinal)))
            {
                beside.Add(new BesideDeleted(path, folder, []));
                continue;
            }

            List<string> gone = [.. deleted.Where(file => Folder(file) == folder && !theirs.Contains(file) && !explained.Contains(file))];
            if (gone.Count > 0)
            {
                beside.Add(new BesideDeleted(path, null, gone));
            }
        }

        return beside;
    }

    /// <summary>The path's folder, ending in a slash; empty for a file at the top.</summary>
    private static string Folder(string path) => path[..(path.LastIndexOf('/') + 1)];

    /// <summary>The old file's text with its name, that of its type in a C# file, written as the new file's.</summary>
    private static string Named(string text, string path, string added) =>
        Name(path) is { Length: > 0 } name ? text.Replace(name, Name(added), StringComparison.Ordinal) : text;

    /// <summary>The file's name up to its first dot; empty for a dotfile.</summary>
    private static string Name(string path) => path[(path.LastIndexOf('/') + 1)..].Split('.')[0];

    /// <summary>How often a text has each line, without indentation and blank lines.</summary>
    private static Dictionary<string, int> Lines(string text) =>
        text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .CountBy(line => line, StringComparer.Ordinal)
            .ToDictionary(StringComparer.Ordinal);

    /// <summary>The characters in lines both have, as a part of the longer text's; 0 when either is empty.</summary>
    private static double Similarity(Dictionary<string, int> one, Dictionary<string, int> other)
    {
        var longest = Math.Max(Length(one), Length(other));
        return longest == 0
            ? 0
            : (double)one.Sum(line => line.Key.Length * Math.Min(line.Value, other.GetValueOrDefault(line.Key))) / longest;
    }

    private static int Length(Dictionary<string, int> lines) => lines.Sum(line => line.Key.Length * line.Value);
}
