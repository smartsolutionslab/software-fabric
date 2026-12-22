using System.Globalization;
using Microsoft.CodeAnalysis;

namespace Fabric.Core.Codemod;

/// <summary>
/// The codemod of ADR-0016 C5 (#921): rewrites code written for <c>typed-outcomes</c> and <c>option</c> to what a
/// project moved to <c>union</c> and <c>nullable</c> writes. It works on the sources' own semantic model, compiled
/// against the running runtime alone, so it needs no build of the project; what that model does not decide, and what
/// would not compile rewritten or make a name beside it mean
/// something else, is left as it is and named. The same sources give the same result, in any order.
/// </summary>
public static class OldApiRewriter
{
    public static Rewriting Rewrite(RewriteRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var before = SourceSet.Compile(request);
        var after = before;
        SortedSet<OldUse> left = new(Comparer<OldUse>.Create(ByPlace));

        // Until a pass changes nothing: what is left is then named as it stands in the rewritten sources, and a second run
        // finds nothing to do.
        SourceSet start;
        do
        {
            start = after;
            left.Clear();
            if (request.Absence)
            {
                after = ApplyWhatCompiles(after, AbsencePlan.Of(after), left);
            }

            if (request.Results)
            {
                after = ApplyWhatCompiles(after, ResultPlan.Of(after), left);
                after = ApplyWhatCompiles(after, ErrorTypePlan.Of(after), left);
            }
        }
        while (after.ChangedSince(start).Count > 0);

        return new Rewriting(after.ChangedSince(before), [.. left]);
    }

    /// <summary>
    /// Makes the plan's rewrites, or, where one brings a compiler error, every one but those: the options of one type stand
    /// or fall together across the project, since they are assigned to each other; so do the results of a file.
    /// </summary>
    private static SourceSet ApplyWhatCompiles(SourceSet sources, RewritePlan plan, SortedSet<OldUse> left)
    {
        left.UnionWith(plan.Left);
        var units = plan.Units;
        if (units.Count == 0)
        {
            return sources;
        }

        var baseline = sources.Problems();
        var bindings = new Bindings(sources);
        var all = sources.With(units);
        if (NewProblem(baseline, units, all) is null && bindings.FirstChanged(units, all) is null)
        {
            return all;
        }

        List<RewriteUnit> kept = [];
        foreach (var unit in units)
        {
            RewriteUnit[] tried = [.. kept, unit];
            var rewritten = sources.With(tried);
            if (NewProblem(baseline, tried, rewritten) is not { } problem)
            {
                if (bindings.FirstChanged(tried, rewritten) is { } changed)
                {
                    left.Add(changed with { Reason = $"{unit.Name} stays as it is: rewritten, {changed.Reason}." });
                }
                else
                {
                    kept.Add(unit);
                }

                continue;
            }

            var line = problem.Location.GetLineSpan().StartLinePosition.Line + 1;
            left.Add(new OldUse(
                problem.Location.SourceTree!.FilePath,
                line,
                $"{unit.Name} stays as it is: rewritten, this would not compile ({problem.Id}: {problem.GetMessage(CultureInfo.InvariantCulture)})"));
        }

        return sources.With(kept);
    }

    /// <summary>
    /// The first problem of the rewritten sources that was not there before: that says something else, or says it of other
    /// code. The sources never compile without problems, since the project's packages are not there; what counts is what a
    /// rewrite adds, even where it repairs as much.
    /// </summary>
    private static Diagnostic? NewProblem(IReadOnlyList<Diagnostic> before, IReadOnlyList<RewriteUnit> units, SourceSet after)
    {
        var moves = units.SelectMany(unit => unit.Edits).ToLookup(edit => edit.Path, edit => edit.Change, StringComparer.Ordinal);
        var known = before
            .GroupBy(Identity)
            .ToDictionary(problems => problems.Key, problems => problems.Select(problem => Moves.Around(problem.Location.SourceSpan, moves[problems.Key.Path])).ToList());
        return after.Problems().FirstOrDefault(problem =>
        {
            var index = known.TryGetValue(Identity(problem), out var places) ? places.FindIndex(place => place.IntersectsWith(problem.Location.SourceSpan)) : -1;
            if (index >= 0)
            {
                places!.RemoveAt(index);
            }

            return index < 0;
        });
    }

    private static (string Path, string Id, string Message) Identity(Diagnostic problem) =>
        (problem.Location.SourceTree!.FilePath, problem.Id, problem.GetMessage(CultureInfo.InvariantCulture));

    private static int ByPlace(OldUse? one, OldUse? other)
    {
        var byPath = string.CompareOrdinal(one!.Path, other!.Path);
        if (byPath != 0)
        {
            return byPath;
        }

        var byLine = one.Line.CompareTo(other.Line);
        return byLine != 0 ? byLine : string.CompareOrdinal(one.Reason, other.Reason);
    }
}
