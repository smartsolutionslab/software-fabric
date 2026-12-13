namespace Fabric.Core.Packs;

/// <summary>
/// An architecture rule that is report-only until <paramref name="Release"/> (ADR-0021): the class a pack's gated file is
/// written as, <paramref name="Name"/>, for <paramref name="Module"/> when the file is written once per module
/// (<c>null</c> for a project file). Only that class is report-only, not another pack's rule of a similar name.
/// </summary>
public sealed record ReportOnlyRule(string Name, string Release, string? Module = null);
