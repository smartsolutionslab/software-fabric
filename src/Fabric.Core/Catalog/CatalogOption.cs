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
    /// The options of its own dimension that <c>fabric change</c> may change from to this one, in a module (ADR-0016 C4) or
    /// in the project (C5, O6); empty when nothing lists a change to it.
    /// </summary>
    public IReadOnlyList<string> ChangeableFrom { get; init; } = [];
}
