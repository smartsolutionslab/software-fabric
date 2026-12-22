using Microsoft.CodeAnalysis;

namespace Fabric.Core.Codemod;

/// <summary>
/// The codemod of ADR-0016 C5 (#921): rewrites code written for <c>typed-outcomes</c> and <c>option</c> to what a
/// project moved to <c>union</c> and <c>nullable</c> writes. It works on the sources' own semantic model, compiled
/// against the running runtime alone, so it needs no build of the project; what that model does not decide, and what
/// would not compile rewritten, is left as it is and named. The same sources give the same result, in any order.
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
        var all = sources.With(units);
        if (NewProblem(baseline, all) is null)
        {
            return all;
        }

        List<RewriteUnit> kept = [];
        foreach (var unit in units)
        {
            if (NewProblem(baseline, sources.With([.. kept, unit])) is not { } problem)
            {
                kept.Add(unit);
                continue;
            }

            var line = problem.Location.GetLineSpan().StartLinePosition.Line + 1;
            left.Add(new OldUse(
                problem.Location.SourceTree!.FilePath,
                line,
                $"{unit.Name} stays as it is: rewritten, this would not compile ({problem.Id}: {problem.GetMessage(System.Globalization.CultureInfo.InvariantCulture)})"));
        }

        return sources.With(kept);
    }

    /// <summary>
    /// The first problem of a kind and file the rewritten sources have more of than before. The sources never compile
    /// without problems, since the project's packages are not there; what counts is what a rewrite adds.
    /// </summary>
    private static Diagnostic? NewProblem(ILookup<(string Path, string Id), Diagnostic> before, SourceSet after) =>
        after.Problems().FirstOrDefault(problems => problems.Count() > before[problems.Key].Count())?.First();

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
