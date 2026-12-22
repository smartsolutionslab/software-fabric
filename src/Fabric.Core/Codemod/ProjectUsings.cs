namespace Fabric.Core.Codemod;

/// <summary>The global usings of a project: all of them, and for each file those that surely apply. Not read yet.</summary>
public sealed record ProjectUsings(IReadOnlyList<string> All, IReadOnlyList<SourceFile> Files)
{
    public static ProjectUsings Read(IReadOnlyList<(string Path, string Text)> buildFiles, IReadOnlyList<SourceFile> files) =>
        new([], [.. files.Select(file => file with { CertainUsings = [] })]);
}
