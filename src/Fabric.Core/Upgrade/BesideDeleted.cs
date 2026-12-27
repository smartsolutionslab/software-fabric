namespace Fabric.Core.Upgrade;

/// <summary>
/// A file the new generator adds where the project had deleted files, which may belong to what it deleted (ADR-0016 D8).
/// </summary>
/// <param name="Path">The added file.</param>
/// <param name="EmptiedFolder">The folder, ending in a slash, whose every file the project deleted; <c>null</c> when it kept some.</param>
/// <param name="Deleted">In a folder the project kept files of, those it deleted and the new generator no longer writes.</param>
public sealed record BesideDeleted(string Path, string? EmptiedFolder, IReadOnlyList<string> Deleted);
