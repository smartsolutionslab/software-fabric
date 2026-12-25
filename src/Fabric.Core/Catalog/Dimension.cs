namespace Fabric.Core.Catalog;

/// <param name="Default">The default selection; <c>null</c> when the dimension has none. Single-valued dimensions hold one entry.</param>
/// <param name="DefaultFrom">A single-valued dimension whose value is the default when it is one of this dimension's options; <c>null</c> when the default follows nothing.</param>
/// <param name="RoleSlots">Slots every option's pack must declare, in file order (ADR-0008); other packs contribute to them whichever option is chosen.</param>
public sealed record Dimension(
    string Id,
    DimensionScope Scope,
    bool Multi,
    Condition? ActiveWhen,
    IReadOnlyList<string>? Default,
    string? DefaultFrom,
    string? Note,
    IReadOnlyDictionary<string, CatalogOption> Options,
    IReadOnlyDictionary<string, RoleSlot> RoleSlots)
{
    /// <summary>Conditions that must all hold whenever the dimension is set, whichever options are chosen; checked per module for a module dimension.</summary>
    public IReadOnlyList<Condition> Requires { get; init; } = [];

    /// <summary>Whether <c>fabric change</c> may set the dimension in a generated project (ADR-0016 C2); <c>false</c> unless the catalog says <c>changeable: true</c>.</summary>
    public bool Changeable { get; init; }

    /// <summary>
    /// Whether an option lists what it may be changed from with <c>changeable-from</c>: then <c>fabric change</c> takes those
    /// transitions and no other, a module's (ADR-0016 C4) as well as the project's (C5, O6).
    /// </summary>
    public bool HasTransitions => Options.Values.Any(option => option.ChangeableFrom.Count > 0);

    /// <summary>
    /// Whether the transitions <c>changeable-from</c> lists lead from one option to another, one after another where the
    /// catalog lists them so: what <c>fabric change</c> could have made of the first (ADR-0016 C4).
    /// </summary>
    public bool Leads(string from, string to)
    {
        HashSet<string> reached = new(StringComparer.Ordinal) { from };
        while (Options.FirstOrDefault(option => !reached.Contains(option.Key) && option.Value.ChangeableFrom.Any(reached.Contains)) is { Key: { } next })
        {
            reached.Add(next);
        }

        return reached.Contains(to);
    }
}
