using System.Xml;
using System.Xml.Linq;

namespace Fabric.Core.Upgrade;

/// <summary>
/// The packages a merge lists twice in one project file (#1171): the project and the generator each added an entry on
/// lines of their own, which git merges without a conflict. It reports only; which entry stays is the project's decision.
/// </summary>
public static class DuplicatePackages
{
    private static readonly string[] Items = ["PackageVersion", "PackageReference", "GlobalPackageReference"];

    public static bool IsProjectFile(string path) => Path.GetExtension(path) is ".csproj" or ".props" or ".targets";

    /// <summary>
    /// The packages <paramref name="merged"/>, which may hold git's conflict markers, lists more than once where neither
    /// <paramref name="project"/> nor <paramref name="theirs"/> does; <c>null</c> when it is no XML, so nobody can tell.
    /// Entries under different conditions, and the two sides of one conflict, are no duplicates.
    /// </summary>
    public static IReadOnlyList<DuplicatePackage>? Find(
        string path,
        string project,
        string theirs,
        string merged)
    {
        var lines = Lines(merged);
        if (Read(lines.Where(line => line.FromTheirs != true)) is not { } ours || Read(lines.Where(line => line.FromTheirs != false)) is not { } others)
        {
            return null;
        }

        // An entry both sides read alike counts once; any other is two readings, of which a resolved file holds one.
        var shared = ours.Select(Reading).Intersect(others.Select(Reading)).ToHashSet(StringComparer.Ordinal);
        List<PackageEntry> entries =
        [
            .. ours.Select(entry => shared.Contains(Reading(entry)) ? entry with { Conflict = 0 } : InConflict(entry, fromTheirs: false)),
            .. others.Where(entry => !shared.Contains(Reading(entry))).Select(entry => InConflict(entry, fromTheirs: true)),
        ];
        var (projectKeys, theirKeys) = (Keys(project), Keys(theirs));
        return
        [
            .. entries.OrderBy(entry => entry.Line)
                .GroupBy(entry => (entry.Item.ToUpperInvariant(), entry.Package.ToUpperInvariant()))
                .Select(package => new DuplicatePackage(path, Duplicated([.. package], projectKeys, theirKeys)))
                .Where(duplicate => duplicate.Entries.Count > 0),
        ];
    }

    private static string Reading(PackageEntry entry) => $"{entry.Line}\n{Key(entry)}\n{entry.Metadata}";

    /// <summary>A conflict inside the entry, which its first line does not show, is told from others by that line.</summary>
    private static PackageEntry InConflict(PackageEntry entry, bool fromTheirs) =>
        entry with { Conflict = entry.Conflict == 0 ? -entry.Line : entry.Conflict, FromTheirs = fromTheirs };

    /// <summary>The entries of one package that overlap with another of it, unless one side lists those two itself.</summary>
    private static List<PackageEntry> Duplicated(
        List<PackageEntry> entries,
        Dictionary<string, int> project,
        Dictionary<string, int> theirs)
    {
        var merged = entries.GroupBy(Key).ToDictionary(same => same.Key, Resolved, StringComparer.Ordinal);
        return [.. entries.Where(entry => entries.Exists(other => !ReferenceEquals(entry, other) && Overlap(entry, other) &&
            !Has(project, entry, other, merged) && !Has(theirs, entry, other, merged)))];
    }

    /// <summary>How many of them a resolved file can list: of each conflict, one side's.</summary>
    private static int Resolved(IEnumerable<PackageEntry> entries) =>
        entries.GroupBy(entry => entry.Conflict).Sum(place => place.CountBy(entry => entry.FromTheirs).Max(side => side.Value));

    private static bool Overlap(PackageEntry one, PackageEntry other) =>
        (one.Conflict == 0 || one.Conflict != other.Conflict || one.FromTheirs == other.FromTheirs) &&
        (one.Conditions.All(other.Conditions.Contains) || other.Conditions.All(one.Conditions.Contains));

    private static bool Has(
        Dictionary<string, int> side,
        PackageEntry one,
        PackageEntry other,
        Dictionary<string, int> merged)
    {
        var (key, otherKey) = (Key(one), Key(other));
        return key == otherKey
            ? side.GetValueOrDefault(key) >= merged[key]
            : side.ContainsKey(key) && side.ContainsKey(otherKey);
    }

    private static Dictionary<string, int> Keys(string text) => Counted(Read(Lines(text)) ?? []);

    private static Dictionary<string, int> Counted(List<PackageEntry> entries) =>
        entries.CountBy(Key).ToDictionary(StringComparer.Ordinal);

    /// <summary>What makes two entries the same one on two sides: a changed version does not make it another.</summary>
    private static string Key(PackageEntry entry) =>
        string.Join('\n', [entry.Item.ToUpperInvariant(), entry.Package.ToUpperInvariant(), .. entry.Conditions]);

    /// <summary>The file's lines without git's markers and the merge base's side of a conflict, each with its number in the file.</summary>
    private static List<(string Text, int Number, int Conflict, bool? FromTheirs)> Lines(string text)
    {
        List<(string Text, int Number, int Conflict, bool? FromTheirs)> lines = [];
        var (conflict, inBase, fromTheirs) = (0, false, (bool?)null);
        foreach (var (index, line) in text.TrimStart('\uFEFF').ReplaceLineEndings("\n").Split('\n').Index())
        {
            if (fromTheirs is null && line.StartsWith("<<<<<<< ", StringComparison.Ordinal))
            {
                (conflict, fromTheirs) = (conflict + 1, false);
            }
            else if (fromTheirs == false && line.StartsWith("||||||| ", StringComparison.Ordinal))
            {
                inBase = true;
            }
            else if (fromTheirs == false && line == "=======")
            {
                (inBase, fromTheirs) = (false, true);
            }
            else if (fromTheirs == true && line.StartsWith(">>>>>>> ", StringComparison.Ordinal))
            {
                fromTheirs = null;
            }
            else if (!inBase)
            {
                lines.Add((line, index + 1, fromTheirs is null ? 0 : conflict, fromTheirs));
            }
        }

        return lines;
    }

    private static List<PackageEntry>? Read(IEnumerable<(string Text, int Number, int Conflict, bool? FromTheirs)> side)
    {
        List<(string Text, int Number, int Conflict, bool? FromTheirs)> lines = [.. side];
        XDocument document;
        try
        {
            document = XDocument.Parse(string.Join('\n', lines.Select(line => line.Text)), LoadOptions.SetLineInfo);
        }
        catch (XmlException)
        {
            return null;
        }

        IEnumerable<PackageEntry> Entries(XElement element)
        {
            string[] packages = [.. ((string?)element.Attribute("Include") ?? string.Empty)
                .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
            var conflict = element.AncestorsAndSelf().Select(ancestor => Line(ancestor).Conflict).FirstOrDefault(number => number > 0);
            return packages.Select(package =>
                new PackageEntry(element.Name.LocalName, package, Metadata(element), Conditions(element), Line(element).Number, conflict, FromTheirs: false)
                {
                    ListedWith = [.. packages.Where(other => !other.Equals(package, StringComparison.OrdinalIgnoreCase))],
                });
        }

        (string Text, int Number, int Conflict, bool? FromTheirs) Line(XElement element) => lines[((IXmlLineInfo)element).LineNumber - 1];

        return
        [
            .. document.Descendants()
                .Where(element => Items.Contains(element.Name.LocalName, StringComparer.OrdinalIgnoreCase))
                .SelectMany(Entries),
        ];
    }

    private static string Metadata(XElement element) => string.Join(
        ", ",
        element.Attributes()
            .Where(attribute => attribute.Name.LocalName is not ("Include" or "Condition"))
            .Select(attribute => $"{attribute.Name.LocalName}={attribute.Value}")
            .Concat(element.Elements().Select(child => $"{child.Name.LocalName}={child.Value.Trim()}{Attributes(child)}"))
            .Order(StringComparer.Ordinal));

    /// <summary>The attributes of a child element, such as a <c>Version</c> with a condition of its own; empty without any.</summary>
    private static string Attributes(XElement child) => child.HasAttributes
        ? $" [{string.Join(", ", child.Attributes().Select(attribute => $"{attribute.Name.LocalName}={attribute.Value}").Order(StringComparer.Ordinal))}]"
        : string.Empty;

    /// <summary>The conditions of an entry and everything around it; <c>Otherwise</c> is the condition that none beside it holds.</summary>
    private static List<string> Conditions(XElement element) =>
    [
        .. element.AncestorsAndSelf().Reverse()
            .Select(ancestor => ancestor.Name.LocalName == "Otherwise"
                ? $"not {string.Join(" or ", ancestor.ElementsBeforeSelf().Select(when => (string?)when.Attribute("Condition")))}"
                : ((string?)ancestor.Attribute("Condition"))?.Trim())
            .OfType<string>()
            .Where(condition => condition.Length > 0),
    ];
}
