namespace Fabric.Core.Codemod;

/// <summary>
/// A C# file of the project, by its path relative to the project with <c>/</c>. One that is not
/// <paramref name="Editable"/> is read for its types and never changed.
/// </summary>
public sealed record SourceFile(string Path, string Text, bool Editable)
{
    /// <summary>
    /// Whether the file is as this fabric writes it. Its options are then its own: nothing fabric writes for
    /// <c>nullable</c> takes one from the project or gives it one, so they keep none of the project's.
    /// </summary>
    public bool WrittenByFabric { get; init; }
}
