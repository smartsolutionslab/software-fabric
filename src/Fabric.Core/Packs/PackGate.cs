namespace Fabric.Core.Packs;

/// <param name="EnforcedFrom">
/// The release from which an architecture rule fails on its findings; before it, the rule is report-only (ADR-0021).
/// <c>null</c>: the rule fails from the release that brings it.
/// </param>
public sealed record PackGate(GateKind Kind, string Describes, string? File, string? EnforcedFrom = null);
