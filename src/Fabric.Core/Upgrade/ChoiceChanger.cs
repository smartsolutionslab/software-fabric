using Fabric.Core.Catalog;
using Fabric.Core.Choices;
using Fabric.Core.Generation;
using Fabric.Core.Packs;

namespace Fabric.Core.Upgrade;

/// <summary>
/// <c>fabric change</c> (ADR-0016 C1 to C3): this fabric writes the project from the choices <c>fabric.yaml</c> records
/// (base) and from the same choices with the changed ones (theirs), and three-way merges theirs into the project with
/// base as the merge base, as <c>fabric upgrade</c> does (D8). Only dimensions the catalog marks changeable may be set,
/// or along the transitions it lists with <c>changeable-from</c> (C5), and only in a project this fabric and catalog wrote. With a module (C4), its own choices change instead, along the
/// transitions the catalog lists with <c>changeable-from</c>. Every check runs before the project is touched.
/// </summary>
public static class ChoiceChanger
{
    public static UpgradeResult Change(
        string projectDirectory,
        IReadOnlyList<string> assignments,
        CatalogModel catalog,
        IReadOnlyDictionary<string, PackManifest> packs,
        string? module = null)
    {
        ArgumentNullException.ThrowIfNull(projectDirectory);
        ArgumentNullException.ThrowIfNull(assignments);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(packs);

        var fabricYamlPath = Path.Combine(projectDirectory, FabricFile.FileName);
        if (!File.Exists(fabricYamlPath))
        {
            return Failure([$"no {FabricFile.FileName} in {projectDirectory}; run change in a generated project or pass --project."]);
        }

        FabricRecord record;
        using (var reader = File.OpenText(fabricYamlPath))
        {
            record = FabricFile.Read(reader, fabricYamlPath);
        }

        var (changed, refusals) = Parse(assignments, catalog, module is not null);
        if (refusals.Count > 0)
        {
            return Failure(refusals);
        }

        if (module is not null && !record.Choices.Modules.ContainsKey(module))
        {
            return Failure([$"{FabricFile.FileName} records no module {module}; fabric change --module changes a module the project has (ADR-0016 C4)."]);
        }

        var (repository, gitError) = GitRepository.Open(projectDirectory);
        if (repository is null)
        {
            return Failure([gitError!]);
        }

        if (GeneratedMerge.NotThisFabric(record, catalog, "fabric change", "the change") is { } refusal)
        {
            return Failure([refusal]);
        }

        var recordedValues = module is null ? record.Choices.Project : record.Choices.Modules[module];
        List<ChoiceChange> changes = [.. changed.Select(change => new ChoiceChange(
            change.Key,
            recordedValues.TryGetValue(change.Key, out var recorded) ? string.Join(',', recorded) : "nothing",
            string.Join(',', change.Value)))];
        if (changes.FirstOrDefault(change => change.From == change.To) is { } unchanged)
        {
            return Failure([$"{FabricFile.FileName} already records {unchanged.Dimension}={unchanged.To}; there is nothing to change."]);
        }

        var untraveled = Untraveled(changes, catalog, record.Choices.Project, recordedValues);
        if (untraveled.Count > 0)
        {
            return Failure(untraveled);
        }

        var baseGeneration = Generator.Regenerate(catalog, packs, record);
        if (baseGeneration.Errors.Count > 0)
        {
            return Failure([$"fabric {GeneratorVersion.Current} cannot regenerate {FabricFile.FileName}:", .. baseGeneration.Errors]);
        }

        var theirs = Generator.Regenerate(catalog, packs, record with { Choices = WithChanged(record.Choices, changed, module) });
        var theirsLabel = string.Join(' ', changes.Select(change => $"{change.Dimension}={change.To}"));
        if (theirs.Errors.Count > 0)
        {
            return Failure([$"{FabricFile.FileName} with {theirsLabel} cannot be generated:", .. theirs.Errors]);
        }

        var (outcome, mergeError) = GeneratedMerge.Merge(
            repository,
            record.Name,
            baseGeneration.Files,
            theirs.Files,
            ("project", string.Join(' ', changes.Select(change => $"{change.Dimension}={change.From}")), theirsLabel));
        if (outcome is null)
        {
            return Failure([mergeError!]);
        }

        var hasOpenApiDocument = theirs.Files.Any(file => file.Path == UpgradeSummary.OpenApiDocument);
        var hasBaseApi = theirs.Files.Any(file => file.Path == UpgradeSummary.BaseApi);
        var reportOnlyRules = theirs.ReportOnlyRules.Except(baseGeneration.ReportOnlyRules)
            .Where(rule => Releases.IsBefore(GeneratorVersion.Current, rule.Release))
            .ToList();
        var summary = module is null
            ? UpgradeSummary.WriteChange(record.Name, changes, outcome, hasOpenApiDocument, hasBaseApi, reportOnlyRules)
            : UpgradeSummary.WriteModuleChange(record.Name, module, changes, outcome, hasOpenApiDocument, hasBaseApi);
        return new UpgradeResult(summary, [])
        {
            Experimental = theirs.Experimental,
        };
    }

    /// <summary>
    /// The <c>--set</c> assignments as dimension and values, or every one the catalog does not let <c>fabric change</c>
    /// set, by name (ADR-0016 C2).
    /// </summary>
    private static (Dictionary<string, IReadOnlyList<string>> Changed, List<string> Refusals) Parse(
        IReadOnlyList<string> assignments,
        CatalogModel catalog,
        bool forModule)
    {
        Dictionary<string, IReadOnlyList<string>> changed = new(StringComparer.Ordinal);
        List<string> refusals = [];
        if (assignments.Count == 0)
        {
            refusals.Add("nothing to change; pass --set <dimension>=<option> for a dimension the catalog marks changeable.");
        }

        foreach (var assignment in assignments)
        {
            var separator = assignment.IndexOf('=', StringComparison.Ordinal);
            if (separator <= 0)
            {
                refusals.Add($"--set {assignment} is not <dimension>=<option>.");
                continue;
            }

            var dimension = assignment[..separator];
            if (!catalog.Dimensions.TryGetValue(dimension, out var known))
            {
                refusals.Add($"{dimension} is not a dimension of the catalog; fabric change sets only dimensions the catalog marks changeable (ADR-0016 C2).");
            }
            else if (forModule && known.Scope != DimensionScope.Module)
            {
                refusals.Add($"{dimension} is project-scoped; fabric change --module sets the module's own dimensions only (ADR-0016 C4).");
            }
            else if (!forModule && known.Scope == DimensionScope.Module)
            {
                refusals.Add($"{dimension} is module-scoped; pass --module <name> to change a module's choices (ADR-0016 C4).");
            }
            else if (!forModule && known is { Changeable: false, HasTransitions: false })
            {
                refusals.Add($"{dimension} cannot be changed after generation: the catalog does not mark it changeable (ADR-0016 C2).");
            }
            else if (!changed.TryAdd(dimension, assignment[(separator + 1)..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)))
            {
                refusals.Add($"{dimension} is set twice.");
            }
        }

        return (changed, refusals);
    }

    /// <summary>
    /// Every change the catalog lists no transition for, a module's (ADR-0016 C4) or one of a project dimension that is not
    /// changeable in every direction (C5, O6): a recorded option changes only to an option whose <c>changeable-from</c> names it. A dimension that was inactive before the change, such as
    /// <c>module.ddd-depth</c> in a crud module, is not a transition but a new choice, as <c>add-module</c> makes it; the
    /// catalog's rules then validate the module's new choices when theirs is generated.
    /// </summary>
    private static List<string> Untraveled(
        IReadOnlyList<ChoiceChange> changes,
        CatalogModel catalog,
        IReadOnlyDictionary<string, IReadOnlyList<string>> project,
        IReadOnlyDictionary<string, IReadOnlyList<string>> recorded)
    {
        Dictionary<string, IReadOnlyList<string>> before = new(project);
        foreach (var (dimension, values) in recorded)
        {
            before[dimension] = values;
        }

        List<string> refusals = [];
        foreach (var change in changes.Where(change => !catalog.Dimensions[change.Dimension].Changeable))
        {
            var dimension = catalog.Dimensions[change.Dimension];
            var from = change.From;
            if (!recorded.ContainsKey(change.Dimension))
            {
                if (dimension.ActiveWhen is { } activeWhen && !ConditionEvaluator.Holds(activeWhen, before))
                {
                    continue;
                }

                from = dimension.Default is { } defaults ? string.Join(',', defaults) : change.From;
            }

            if (!dimension.Options.TryGetValue(change.To, out var option) || !option.ChangeableFrom.Contains(from))
            {
                refusals.Add($"{change.Dimension} cannot change from {from} to {change.To}: the catalog lists no such transition (ADR-0016 {(dimension.Scope == DimensionScope.Module ? "C4" : "C5")}).");
            }
        }

        return refusals;
    }

    /// <summary>The recorded choices with the changed ones set: the project's, or with a module, that module's own.</summary>
    private static ProjectChoices WithChanged(ProjectChoices choices, Dictionary<string, IReadOnlyList<string>> changed, string? module)
    {
        if (module is null)
        {
            Dictionary<string, IReadOnlyList<string>> project = new(choices.Project);
            foreach (var (dimension, values) in changed)
            {
                project[dimension] = values;
            }

            return choices with { Project = project };
        }

        OrderedDictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string>>> modules = [];
        foreach (var (name, values) in choices.Modules)
        {
            if (name != module)
            {
                modules.Add(name, values);
                continue;
            }

            OrderedDictionary<string, IReadOnlyList<string>> own = [];
            foreach (var (dimension, value) in values)
            {
                own.Add(dimension, changed.TryGetValue(dimension, out var set) ? set : value);
            }

            foreach (var (dimension, value) in changed.Where(entry => !values.ContainsKey(entry.Key)))
            {
                own.Add(dimension, value);
            }

            modules.Add(name, own);
        }

        return choices with { Modules = modules };
    }

    private static UpgradeResult Failure(IReadOnlyList<string> errors) => new(null, errors);
}
