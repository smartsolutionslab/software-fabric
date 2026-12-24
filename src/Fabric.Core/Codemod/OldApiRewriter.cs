namespace Fabric.Core.Codemod;

/// <summary>
/// The codemod of ADR-0016 C5 (#921): rewrites code written for <c>typed-outcomes</c> and <c>option</c> to what a
/// project moved to <c>union</c> and <c>nullable</c> writes. It works on the sources' own semantic model, compiled
/// against the running runtime alone, so it needs no build of the project; what that model does not decide, and what
/// would not compile rewritten or make a name beside it mean something else, is left as it is and named. The same sources
/// give the same result, in any order.
/// </summary>
public static class OldApiRewriter
{
    public static Rewriting Rewrite(RewriteRequest request) => Rewrite(request, entering: _ => { });

    /// <param name="request">What to rewrite.</param>
    /// <param name="entering">Called with the path of each file before it is read, for a test to fail there.</param>
    internal static Rewriting Rewrite(RewriteRequest request, Action<string> entering)
    {
        ArgumentNullException.ThrowIfNull(request);

        var before = SourceSet.Compile(request, entering);
        var after = before;
        SortedSet<OldUse> left = new(Comparer<OldUse>.Create(ByPlace));

        // Until a pass changes nothing: what is left is then named as it stands in the rewritten sources, and a second run
        // finds nothing to do. A rewrite taken back is not tried again before that last pass.
        HashSet<string> takenBack = new(StringComparer.Ordinal);
        while (true)
        {
            var (start, skipped) = (after, takenBack.Count);
            left.Clear();
            if (request.Absence)
            {
                after = ApplyWhatCompiles(after, AbsencePlan.Of(after), left, takenBack);
            }

            if (request.Results)
            {
                after = ApplyWhatCompiles(after, ResultPlan.Of(after), left, takenBack);
            }

            if (!ReferenceEquals(after, start))
            {
                continue;
            }

            if (skipped == 0)
            {
                return new Rewriting(after.ChangedSince(before), [.. left]);
            }

            takenBack.Clear();
        }
    }

    /// <summary>
    /// Makes the plan's rewrites but those that bring something new. The options of one type stand or fall together across
    /// the project, since they are assigned to each other; what is rewritten in a body stands or falls with its file.
    /// </summary>
    private static SourceSet ApplyWhatCompiles(SourceSet sources, RewritePlan plan, SortedSet<OldUse> left, HashSet<string> takenBack)
    {
        left.UnionWith(plan.Left);
        var check = new RewriteCheck(sources);
        RewriteUnit[] units = [.. plan.Units.Where(unit => !takenBack.Contains(unit.Key))];
        List<RewriteUnit> kept = [];
        Keep(units.Where(unit => !unit.IsLocal).ToArray());
        if (kept.Count == 0)
        {
            KeepLocal([.. units.Where(unit => unit.IsLocal)]);
        }

        return kept.Count == 0 ? sources : sources.With(kept);

        // Halves what fails until what is wrong stands alone.
        void Keep(RewriteUnit[] tried)
        {
            if (tried.Length == 0)
            {
                return;
            }

            var found = check.Find([.. kept, .. tried]);
            if (found.Count == 0)
            {
                kept.AddRange(tried);
            }
            else if (tried is [var alone])
            {
                TakeBack(alone, found[0]);
            }
            else
            {
                Keep(tried[..(tried.Length / 2)]);
                Keep(tried[(tried.Length / 2)..]);
            }
        }

        void KeepLocal(RewriteUnit[] tried)
        {
            while (tried.Length > 0)
            {
                var found = check.Find(tried).ToDictionary(use => use.Path, StringComparer.Ordinal);
                if (found.Count == 0)
                {
                    kept.AddRange(tried);
                    return;
                }

                foreach (var unit in tried.Where(unit => found.ContainsKey(unit.Edits[0].Path)))
                {
                    TakeBack(unit, found[unit.Edits[0].Path]);
                }

                tried = [.. tried.Where(unit => !found.ContainsKey(unit.Edits[0].Path))];
            }
        }

        void TakeBack(RewriteUnit unit, OldUse found)
        {
            takenBack.Add(unit.Key);
            left.Add(found with { Reason = $"{unit.Name} stays as it is: rewritten, {found.Reason}." });
        }
    }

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
