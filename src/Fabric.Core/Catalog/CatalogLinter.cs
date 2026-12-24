using Fabric.Core.Choices;
using Fabric.Core.Generation;

namespace Fabric.Core.Catalog;

/// <summary>
/// Checks that the catalog is consistent with itself: every condition names real dimensions and options with an
/// operator that fits (a dimension's own requires included), every default is an option, every default-from can give one, and every profile resolves and satisfies every rule.
/// </summary>
public static class CatalogLinter
{
    public static IReadOnlyList<string> Check(CatalogModel catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);

        List<string> problems = [];
        foreach (var dimension in catalog.Dimensions.Values)
        {
            CheckDimension(catalog, dimension, problems);
        }

        foreach (var dimension in catalog.Dimensions.Values.Where(dimension => dimension.Changeable || dimension is { Scope: DimensionScope.Project, HasTransitions: true }))
        {
            CheckChangeable(catalog, dimension, problems);
        }

        problems.AddRange(ActiveWhenCycles.Find(catalog));

        foreach (var profile in catalog.Profiles.Keys)
        {
            CheckProfile(catalog, profile, problems);
        }

        return problems;
    }

    private static void CheckDimension(CatalogModel catalog, Dimension dimension, List<string> problems)
    {
        if (dimension.Options.Count == 0)
        {
            problems.Add($"{dimension.Id}: has no options.");
        }

        if (dimension.Default is { } defaults)
        {
            if (!dimension.Multi && defaults.Count != 1)
            {
                problems.Add($"{dimension.Id}: default has {defaults.Count} values, but the dimension is single-valued.");
            }

            problems.AddRange(defaults
                .Where(option => !dimension.Options.ContainsKey(option))
                .Select(option => $"{dimension.Id}: default '{option}' is not an option."));
        }

        if (dimension.DefaultFrom is { } defaultFrom)
        {
            CheckDefaultFrom(catalog, dimension, defaultFrom, problems);
        }

        if (dimension.ActiveWhen is { } activeWhen)
        {
            CheckCondition(catalog, $"{dimension.Id} active-when", activeWhen, problems);
        }

        foreach (var condition in dimension.Requires)
        {
            var subject = $"{dimension.Id} requires";
            if (condition.Dimension == dimension.Id && !dimension.Multi)
            {
                problems.Add($"{subject}: condition '{condition}' refers to its own single-valued dimension; remove the options it refuses instead.");
            }

            CheckCondition(catalog, subject, condition, problems);
        }

        foreach (var option in dimension.Options.Values)
        {
            foreach (var condition in option.Requires.Concat(option.Conflicts))
            {
                CheckCondition(catalog, $"{dimension.Id}={option.Id}", condition, problems);
            }

            foreach (var setting in option.Settings.Values)
            {
                CheckSetting(dimension, option, setting, problems);
            }

            CheckChangeableFrom(dimension, option, problems);
        }
    }

    /// <summary>
    /// <c>changeable-from</c> lists the transitions to this option: a module's (ADR-0016 C4), or the project's where only some
    /// are possible (C5, O6). C2's check that no other dimension names the dimension applies to the project's only: a
    /// module's, such as crud to ddd, is meant to activate another module dimension, and the changed module's choices are
    /// validated by the catalog's rules as any generation is.
    /// </summary>
    private static void CheckChangeableFrom(Dimension dimension, CatalogOption option, List<string> problems)
    {
        if (option.ChangeableFrom.Count == 0)
        {
            return;
        }

        var subject = $"{dimension.Id}={option.Id}";
        if (dimension.Changeable)
        {
            problems.Add($"{subject}: changeable-from beside changeable: true, which allows every change of {dimension.Id} already; keep one of the two (ADR-0016 C2, C5).");
            return;
        }

        foreach (var from in option.ChangeableFrom)
        {
            if (from == option.Id)
            {
                problems.Add($"{subject}: changeable-from names {from} itself; a change is from one option to another (ADR-0016 C4).");
            }
            else if (!dimension.Options.ContainsKey(from))
            {
                problems.Add($"{subject}: changeable-from names '{from}', which is not an option of {dimension.Id} (ADR-0016 C4).");
            }
        }
    }

    /// <summary>
    /// What ADR-0016 C2 can check of "safe to change": <c>fabric change</c> sets project choices, and a changed value must
    /// not decide whether another dimension is active, allowed or defaulted, or the change would reach past its own files.
    /// </summary>
    private static void CheckChangeable(CatalogModel catalog, Dimension dimension, List<string> problems)
    {
        if (dimension.Scope != DimensionScope.Project)
        {
            problems.Add($"{dimension.Id}: is changeable but module-scoped; fabric change sets project choices only (ADR-0016 C2).");
        }

        foreach (var other in catalog.Dimensions.Values.Where(other => other.Id != dimension.Id))
        {
            List<string> subjects = [];
            if (other.ActiveWhen?.Dimension == dimension.Id)
            {
                subjects.Add($"{other.Id} active-when");
            }

            if (other.Requires.Any(condition => condition.Dimension == dimension.Id))
            {
                subjects.Add($"{other.Id} requires");
            }

            subjects.AddRange(other.Options.Values
                .Where(option => option.Requires.Concat(option.Conflicts).Any(condition => condition.Dimension == dimension.Id))
                .Select(option => $"{other.Id}={option.Id}"));
            if (other.DefaultFrom == dimension.Id)
            {
                subjects.Add($"{other.Id} default-from");
            }

            problems.AddRange(subjects.Select(subject =>
                $"{dimension.Id}: is changeable, but {subject} names it; changing it could change what else is chosen, so it cannot be changeable (ADR-0016 C2)."));
        }
    }

    /// <summary>A setting's key in fabric.yaml is <c>&lt;dimension&gt;.&lt;option&gt;.&lt;setting&gt;</c>, so its id holds no dot.</summary>
    private static void CheckSetting(Dimension dimension, CatalogOption option, OptionSetting setting, List<string> problems)
    {
        var subject = $"{dimension.Id}={option.Id}: setting '{setting.Id}'";
        if (!Names.IsValid(setting.Id))
        {
            problems.Add($"{subject} must be lower-case letters, digits and hyphens, starting with a letter.");
        }

        if (dimension.Scope != DimensionScope.Project)
        {
            problems.Add($"{subject} is on a module-scoped dimension; settings are project-wide, so only project-scoped options declare them.");
        }

        var (minimum, maximum) = (SettingNumber.Format(setting.Minimum), SettingNumber.Format(setting.Maximum));
        if (setting.Minimum > setting.Maximum)
        {
            problems.Add($"{subject} has minimum {minimum} above its maximum {maximum}.");
        }
        else if (setting.Default < setting.Minimum || setting.Default > setting.Maximum)
        {
            problems.Add($"{subject} defaults to {SettingNumber.Format(setting.Default)}, outside its range {minimum} to {maximum}.");
        }
    }

    private static void CheckDefaultFrom(CatalogModel catalog, Dimension dimension, string defaultFrom, List<string> problems)
    {
        if (dimension.Default is not null)
        {
            problems.Add($"{dimension.Id}: has both default and default-from; use one.");
        }

        if (dimension.Multi)
        {
            problems.Add($"{dimension.Id}: default-from is only for a single-valued dimension.");
        }

        if (defaultFrom == dimension.Id)
        {
            problems.Add($"{dimension.Id}: default-from names its own dimension.");
        }
        else if (!catalog.Dimensions.TryGetValue(defaultFrom, out var followed))
        {
            problems.Add($"{dimension.Id}: default-from names unknown dimension '{defaultFrom}'.");
        }
        else if (followed.Multi)
        {
            problems.Add($"{dimension.Id}: default-from names multi-valued {followed.Id}; it can follow only a single-valued dimension.");
        }
        else if (!followed.Options.Keys.Any(dimension.Options.ContainsKey))
        {
            problems.Add($"{dimension.Id}: default-from names {followed.Id}, which shares no option with it, so it never gives a default.");
        }
    }

    private static void CheckCondition(CatalogModel catalog, string subject, Condition condition, List<string> problems)
    {
        var prefix = $"{subject}: condition '{condition}'";
        if (!catalog.Dimensions.TryGetValue(condition.Dimension, out var target))
        {
            problems.Add($"{prefix} names unknown dimension '{condition.Dimension}'.");
            return;
        }

        problems.AddRange(condition.Options
            .Where(option => !target.Options.ContainsKey(option))
            .Select(option => $"{prefix} names '{option}', which is not an option of {target.Id}."));

        if (target.Multi && condition.Operator != ConditionOperator.Has)
        {
            problems.Add($"{prefix} uses '{Symbol(condition.Operator)}' on multi-valued {target.Id}; use has.");
        }
        else if (!target.Multi && condition.Operator == ConditionOperator.Has)
        {
            problems.Add($"{prefix} uses 'has' on single-valued {target.Id}; use ==, != or in.");
        }
    }

    private static void CheckProfile(CatalogModel catalog, string profile, List<string> problems)
    {
        var resolution = ChoiceResolver.Resolve(catalog, profile, []);
        var findings = resolution.Choices is { } choices
            ? RuleEvaluator.Check(catalog, choices)
            : resolution.Errors;

        problems.AddRange(findings.Select(finding => $"profile '{profile}': {finding}"));
    }

    private static string Symbol(ConditionOperator conditionOperator) => conditionOperator switch
    {
        ConditionOperator.Equals => "==",
        ConditionOperator.NotEquals => "!=",
        ConditionOperator.In => "in",
        ConditionOperator.Has => "has",
        _ => throw new InvalidOperationException($"Unknown operator {conditionOperator}."),
    };
}
