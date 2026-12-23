namespace Fabric.Core.Codemod;

/// <summary>A use of the old API the codemod leaves to a developer: where it is, and why it is not rewritten.</summary>
public sealed record OldUse(string Path, int Line, string Reason);
