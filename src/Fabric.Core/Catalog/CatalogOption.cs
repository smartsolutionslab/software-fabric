namespace Fabric.Core.Catalog;

public sealed record CatalogOption(
    string Id,
    SupportTier Tier,
    IReadOnlyList<Condition> Requires,
    IReadOnlyList<Condition> Conflicts,
    string? Note)
{
    /// <summary>The numbers this option needs, in file order; empty for almost every option.</summary>
    public IReadOnlyDictionary<string, OptionSetting> Settings { get; init; } = new Dictionary<string, OptionSetting>();

    /// <summary>
    /// The options of its own module-scoped dimension a module may change from to this one with <c>fabric change --module</c>
    /// (ADR-0016 C4); empty when no module may change to it.
    /// </summary>
    public IReadOnlyList<string> ChangeableFrom { get; init; } = [];
}
