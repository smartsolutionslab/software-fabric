namespace Fabric.Core.Codemod;

/// <summary>What one pass over the sources would rewrite, and the old uses it leaves.</summary>
internal sealed record RewritePlan(IReadOnlyList<RewriteUnit> Units, IReadOnlyList<OldUse> Left);
