namespace Fabric.Core.Packs;

/// <summary>
/// An architecture rule that is report-only until <paramref name="Release"/> (ADR-0021). <paramref name="Name"/> is the
/// rule's class name, with <c>*</c> standing for the module's part of a rule written once per module.
/// </summary>
public sealed record ReportOnlyRule(string Name, string Release);
