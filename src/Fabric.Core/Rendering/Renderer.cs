using System.Text.RegularExpressions;
using Fabric.Core.Catalog;
using Fabric.Core.Choices;
using Fabric.Core.Generation;
using Fabric.Core.Packs;
using Scriban;
using Scriban.Functions;
using Scriban.Parsing;
using Scriban.Runtime;
using Scriban.Syntax;

namespace Fabric.Core.Rendering;

/// <summary>
/// Renders a composition with Scriban. Templates see <c>name</c>, <c>namespace</c> (the root namespace), <c>project</c>,
/// <c>module_defaults</c>, <c>modules</c>, <c>settings</c> (chosen options' numbers, by <c>dimension.option.setting</c>), <c>report_only_rules</c> (ADR-0021), <c>module</c> (with its own <c>report_only_rules</c>, and <c>removed_samples</c>, ADR-0029) (per-module files only) and <c>slots</c> (files only). Nothing from the clock or the machine is
/// available, unknown variables are errors, and output uses LF, so the same input always renders the same bytes.
/// A file's <c>when</c> condition sees the same names as its template; the file is written only when it is <c>true</c>.
/// </summary>
public static partial class Renderer
{
    /// <summary>
    /// The iterations a template may take for each module, and once more for the project. Building a list with
    /// <c>array.add</c> takes the square of its length, so a project reached Scriban's own limit, 1000 whatever its size,
    /// at 10 to 15 modules (#1089); this one it reaches at some 2000.
    /// </summary>
    private const int IterationsPerModule = 10_000;

    /// <summary>
    /// The characters a template may write for each module, and once more for the project; Scriban's own limit is this
    /// whatever its size.
    /// </summary>
    private const int CharactersPerModule = 1024 * 1024;

    /// <summary>
    /// What every template and condition sees of Scriban's own functions. Made once and read-only, as Scriban keeps its
    /// own: an object of functions is filled by reflection, and one for each template took most of a generation's time.
    /// </summary>
    private static readonly ScriptObject Builtins = ReadOnlyBuiltins();

    public static RenderedProject Render(CatalogModel catalog, Composition composition, ProjectChoices choices, string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        return Render(catalog, composition, choices, name, Names.ToPascalCase(name));
    }

    /// <param name="rootNamespace">What templates see as <c>namespace</c>, in place of the name in PascalCase.</param>
    public static RenderedProject Render(CatalogModel catalog, Composition composition, ProjectChoices choices, string name, string rootNamespace)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(composition);
        ArgumentNullException.ThrowIfNull(choices);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(rootNamespace);

        List<string> errors = [];
        var functions = Functions(composition, errors);
        var reportOnlyRules = Written(catalog, composition, choices, name, rootNamespace, functions);
        var model = Model(catalog, choices, name, rootNamespace, reportOnlyRules);
        var slots = Slots(composition, functions, errors, model);

        List<RenderedFile> files = [];
        List<ComposedFile> written = [];
        foreach (var file in composition.Files)
        {
            var scope = new ScriptObject { ["slots"] = slots };
            if (file.Module is { } module)
            {
                scope["module"] = Module(catalog, choices, module, reportOnlyRules);
            }

            if (file.File.When is { } condition && !Holds(file, condition, errors, model, scope))
            {
                continue;
            }

            written.Add(file);
            if (RenderTemplate(file.Pack, file.File.Template, functions, errors, model, scope) is { } content)
            {
                files.Add(new RenderedFile(file.Target, content));
            }
        }

        // Membership was decided on slots rendered without the rules; a slot that reads them could write a rule's file it left out, or the reverse.
        errors.AddRange(composition.ReportOnlyRules
            .Where(rule => written.Any(file => Generates(file, rule)) != reportOnlyRules.Contains(rule))
            .Select(rule => $"{rule.Name}: whether its file is written depends on report_only_rules, through a slot its condition reads (ADR-0021)."));

        return errors.Count > 0
            ? new RenderedProject([], errors)
            : new RenderedProject([.. files.OrderBy(file => file.Path, StringComparer.Ordinal)], []) { ReportOnlyRules = reportOnlyRules };
    }

    /// <summary>Every slot's contributions rendered and joined, as templates and conditions see them.</summary>
    private static ScriptObject Slots(Composition composition, IReadOnlyList<Template> functions, List<string> errors, ScriptObject model)
    {
        var slots = new ScriptObject();
        foreach (var (slot, entries) in composition.Slots.Where(slot => slot.Key != Composer.TemplateFunctionsSlot))
        {
            // A contribution that renders empty or whitespace-only under its pack's conditions leaves no trace, not even a separator.
            var parts = entries
                .Select(entry => RenderTemplate(entry.Pack, entry.Contribution.Template, functions, errors, model))
                .OfType<string>()
                .Where(part => !string.IsNullOrWhiteSpace(part));
            var separator = composition.SlotSeparators?.GetValueOrDefault(slot) ?? "\n";
            slots.SetValue(slot, string.Join(separator, parts), readOnly: true);
        }

        return slots;
    }

    /// <summary>
    /// The Scriban code packs contribute to <see cref="Composer.TemplateFunctionsSlot"/>, each parsed on its own so that an error names its own
    /// file and line, and so that a template's errors are not offset by the functions evaluated in front of it.
    /// </summary>
    private static List<Template> Functions(Composition composition, List<string> errors)
    {
        List<Template> functions = [];
        foreach (var entry in composition.Slots.GetValueOrDefault(Composer.TemplateFunctionsSlot) ?? [])
        {
            var path = entry.Contribution.Template;
            var template = Template.Parse(
                File.ReadAllText(Path.Combine(entry.Pack.Directory, path)),
                path,
                lexerOptions: new LexerOptions { Mode = ScriptMode.ScriptOnly });
            if (template.HasErrors)
            {
                errors.Add($"{entry.Pack.Option}: {path}: {string.Join("; ", template.Messages)}");
                continue;
            }

            functions.Add(template);
        }

        return functions;
    }

    private static string? RenderTemplate(PackManifest pack, string templatePath, IReadOnlyList<Template> functions, List<string> errors, params ScriptObject[] globals)
    {
        var label = $"{pack.Option}: {templatePath}";
        var template = Template.Parse(File.ReadAllText(Path.Combine(pack.Directory, templatePath)), templatePath);
        if (template.HasErrors)
        {
            errors.Add($"{label}: {string.Join("; ", template.Messages)}");
            return null;
        }

        try
        {
            var context = Context(globals);
            foreach (var function in functions)
            {
                function.Evaluate(context);
            }

            return Tidy(template.Render(context).Replace("\r\n", "\n", StringComparison.Ordinal));
        }
        catch (ScriptRuntimeException exception)
        {
            errors.Add($"{label}: {exception.Message}");
            return null;
        }
    }

    /// <summary>
    /// The composition's report-only rules whose file is written (ADR-0021): a gated file whose <c>when</c> is false
    /// generates no rule. Its condition sees the slots it is rendered with, rendered before the templates see the rules,
    /// so without them; an error in either is reported when the file is rendered.
    /// </summary>
    private static List<ReportOnlyRule> Written(
        CatalogModel catalog,
        Composition composition,
        ProjectChoices choices,
        string name,
        string rootNamespace,
        IReadOnlyList<Template> functions)
    {
        if (composition.ReportOnlyRules.Count == 0)
        {
            return [];
        }

        var model = Model(catalog, choices, name, rootNamespace, []);
        List<string> ignored = [];
        var slots = Slots(composition, functions, ignored, model);
        return [.. composition.ReportOnlyRules.Where(rule => composition.Files.Any(file =>
            Generates(file, rule)
            && (file.File.When is not { } condition || Holds(file, condition, ignored, model, Scope(catalog, choices, file, slots)))))];
    }

    private static bool Generates(ComposedFile file, ReportOnlyRule rule) =>
        file.Module == rule.Module
        && file.Target.EndsWith(".cs", StringComparison.Ordinal)
        && Composer.RuleName(file.Target) == rule.Name
        && file.Pack.Gates.Any(gate => gate.EnforcedFrom == rule.Release && gate.File == file.File.Template);

    private static ScriptObject Scope(CatalogModel catalog, ProjectChoices choices, ComposedFile file, ScriptObject slots) =>
        file.Module is { } module
            ? new ScriptObject { ["slots"] = slots, ["module"] = Module(catalog, choices, module, []) }
            : new ScriptObject { ["slots"] = slots };

    /// <summary>
    /// Evaluates a file's <c>when</c>. Only <c>true</c> or <c>false</c> is an answer: a condition that does not parse, fails or yields anything else is
    /// an error naming the pack and the file, never a silent <c>false</c> (ADR-0006 rule 2).
    /// </summary>
    private static bool Holds(ComposedFile file, string condition, List<string> errors, params ScriptObject[] globals)
    {
        var label = $"{file.Pack.Option}: {file.File.Template} ({file.Target}): when '{condition}'";
        var template = Template.Parse(condition, "pack.yaml", lexerOptions: new LexerOptions { Mode = ScriptMode.ScriptOnly });
        if (template.HasErrors)
        {
            errors.Add($"{label}: {string.Join("; ", template.Messages)}");
            return false;
        }

        try
        {
            // Templates keep Scriban's relaxed member access; a condition does not, so a misspelled key fails instead of reading as false.
            var context = Context(globals);
            context.EnableRelaxedMemberAccess = false;
            var value = template.Evaluate(context);
            if (value is bool holds)
            {
                return holds;
            }

            errors.Add($"{label} must be true or false, got '{value ?? "null"}'.");
            return false;
        }
        catch (ScriptRuntimeException exception)
        {
            errors.Add($"{label}: {exception.Message}");
            return false;
        }
    }

    /// <summary>
    /// The limits on iterations and text, which stop a template that never ends, grow with the project's modules. Text over
    /// its limit is an error; by default Scriban cuts it short and says nothing. Its other limits, on nested calls and on
    /// one regular expression's time, do not depend on the number of modules and stay as they are.
    /// </summary>
    private static TemplateContext Context(ScriptObject[] globals)
    {
        var modules = globals.Select(global => global.GetSafeValue<ScriptArray>("modules")).FirstOrDefault(found => found is not null);
        var units = 1 + (modules?.Count ?? 0);
        var context = new TemplateContext(Builtins)
        {
            StrictVariables = true,
            LoopLimit = int.CreateSaturating((long)IterationsPerModule * units),
            LimitToString = int.CreateSaturating((long)CharactersPerModule * units),
            OnStringLimit = ScriptLimitBehavior.Throw,
            OnOutputLimit = ScriptLimitBehavior.Throw,
        };
        foreach (var global in globals)
        {
            context.PushGlobal(global);
        }

        return context;
    }

    /// <summary>An empty slot leaves its line behind; whitespace-only lines become empty and blank-line runs collapse to one.</summary>
    private static string Tidy(string content) =>
        BlankLineRun().Replace(WhitespaceOnlyLine().Replace(content, string.Empty), "\n\n");

    [GeneratedRegex(@"(?m)^[ \t]+$")]
    private static partial Regex WhitespaceOnlyLine();

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex BlankLineRun();

    /// <summary>Scriban's built-ins minus <c>date</c>, <c>timespan</c> and <c>math</c>, which can read the clock or a random source.</summary>
    private static ScriptObject ReadOnlyBuiltins()
    {
        var builtins = new ScriptObject();
        builtins.SetValue("array", new ArrayFunctions { IsReadOnly = true }, readOnly: true);
        builtins.SetValue("html", new HtmlFunctions { IsReadOnly = true }, readOnly: true);
        builtins.SetValue("object", new ObjectFunctions { IsReadOnly = true }, readOnly: true);
        builtins.SetValue("regex", new RegexFunctions { IsReadOnly = true }, readOnly: true);
        builtins.SetValue("string", new StringFunctions { IsReadOnly = true }, readOnly: true);
        builtins.IsReadOnly = true;
        return builtins;
    }

    private static ScriptObject Model(CatalogModel catalog, ProjectChoices choices, string name, string rootNamespace, IReadOnlyList<ReportOnlyRule> reportOnlyRules)
    {

        var modules = new ScriptArray();
        foreach (var moduleName in choices.Modules.Keys)
        {
            modules.Add(Module(catalog, choices, moduleName, reportOnlyRules));
        }

        return new ScriptObject
        {
            ["name"] = name,
            ["namespace"] = rootNamespace,
            ["project"] = Values(catalog, choices.Project),
            ["module_defaults"] = Values(catalog, choices.ModuleDefaults),
            ["modules"] = modules,
            ["settings"] = Settings(choices.Settings),
            ["report_only_rules"] = Rules(reportOnlyRules, module: null),
        };
    }

    private static ScriptObject Module(
        CatalogModel catalog,
        ProjectChoices choices,
        string name,
        IReadOnlyList<ReportOnlyRule> reportOnlyRules) =>
        new()
        {
            ["name"] = name,
            ["namespace"] = Names.ToPascalCase(name),
            ["values"] = Values(catalog, choices.Modules[name]),
            ["removed_samples"] = new ScriptArray(choices.SamplesRemovedFrom(name)),
            ["report_only_rules"] = Rules(reportOnlyRules, name),
        };

    /// <summary>The report-only rules of the project's own files (<paramref name="module"/> <c>null</c>) or of one module's (ADR-0021).</summary>
    private static ScriptArray Rules(IReadOnlyList<ReportOnlyRule> reportOnlyRules, string? module)
    {
        var rules = new ScriptArray();
        foreach (var rule in reportOnlyRules.Where(rule => rule.Module == module))
        {
            rules.Add(new ScriptObject { ["name"] = rule.Name, ["release"] = rule.Release });
        }

        return rules;
    }

    private static ScriptObject Settings(IReadOnlyDictionary<string, decimal> settings)
    {
        var result = new ScriptObject();
        foreach (var (key, value) in settings)
        {
            result[key] = value;
        }

        return result;
    }

    /// <summary>Single-valued dimensions become strings, multi-valued ones lists.</summary>
    private static ScriptObject Values(CatalogModel catalog, IReadOnlyDictionary<string, IReadOnlyList<string>> values)
    {
        var result = new ScriptObject();
        foreach (var (dimension, chosen) in values)
        {
            var multi = catalog.Dimensions.TryGetValue(dimension, out var definition) && definition.Multi;
            result[dimension] = multi ? new ScriptArray(chosen) : chosen.Single();
        }

        return result;
    }
}
