namespace Fabric.Core.Codemod;

/// <summary>The files a run changes, with their new text, and the old uses it leaves, both ordered by path.</summary>
public sealed record Rewriting(IReadOnlyList<SourceFile> Changed, IReadOnlyList<OldUse> Left);
