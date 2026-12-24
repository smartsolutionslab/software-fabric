using System.Text.Json.Nodes;
using Fabric.Core.Catalog;
using Fabric.Core.Choices;
using Fabric.Core.Packs;
using Fabric.Core.Rendering;

namespace Fabric.Core.Generation;

public static class Generator
{
    private static readonly Dictionary<string, IReadOnlyList<string>> NothingRemoved = [];

    /// <summary>
    /// Adds a module to a generated project. A module whose packs the project already has only creates files; one that
    /// selects a pack new to the project, another style or event store, gives the whole project with the module instead,
    /// for the caller to merge (ADR-0005, amended 2026-11-20).
    /// </summary>
    public static ModuleAddition AddModule(
        CatalogModel catalog,
        IReadOnlyDictionary<string, PackManifest> packs,
        FabricRecord project,
        string name,
        IReadOnlyList<string> overrides)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(packs);
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(overrides);

        if (!Names.IsValid(name))
        {
            return AdditionFailure([$"module name '{name}' must be lower-case letters, digits and hyphens, starting with a letter."]);
        }

        if (Names.ModuleLengthProblem(name) is { } tooLong)
        {
            return AdditionFailure([$"module name '{name}' {tooLong}"]);
        }

        var before = Composer.Compose(catalog, packs, project.Choices);
        if (PackModules.Declarers(before.Packs).TryGetValue(name, out var declarers))
        {
            return AdditionFailure([
                $"module '{name}' is brought by {string.Join(", ", declarers)}; fabric new adds it with that pack's pinned choices, so add-module cannot add it.",
            ]);
        }

        if (project.Choices.Modules.ContainsKey(name))
        {
            return AdditionFailure([$"module '{name}' already exists."]);
        }

        var settingErrors = ChoiceResolver.CheckSettings(catalog, project.Choices);
        if (settingErrors.Count > 0)
        {
            return AdditionFailure([.. settingErrors.Select(error => $"{FabricFile.FileName}: {error}")]);
        }

        var resolution = ChoiceResolver.ResolveModule(catalog, project.Choices, overrides);
        if (resolution.Values is not { } values)
        {
            return AdditionFailure(resolution.Errors);
        }

        OrderedDictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string>>> modules = [];
        foreach (var (existing, existingValues) in project.Choices.Modules)
        {
            modules.Add(existing, existingValues);
        }

        modules.Add(name, values);
        var choices = project.Choices with { Modules = modules };

        var violations = RuleEvaluator.Check(catalog, choices.Project, choices.Modules);
        if (violations.Count > 0)
        {
            return AdditionFailure(violations);
        }

        var after = Composer.Compose(catalog, packs, choices);
        if (before.Errors.Count > 0 || after.Errors.Count > 0)
        {
            return AdditionFailure([.. before.Errors.Union(after.Errors, StringComparer.Ordinal)]);
        }

        var alreadySelected = before.Packs.Select(pack => pack.Option).ToHashSet(StringComparer.Ordinal);
        List<string> newPacks = [.. after.Packs
            .Where(pack => !alreadySelected.Contains(pack.Option))
            .Select(pack => $"{pack.Dimension}={pack.OptionName}")];
        if (newPacks.Count > 0)
        {
            return WholeProject(catalog, after, choices, project, newPacks);
        }

        var moduleOnly = after with { Files = [.. after.Files.Where(file => file.Module == name)] };
        var rendered = Renderer.Render(catalog, moduleOnly, choices, project.Name, project.RootNamespace);
        if (rendered.Errors.Count > 0)
        {
            return AdditionFailure(rendered.Errors);
        }

        var documentBefore = Renderer.Render(catalog, OpenApiDocumentOnly(before), project.Choices, project.Name, project.RootNamespace);
        var documentAfter = Renderer.Render(catalog, OpenApiDocumentOnly(after), choices, project.Name, project.RootNamespace);
        if (documentBefore.Errors.Count + documentAfter.Errors.Count > 0)
        {
            return AdditionFailure([.. documentBefore.Errors.Union(documentAfter.Errors, StringComparer.Ordinal)]);
        }

        return new ModuleAddition(rendered.Files, FabricFile.Write(catalog, project.Name, project.Profile, choices, project.Namespace), [])
        {
            Experimental = ExperimentalOptions.Chosen(catalog, choices),
            OpenApi = OpenApiAdded(documentBefore.Files, documentAfter.Files, name, project.Choices.Modules.Keys),
            ReportOnlyRules = rendered.ReportOnlyRules,
        };
    }

    private static Composition OpenApiDocumentOnly(Composition composition) =>
        composition with { Files = [.. composition.Files.Where(file => file.Module is null && file.Target == OpenApiAdditions.DocumentPath)] };

    /// <summary>
    /// The paths and schemas the copy of the OpenAPI document has with the new module and not without it (ADR-0005), or
    /// <c>null</c> when it gains none or the project has no copy.
    /// </summary>
    private static OpenApiAdditions? OpenApiAdded(
        IReadOnlyList<RenderedFile> before,
        IReadOnlyList<RenderedFile> after,
        string name,
        IEnumerable<string> existingModules)
    {
        if (before.SingleOrDefault() is not { } withoutModule || after.SingleOrDefault() is not { } withModule)
        {
            return null;
        }

        var (oldDocument, newDocument) = (JsonNode.Parse(withoutModule.Content)!, JsonNode.Parse(withModule.Content)!);
        var paths = Added(oldDocument["paths"], newDocument["paths"]);
        var schemas = Added(oldDocument["components"]?["schemas"], newDocument["components"]?["schemas"]);
        if (paths.Count + schemas.Count == 0)
        {
            return null;
        }

        // The host maps modules in the order of their namespaces (ModuleDiscovery), each under /<module>.
        var later = existingModules
            .Where(module => string.CompareOrdinal(Names.ToPascalCase(module), Names.ToPascalCase(name)) > 0)
            .OrderBy(Names.ToPascalCase, StringComparer.Ordinal)
            .Select(module => "/" + module)
            .ToList();
        // The tags the new paths carry, which a copy without paths lacks.
        var tags = (newDocument["tags"] as JsonArray ?? [])
            .Select(tag => tag?["name"]?.GetValue<string>())
            .OfType<string>()
            .Where(tag => !(oldDocument["tags"] as JsonArray ?? []).Any(existing => existing?["name"]?.GetValue<string>() == tag))
            .ToList();
        return new OpenApiAdditions(paths, schemas, later, tags);
    }

    private static List<KeyValuePair<string, JsonNode>> Added(JsonNode? before, JsonNode? after) =>
        after is not JsonObject members
            ? []
            : [.. members
                .Where(member => before?.AsObject().ContainsKey(member.Key) != true)
                .Select(member => new KeyValuePair<string, JsonNode>(member.Key, member.Value!.DeepClone()))];

    /// <summary>The project with the module, as <c>fabric new</c> would write it with every module composed at once.</summary>
    private static ModuleAddition WholeProject(
        CatalogModel catalog,
        Composition composition,
        ProjectChoices choices,
        FabricRecord project,
        IReadOnlyList<string> newPacks)
    {
        var rendered = Renderer.Render(catalog, composition, choices, project.Name, project.RootNamespace);
        if (rendered.Errors.Count > 0)
        {
            return AdditionFailure(rendered.Errors);
        }

        var fabricYaml = FabricFile.Write(catalog, project.Name, project.Profile, choices, project.Namespace);
        return new ModuleAddition([], fabricYaml, [])
        {
            Experimental = ExperimentalOptions.Chosen(catalog, choices),
            NewPacks = newPacks,
            Project = [.. rendered.Files.Append(new RenderedFile(FabricFile.FileName, fabricYaml)).OrderBy(file => file.Path, StringComparer.Ordinal)],
            ReportOnlyRules = rendered.ReportOnlyRules,
        };
    }

    private static ModuleAddition AdditionFailure(IReadOnlyList<string> errors) => new([], null, errors);

    /// <summary>Resolve, check rules, compose, render, and add <c>fabric.yaml</c>. Stops at the first stage that fails.</summary>
    public static GenerationResult New(
        CatalogModel catalog,
        IReadOnlyDictionary<string, PackManifest> packs,
        string name,
        string? profile,
        IReadOnlyList<string> overrides)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(packs);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(overrides);

        return New(catalog, packs, name, profile, profile, overrides, rootNamespace: null, NothingRemoved);
    }

    /// <param name="rootNamespace">The namespace the project's code is in, recorded in <c>fabric.yaml</c>; <c>null</c> for the
    /// project's name in PascalCase, which <c>fabric.yaml</c> then does not record.</param>
    public static GenerationResult New(
        CatalogModel catalog,
        IReadOnlyDictionary<string, PackManifest> packs,
        string name,
        string? profile,
        IReadOnlyList<string> overrides,
        string? rootNamespace)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(packs);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(overrides);

        return New(catalog, packs, name, profile, profile, overrides, rootNamespace, NothingRemoved);
    }

    /// <param name="profile">The profile the choices are resolved from, if any.</param>
    /// <param name="recordedProfile">The profile <c>fabric.yaml</c> names, which a regeneration keeps even when the
    /// catalog no longer has it.</param>
    /// <param name="removedSamples">The samples the modules a pack brings are written without (ADR-0029).</param>
    private static GenerationResult New(
        CatalogModel catalog,
        IReadOnlyDictionary<string, PackManifest> packs,
        string name,
        string? profile,
        string? recordedProfile,
        IReadOnlyList<string> overrides,
        string? rootNamespace,
        IReadOnlyDictionary<string, IReadOnlyList<string>> removedSamples)
    {

        if (!Names.IsValid(name))
        {
            return Failure([$"project name '{name}' must be lower-case letters, digits and hyphens, starting with a letter."]);
        }

        if (rootNamespace is not null && Names.NamespaceProblem(rootNamespace) is { } namespaceProblem)
        {
            return Failure([namespaceProblem]);
        }

        var resolution = ChoiceResolver.Resolve(catalog, profile, overrides);
        if (resolution.Choices is not { } resolved)
        {
            return Failure(resolution.Errors);
        }

        var choices = new ProjectChoices(
            resolved.Project,
            resolved.ModuleDefaults,
            new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string>>>())
        {
            Settings = resolved.Settings,
            RemovedSamples = removedSamples,
        };

        // Only base and project-scoped packs bring modules (PackLoader), so the modules cannot change which packs bring them.
        // Checked as fabric validate and the catalog lint check it, without packs, so the three agree on every profile.
        var violations = RuleEvaluator.Check(catalog, resolved);
        if (violations.Count > 0)
        {
            return Failure(violations);
        }

        var bringing = Composer.Select(catalog, packs, choices).Where(pack => pack.Modules.Count > 0).ToList();
        if (bringing.Count > 0)
        {
            var (modules, moduleErrors) = PackModules.Resolve(catalog, bringing, choices);
            if (moduleErrors.Count > 0)
            {
                return Failure(moduleErrors);
            }

            choices = choices with { Modules = modules };
            var moduleViolations = RuleEvaluator.Check(catalog, resolved, modules);
            if (moduleViolations.Count > 0)
            {
                return Failure(NameDeclarers(moduleViolations, PackModules.Declarers(bringing)));
            }
        }

        var composition = Composer.Compose(catalog, packs, choices);
        List<string> compositionErrors = [
            .. composition.Errors,
            .. composition.Files
                .Where(file => file.Target == FabricFile.FileName)
                .Select(file => $"{file.Pack.Option} claims {FabricFile.FileName}, which the generator writes."),
        ];
        if (compositionErrors.Count > 0)
        {
            return Failure(compositionErrors);
        }

        var rendered = Renderer.Render(catalog, composition, choices, name, rootNamespace ?? Names.ToPascalCase(name));
        if (rendered.Errors.Count > 0)
        {
            return Failure(rendered.Errors);
        }

        var fabricFile = new RenderedFile(FabricFile.FileName, FabricFile.Write(catalog, name, recordedProfile, choices, rootNamespace));
        return new GenerationResult([.. rendered.Files.Append(fabricFile).OrderBy(file => file.Path, StringComparer.Ordinal)], [])
        {
            Experimental = ExperimentalOptions.Chosen(catalog, choices),
            ReportOnlyRules = rendered.ReportOnlyRules,
        };
    }

    /// <summary>
    /// Writes a project again from its <c>fabric.yaml</c> alone (ADR-0016 E4), with the calls <see cref="Regeneration"/>
    /// spells out: <see cref="New"/>, then <see cref="AddModule"/> for each module <c>new</c> did not bring, in order. A
    /// module that brings packs new to the project replaces the tree with the whole project it gives, which is what
    /// <c>add-module</c>'s merge leaves in a project nobody edited.
    /// A choice set this catalog rejects fails with the catalog's own errors, as <c>fabric new</c> would.
    /// </summary>
    public static GenerationResult Regenerate(CatalogModel catalog, IReadOnlyDictionary<string, PackManifest> packs, FabricRecord project)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(packs);
        ArgumentNullException.ThrowIfNull(project);

        var regeneration = Regeneration.From(project);
        // Every recorded choice is an override, so the profile only fills what fabric.yaml does not record. A profile the
        // catalog no longer has cannot do that, and the record still names it.
        var profile = regeneration.Profile is { } named && catalog.Profiles.ContainsKey(named) ? named : null;
        var removedSamples = project.Choices.RemovedSamples;
        var generated = New(
            catalog,
            packs,
            regeneration.Name,
            profile,
            regeneration.Profile,
            regeneration.Overrides,
            regeneration.Namespace,
            removedSamples);
        if (generated.Errors.Count > 0)
        {
            return generated;
        }

        var files = generated.Files.ToDictionary(file => file.Path, StringComparer.Ordinal);
        var experimental = generated.Experimental;
        List<ReportOnlyRule> reportOnlyRules = [.. generated.ReportOnlyRules];
        foreach (var module in regeneration.Modules)
        {
            var current = FabricFile.Read(new StringReader(files[FabricFile.FileName].Content), FabricFile.FileName);
            if (current.Choices.Modules.TryGetValue(module.Name, out var brought))
            {
                var recorded = project.Choices.Modules[module.Name];
                if (!KeepsRecorded(recorded, brought))
                {
                    return Failure([
                        $"module '{module.Name}' records {Describe(recorded)}, but a pack brings it with {Describe(brought)}; " +
                        "a module's choices are fixed (ADR-0001), so it cannot be regenerated.",
                    ]);
                }

                continue;
            }

            // What the project wrote so far records only its own modules' removed samples; this one's come from the record.
            var withRemovedSamples = current with { Choices = current.Choices with { RemovedSamples = removedSamples } };
            var addition = AddModule(catalog, packs, withRemovedSamples, module.Name, module.Overrides);
            if (addition.FabricYaml is not { } fabricYaml)
            {
                return Failure([.. addition.Errors.Select(error => $"add-module {module.Name}: {error}")]);
            }

            if (addition.Project is { } whole)
            {
                files = whole.ToDictionary(file => file.Path, StringComparer.Ordinal);
                experimental = addition.Experimental;
                reportOnlyRules = [.. addition.ReportOnlyRules];
                continue;
            }

            if (addition.Created.FirstOrDefault(file => files.ContainsKey(file.Path)) is { } existing)
            {
                return Failure([$"add-module {module.Name}: {existing.Path} already exists; add-module does not overwrite files."]);
            }

            foreach (var file in addition.Created)
            {
                files.Add(file.Path, file);
            }

            if (addition.OpenApi is { } openApi && files.TryGetValue(OpenApiAdditions.DocumentPath, out var document))
            {
                if (openApi.InsertInto(document.Content, out var extended) is { } refusal)
                {
                    return Failure([$"add-module {module.Name}: {refusal}"]);
                }

                files[OpenApiAdditions.DocumentPath] = document with { Content = extended };
            }

            files[FabricFile.FileName] = new RenderedFile(FabricFile.FileName, fabricYaml);
            experimental = addition.Experimental;
            reportOnlyRules.AddRange(addition.ReportOnlyRules);
        }

        return new GenerationResult([.. files.Values.OrderBy(file => file.Path, StringComparer.Ordinal)], [])
        {
            Experimental = experimental,
            ReportOnlyRules = [.. reportOnlyRules.Distinct().OrderBy(rule => rule.Name, StringComparer.Ordinal)],
        };
    }

    /// <summary>
    /// Whether the module a pack brings keeps every value the record holds. A dimension the catalog added since is not
    /// recorded, and takes its value as it would in a module added by hand.
    /// </summary>
    private static bool KeepsRecorded(IReadOnlyDictionary<string, IReadOnlyList<string>> recorded, IReadOnlyDictionary<string, IReadOnlyList<string>> brought) =>
        recorded.All(entry => brought.TryGetValue(entry.Key, out var value) && value.SequenceEqual(entry.Value));

    private static string Describe(IReadOnlyDictionary<string, IReadOnlyList<string>> values) =>
        string.Join(", ", values.Select(value => $"{value.Key}={string.Join(',', value.Value)}"));

    /// <summary>Puts the packs that bring a module in front of a rule violation reported for that module.</summary>
    private static List<string> NameDeclarers(IReadOnlyList<string> violations, Dictionary<string, List<string>> declarers) =>
        [.. violations.Select(violation => declarers
            .Where(declared => violation.StartsWith($"module '{declared.Key}': ", StringComparison.Ordinal))
            .Select(declared => $"{string.Join(", ", declared.Value)}: {violation}")
            .FirstOrDefault(violation))];

    private static GenerationResult Failure(IReadOnlyList<string> errors) => new([], errors);
}
