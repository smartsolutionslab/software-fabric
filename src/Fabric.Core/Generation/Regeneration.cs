using Fabric.Core.Catalog;
using Fabric.Core.Choices;

namespace Fabric.Core.Generation;

/// <summary>
/// The <c>fabric new</c> and <c>add-module</c> calls that write a project again from its <c>fabric.yaml</c> alone
/// (ADR-0016 E4): its profile, every recorded choice and setting spelled out as an override, so the result does not
/// depend on the profile's or the catalog's defaults, and then each module with all its values, in the order recorded.
/// Only flags every released fabric understands, so an old generator can run it too, except <c>--namespace</c>, which
/// only a project that records a root namespace needs, and <c>remove-sample</c>, which only one that records a removed
/// sample does (ADR-0029): the fabric that recorded it understands it. A module a pack brings is
/// written by <c>new</c> and must not be added when it is already there, only changed to the choices it records (C4).
/// </summary>
public sealed record Regeneration(string Name, string? Profile, IReadOnlyList<string> Overrides, IReadOnlyList<RegeneratedModule> Modules)
{
    /// <summary>The root namespace <c>fabric.yaml</c> records, or <c>null</c> when it records none.</summary>
    public string? Namespace { get; init; }

    public static Regeneration From(FabricRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        var choices = record.Choices;
        List<string> overrides = [
            .. Assignments(choices.Project),
            .. choices.Settings.Select(setting => $"{setting.Key}={SettingNumber.Format(setting.Value)}"),
            .. Assignments(choices.ModuleDefaults),
        ];

        return new Regeneration(
            record.Name,
            record.Profile,
            overrides,
            [.. choices.Modules.Select(module => new RegeneratedModule(module.Key, Assignments(module.Value))
            {
                RemovedSamples = choices.SamplesRemovedFrom(module.Key),
            })])
        {
            Namespace = record.Namespace,
        };
    }

    private static List<string> Assignments(IReadOnlyDictionary<string, IReadOnlyList<string>> values) =>
        [.. values.Select(value => $"{value.Key}={string.Join(',', value.Value)}")];
}
