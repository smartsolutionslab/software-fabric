namespace Fabric.Core.Packs;

/// <param name="When">A Scriban condition; the file is written only when it evaluates to <c>true</c>. <c>null</c> always writes it.</param>
/// <param name="Sample">The module sample the file is part of (ADR-0029); a module that removed the sample is generated without it.</param>
/// <param name="SampleMigration">Whether the file creates the sample's table, so <c>fabric remove-sample</c> can keep it (ADR-0029).</param>
public sealed record PackFile(
    string Template,
    string Target,
    bool PerModule,
    string? When = null,
    string? Sample = null,
    bool SampleMigration = false);
