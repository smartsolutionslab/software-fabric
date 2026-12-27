namespace Fabric.Core.Upgrade;

/// <summary>
/// A file the project deleted as <paramref name="From"/> and the new generator writes as <paramref name="To"/> (ADR-0016 D8).
/// </summary>
public sealed record DeletedRename(string From, string To);
