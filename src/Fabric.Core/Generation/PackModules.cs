using Fabric.Core.Catalog;
using Fabric.Core.Choices;
using Fabric.Core.Packs;

namespace Fabric.Core.Generation;

/// <summary>
/// The modules the selected packs bring (ADR-0005), resolved as <c>add-module</c> resolves a module: the pinned
/// choices first, then the project's module defaults.
/// </summary>
internal static class PackModules
{
    /// <summary>Which selected packs bring each module, by module name.</summary>
    public static Dictionary<string, List<string>> Declarers(IEnumerable<PackManifest> selected)
    {
        Dictionary<string, List<string>> declarers = new(StringComparer.Ordinal);
        foreach (var pack in selected)
        {
            foreach (var module in pack.Modules.Keys)
            {
                if (!declarers.TryGetValue(module, out var packs))
                {
                    packs = [];
                    declarers.Add(module, packs);
                }

                packs.Add(pack.Option);
            }
        }

        return declarers;
    }

    /// <summary>Every declared module with its resolved values, in name order, or the errors naming the packs.</summary>
    /// <param name="recorded">The modules a regenerated project records: one a pack brings keeps the choices the catalog's
    /// transitions led it to from the pack's (ADR-0016 C4). <c>null</c> for a new project.</param>
    public static (OrderedDictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string>>> Modules, List<string> Errors) Resolve(
        CatalogModel catalog,
        IEnumerable<PackManifest> selected,
        ProjectChoices choices,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string>>>? recorded)
    {
        Dictionary<string, (List<string> Packs, OrderedDictionary<string, (string Pack, IReadOnlyList<string> Options)> Pins)> declared =
            new(StringComparer.Ordinal);
        List<string> errors = [];

        foreach (var pack in selected)
        {
            foreach (var (module, pins) in pack.Modules)
            {
                if (!declared.TryGetValue(module, out var declaration))
                {
                    declaration = ([], []);
                    declared.Add(module, declaration);
                }

                declaration.Packs.Add(pack.Option);
                foreach (var (dimension, options) in pins)
                {
                    if (!declaration.Pins.TryGetValue(dimension, out var earlier))
                    {
                        declaration.Pins.Add(dimension, (pack.Option, options));
                    }
                    else if (!SamePin(catalog, dimension, earlier.Options, options))
                    {
                        errors.Add(
                            $"module '{module}': {pack.Option} pins {dimension}={string.Join(",", options)}, " +
                            $"but {earlier.Pack} pins {dimension}={string.Join(",", earlier.Options)}.");
                    }
                }
            }
        }

        OrderedDictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string>>> modules = [];
        foreach (var (module, (packs, pins)) in declared.OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            var pinned = pins.ToDictionary(pin => pin.Key, pin => pin.Value.Options, StringComparer.Ordinal);
            var resolution = ChoiceResolver.ResolveModule(catalog, choices, pinned);
            if (resolution.Values is { } brought && recorded?.GetValueOrDefault(module) is { } own)
            {
                if (ChangedSince(brought, own).Any())
                {
                    resolution = Changed(catalog, choices, pinned, brought, own);
                }
            }

            if (resolution.Values is { } values)
            {
                modules.Add(module, values);
            }
            else
            {
                errors.AddRange(resolution.Errors.Select(error => $"{string.Join(", ", packs)}: module '{module}': {error}"));
            }
        }

        return (modules, errors);
    }

    /// <summary>
    /// The recorded choices of a module a pack brings that are not what the pack brings it with: what
    /// <c>fabric change --module</c> changed, or set where the pack's choices left a dimension inactive. A dimension the
    /// catalog added since is not recorded, and is none of them.
    /// </summary>
    public static IEnumerable<KeyValuePair<string, IReadOnlyList<string>>> ChangedSince(
        IReadOnlyDictionary<string, IReadOnlyList<string>> brought,
        IReadOnlyDictionary<string, IReadOnlyList<string>> recorded) =>
        recorded.Where(entry => !brought.TryGetValue(entry.Key, out var value) || !value.SequenceEqual(entry.Value, StringComparer.Ordinal));

    /// <summary>
    /// The module with its recorded choices, and the pack's for what it does not record; or an error per recorded choice
    /// no listed transition leads to from the pack's.
    /// </summary>
    private static ModuleResolution Changed(
        CatalogModel catalog,
        ProjectChoices choices,
        Dictionary<string, IReadOnlyList<string>> pinned,
        IReadOnlyDictionary<string, IReadOnlyList<string>> brought,
        IReadOnlyDictionary<string, IReadOnlyList<string>> recorded)
    {
        List<string> errors = [];
        foreach (var (dimension, options) in ChangedSince(brought, recorded).Where(entry => brought.ContainsKey(entry.Key)))
        {
            var (from, to) = (string.Join(',', brought[dimension]), string.Join(',', options));
            if (!catalog.Dimensions[dimension].Leads(from, to))
            {
                errors.Add(
                    $"it records {dimension}={to}, but the pack brings it with {dimension}={from}, and the catalog lists no " +
                    $"transition from {from} to {to} (ADR-0016 C4), so it cannot be regenerated.");
            }
        }

        if (errors.Count > 0)
        {
            return new ModuleResolution(null, errors);
        }

        Dictionary<string, IReadOnlyList<string>> own = new(pinned, StringComparer.Ordinal);
        foreach (var (dimension, options) in recorded)
        {
            own[dimension] = options;
        }

        return ChoiceResolver.ResolveModule(catalog, choices, own);
    }

    /// <summary>A multi-select dimension's options are a set; any other pin must match exactly, so a bad list is not hidden.</summary>
    private static bool SamePin(CatalogModel catalog, string dimension, IReadOnlyList<string> earlier, IReadOnlyList<string> later) =>
        catalog.Dimensions.TryGetValue(dimension, out var definition) && definition.Multi
            ? earlier.ToHashSet(StringComparer.Ordinal).SetEquals(later)
            : earlier.SequenceEqual(later, StringComparer.Ordinal);
}
