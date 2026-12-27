namespace Fabric.Core.Upgrade;

public sealed record UpgradeConflict(string Path, ConflictKind Kind)
{
    /// <summary>The name under which the project deleted the file, when the new generator renamed it; otherwise <c>null</c>.</summary>
    public string? RenamedFrom { get; init; }
}
