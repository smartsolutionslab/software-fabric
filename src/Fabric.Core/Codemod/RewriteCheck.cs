using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.CodeAnalysis;

namespace Fabric.Core.Codemod;

/// <summary>
/// What a rewrite of some sources brings that was not there before: a compiler error or warning, or another meaning of code
/// it leaves as it is. A rewrite inside the bodies of a file is only checked there, since nothing outside can notice it.
/// </summary>
internal sealed class RewriteCheck(SourceSet sources)
{
    private readonly Bindings bindings = new(sources);

    private readonly Lazy<ILookup<string, Diagnostic>> all = new(() => sources.Problems().ToLookup(PathOf, StringComparer.Ordinal));

    private readonly ConcurrentDictionary<string, IReadOnlyList<Diagnostic>> ofFile = new(StringComparer.Ordinal);

    /// <summary>The first thing in each file that is new or means something else, in the order of the files.</summary>
    public IReadOnlyList<OldUse> Find(IReadOnlyList<RewriteUnit> units)
    {
        SourceSet after;
        try
        {
            after = sources.With(units);
        }
        catch (ArgumentException overlap)
        {
            var (path, _) = units[^1].Edits[0];
            return [new OldUse(path, 1, $"its edits overlap ({overlap.Message})")];
        }

        var isLocal = units.All(unit => unit.IsLocal);
        var moves = units.SelectMany(unit => unit.Edits).ToLookup(edit => edit.Path, edit => edit.Change, StringComparer.Ordinal);
        var trees = isLocal ? [.. after.Trees.Where(tree => moves.Contains(tree.FilePath))] : after.Trees;
        var problems = isLocal ? null : after.Problems().ToLookup(PathOf, StringComparer.Ordinal);
        return
        [
            .. trees.AsParallel().AsOrdered().Select(tree => SourceSet.Guarded(tree.FilePath, () =>
            {
                var path = tree.FilePath;
                var before = isLocal ? ofFile.GetOrAdd(path, _ => sources.Problems(path)) : all.Value[path];
                return NewProblem(before, problems?[path] ?? after.Problems(path), moves[path]) ?? bindings.FirstChanged(tree, after, moves);
            })).OfType<OldUse>(),
        ];
    }

    /// <summary>
    /// The first problem of a file that was not there before: that says something else, or says it of other code. The sources
    /// never compile without problems, since the project's packages are not there; what counts is what a rewrite adds, even
    /// where it repairs as much.
    /// </summary>
    private static OldUse? NewProblem(IEnumerable<Diagnostic> before, IEnumerable<Diagnostic> after, IEnumerable<Microsoft.CodeAnalysis.Text.TextChange> moves)
    {
        var known = before.GroupBy(Identity).ToDictionary(problems => problems.Key, problems => problems.Select(problem => Moves.Around(problem.Location.SourceSpan, moves)).ToList());
        foreach (var problem in after)
        {
            var index = known.TryGetValue(Identity(problem), out var places) ? places.FindIndex(place => place.IntersectsWith(problem.Location.SourceSpan)) : -1;
            if (index < 0)
            {
                var line = problem.Location.GetLineSpan().StartLinePosition.Line + 1;
                return new OldUse(PathOf(problem), line, $"this would not compile ({problem.Id}: {problem.GetMessage(CultureInfo.InvariantCulture)})");
            }

            places!.RemoveAt(index);
        }

        return null;
    }

    private static string PathOf(Diagnostic problem) => problem.Location.SourceTree!.FilePath;

    private static (string Id, string Message) Identity(Diagnostic problem) => (problem.Id, problem.GetMessage(CultureInfo.InvariantCulture));
}
