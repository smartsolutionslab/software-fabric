namespace Fabric.Core.Generation;

/// <summary>One <c>add-module</c> call of a <see cref="Regeneration"/>: the module's name and every value it records.</summary>
public sealed record RegeneratedModule(string Name, IReadOnlyList<string> Overrides)
{
    /// <summary>The samples the module removed: one <c>remove-sample</c> call each, in this order, once every module is there (ADR-0029).</summary>
    public IReadOnlyList<string> RemovedSamples { get; init; } = [];
}
