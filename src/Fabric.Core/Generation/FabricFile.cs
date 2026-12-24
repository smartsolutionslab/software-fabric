using System.Text;
using System.Text.RegularExpressions;
using Fabric.Core.Catalog;
using Fabric.Core.Choices;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Fabric.Core.Generation;

/// <summary>
/// <c>fabric.yaml</c>: the record of what a generated project chose. Written once by <c>fabric new</c>, extended by
/// <c>fabric add-module</c>, and read by agents and tools. <c>generator</c> and <c>catalog</c> record the generator's
/// version and the hash of the catalog that wrote it last; files from before they were recorded have neither.
/// <c>namespace</c>, the root namespace, appears only when one was chosen; without it the project's name in PascalCase is.
/// Multi-valued dimensions are always lists. <c>settings</c>, the numbers chosen options declare (ADR-0014), appears
/// only when there are any, and so does a module's <c>removed-samples</c>, the samples it is generated without (ADR-0029).
/// </summary>
public static partial class FabricFile
{
    public const string FileName = "fabric.yaml";

    /// <summary>The key under a module that names the samples it removed; a dimension's id always has a dot, so it is never one.</summary>
    private const string RemovedSamples = "removed-samples";

    private const int Version = 1;

    public static string Write(CatalogModel catalog, string name, string? profile, ProjectChoices choices) =>
        Write(catalog, name, profile, choices, rootNamespace: null);

    public static string Write(CatalogModel catalog, string name, string? profile, ProjectChoices choices, string? rootNamespace)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(choices);

        var text = new StringBuilder()
            .Append("# Written by fabric. These choices are fixed for this project (ADR-0001 of the generator).\n")
            .Append("fabric: ").Append(Version).Append('\n')
            .Append("generator: ").Append(GeneratorVersion.Current).Append('\n')
            .Append("catalog: ").Append(catalog.Hash).Append('\n')
            .Append("name: ").Append(Scalar(name)).Append('\n');
        if (rootNamespace is not null)
        {
            text.Append("namespace: ").Append(Scalar(rootNamespace)).Append('\n');
        }

        if (profile is not null)
        {
            text.Append("profile: ").Append(Scalar(profile)).Append('\n');
        }

        AppendValues(text, catalog, "project", choices.Project, indent: string.Empty);
        if (choices.Settings.Count > 0)
        {
            text.Append("settings:\n");
            foreach (var (key, value) in choices.Settings)
            {
                text.Append("  ").Append(key).Append(": ").Append(SettingNumber.Format(value)).Append('\n');
            }
        }

        AppendValues(text, catalog, "module-defaults", choices.ModuleDefaults, indent: string.Empty);

        if (choices.Modules.Count == 0)
        {
            text.Append("modules: {}\n");
        }
        else
        {
            text.Append("modules:\n");
            foreach (var (moduleName, values) in choices.Modules)
            {
                var removed = choices.SamplesRemovedFrom(moduleName);
                AppendValues(text, catalog, moduleName, values, indent: "  ", moreFollows: removed.Count > 0);
                if (removed.Count > 0)
                {
                    text.Append("    ").Append(RemovedSamples).Append(": [").AppendJoin(", ", removed).Append("]\n");
                }
            }
        }

        return text.ToString();
    }

    public static FabricRecord Read(TextReader reader, string sourceName)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(sourceName);

        var stream = new YamlStream();
        try
        {
            stream.Load(reader);
        }
        catch (YamlException exception)
        {
            throw new FabricFileException($"{sourceName}:{exception.Start.Line}: {exception.Message}", exception);
        }

        if (stream.Documents.Count != 1)
        {
            throw new FabricFileException($"{sourceName}: expected exactly one YAML document.");
        }

        var source = new YamlSource(sourceName, message => new FabricFileException(message));
        var root = source.Mapping(stream.Documents[0].RootNode, FileName);
        var fields = source.Fields(root, FileName, "fabric", "generator", "catalog", "name", "namespace", "profile", "project", "settings", "module-defaults", "modules");

        var versionNode = fields.Required("fabric");
        var version = source.Integer(versionNode, "fabric", FileName);
        if (version != Version)
        {
            throw source.Error(versionNode, $"version {version} is not supported; this fabric reads version {Version}.");
        }

        Dictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string>>> modules = [];
        Dictionary<string, IReadOnlyList<string>> removedSamples = [];
        foreach (var (key, value) in source.Mapping(fields.Required("modules"), "'modules'").Children)
        {
            var moduleName = source.Scalar(key, "a module name");
            var values = ReadValues(source, value, $"module '{moduleName}'");
            if (values.Remove(RemovedSamples))
            {
                removedSamples.Add(moduleName, ReadRemovedSamples(source, source.Mapping(value, moduleName).Children[RemovedSamples], moduleName));
            }

            modules.Add(moduleName, values);
        }

        string? rootNamespace = null;
        if (fields.Optional("namespace") is { } namespaceNode)
        {
            rootNamespace = source.Scalar(namespaceNode, FileName);
            if (Names.NamespaceProblem(rootNamespace) is { } problem)
            {
                throw source.Error(namespaceNode, problem);
            }
        }

        OrderedDictionary<string, decimal> settings = [];
        if (fields.Optional("settings") is { } settingsNode)
        {
            foreach (var (key, value) in source.Mapping(settingsNode, "'settings'").Children)
            {
                var setting = source.Scalar(key, "'settings'");
                settings.Add(setting, source.Number(value, setting, "'settings'"));
            }
        }

        return new FabricRecord(
            source.Scalar(fields.Required("name"), FileName),
            fields.Optional("profile") is { } profile ? source.Scalar(profile, FileName) : null,
            new ProjectChoices(
                ReadValues(source, fields.Required("project"), "'project'"),
                ReadValues(source, fields.Required("module-defaults"), "'module-defaults'"),
                modules)
            {
                Settings = settings,
                RemovedSamples = removedSamples,
            })
        {
            Generator = fields.Optional("generator") is { } generator ? source.Scalar(generator, FileName) : null,
            Catalog = fields.Optional("catalog") is { } catalog ? source.Scalar(catalog, FileName) : null,
            Namespace = rootNamespace,
        };
    }

    /// <param name="moreFollows">Whether the caller adds keys of its own under this one, which an inline <c>{}</c> cannot take.</param>
    private static void AppendValues(
        StringBuilder text,
        CatalogModel catalog,
        string key,
        IReadOnlyDictionary<string, IReadOnlyList<string>> values,
        string indent,
        bool moreFollows = false)
    {
        if (values.Count == 0 && !moreFollows)
        {
            text.Append(indent).Append(key).Append(": {}\n");
            return;
        }

        text.Append(indent).Append(key).Append(":\n");
        foreach (var (dimension, chosen) in values)
        {
            var multi = catalog.Dimensions.TryGetValue(dimension, out var definition) && definition.Multi;
            var value = multi ? $"[{string.Join(", ", chosen.Select(Scalar))}]" : Scalar(chosen.Single());
            text.Append(indent).Append("  ").Append(dimension).Append(": ").Append(value).Append('\n');
        }
    }

    private static Dictionary<string, IReadOnlyList<string>> ReadValues(YamlSource source, YamlNode node, string owner) =>
        source.Mapping(node, owner).Children.ToDictionary(
            entry => source.Scalar(entry.Key, owner),
            entry => source.ScalarOrList(entry.Value, owner));

    private static IReadOnlyList<string> ReadRemovedSamples(YamlSource source, YamlNode node, string module)
    {
        var entry = $"'{RemovedSamples}' of module '{module}'";
        var samples = source.List(node, entry);
        if (samples.Count == 0)
        {
            throw source.Error(node, $"{entry} is empty; leave it out.");
        }

        return samples.GroupBy(sample => sample, StringComparer.Ordinal).FirstOrDefault(named => named.Count() > 1) is { } repeated
            ? throw source.Error(node, $"{entry} names {repeated.Key} twice.")
            : samples;
    }

    /// <summary>Quotes what a YAML 1.1 reader would take for a boolean, null or number.</summary>
    private static string Scalar(string value) => AmbiguousScalar().IsMatch(value) ? $"\"{value}\"" : value;

    [GeneratedRegex(@"^(?:y|yes|n|no|true|false|on|off|null|~|[-+.]?\d.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex AmbiguousScalar();
}
