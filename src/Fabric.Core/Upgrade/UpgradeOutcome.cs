namespace Fabric.Core.Upgrade;

/// <summary>
/// What the merge left (ADR-0016 D8): paths taken from the new generator as they are, paths merged cleanly with the
/// project's edits, and conflicts, all ordered by path. <see cref="ProjectEdited"/> says whether the project differs
/// from what its recorded generator writes, edits and files of its own included.
/// </summary>
public sealed record UpgradeOutcome(
    IReadOnlyList<ChangedFile> Taken,
    IReadOnlyList<ChangedFile> Merged,
    IReadOnlyList<UpgradeConflict> Conflicts,
    bool ProjectEdited)
{
    /// <summary>The files the project deleted and the new generator only renamed: they stay deleted, ordered by new name.</summary>
    public IReadOnlyList<DeletedRename> LeftOut { get; init; } = [];

    /// <summary>The taken files that are new beside files the project deleted, ordered by path.</summary>
    public IReadOnlyList<BesideDeleted> BesideDeleted { get; init; } = [];

    /// <summary>The packages the merge lists twice in one project file, ordered by file (#1171).</summary>
    public IReadOnlyList<DuplicatePackage> DuplicatePackages { get; init; } = [];

    /// <summary>The project files the merge left as no XML, so nobody can tell whether they list a package twice.</summary>
    public IReadOnlyList<string> UnreadableProjectFiles { get; init; } = [];
}
