using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Fabric.Core.Codemod;

/// <summary>
/// The sources are compiled as one, with the global usings of all projects, so a name may there mean what only another
/// project's using brings. A file is read only where every name means the same with nothing but the usings that surely apply
/// to it: what is meant with both is meant with any set between them.
/// </summary>
internal static partial class UsingScopes
{
    private static readonly HashSet<string> OldNames = ["Success", "Failure", "IsFailure", "IsSuccess", "MapError", "HasValue", "Option"];

    /// <summary>The names the sources declare that a using with an MSBuild property in it may stand for.</summary>
    public static IEnumerable<string> Computed(IEnumerable<string> usings, CSharpCompilation compilation)
    {
        foreach (var name in usings.Where(name => !name.Contains('=', StringComparison.Ordinal)))
        {
            const string isStatic = "static ";
            var ofType = name.StartsWith(isStatic, StringComparison.Ordinal);
            var pattern = new Regex($"^{string.Join(".*", Property().Split(ofType ? name[isStatic.Length..] : name).Select(Regex.Escape))}$", RegexOptions.CultureInvariant);
            foreach (var declared in Declared(compilation.Assembly.GlobalNamespace).Where(declared => declared is ITypeSymbol == ofType && pattern.IsMatch(declared.ToDisplayString())))
            {
                yield return (ofType ? isStatic : string.Empty) + declared.ToDisplayString();
            }
        }
    }

    /// <summary>The files not to read, each with the first name that is in doubt.</summary>
    public static IReadOnlyDictionary<string, OldUse> Unread(SourceSet sources, IReadOnlyList<SourceFile> files, Func<IEnumerable<string>, IEnumerable<SyntaxTree>, SourceSet> compile)
    {
        Dictionary<string, OldUse> unread = new(StringComparer.Ordinal);
        foreach (var tree in sources.Trees.Where(tree => !sources.IsWrittenByFabric(tree)))
        {
            if (ConditionalUsing(tree.GetCompilationUnitRoot()) is { } directive)
            {
                var line = directive.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                unread.Add(tree.FilePath, new OldUse(tree.FilePath, line, "a compilation symbol decides here which usings the file has, so it stays as it is."));
            }
            else if (SwitchedOff.Unreadable(tree) is { } unreadable)
            {
                unread.Add(tree.FilePath, unreadable);
            }
        }

        var read = sources.ReadGlobalUsings;
        var scopes = files.Where(file => file is { CertainUsings: not null, WrittenByFabric: false } && !unread.ContainsKey(file.Path))
            .Select(file => (file.Path, Usings: file.CertainUsings!.Where(read.Contains).ToArray()))
            .Where(file => file.Usings.Length < read.Count)
            .GroupBy(file => string.Join('\n', file.Usings), StringComparer.Ordinal)
            .OrderBy(scope => scope.Key, StringComparer.Ordinal)
            .ToArray();
        if (scopes.Length == 0)
        {
            return unread;
        }

        SyntaxTree[] trees = [.. sources.Trees.Select(WithoutGlobalUsings)];
        foreach (var scope in scopes)
        {
            var alone = compile(scope.First().Usings, trees);
            foreach (var (path, _) in scope)
            {
                if (SourceSet.Guarded(path, () => InDoubt(sources, alone, path)) is { } doubt)
                {
                    unread.Add(path, doubt);
                }
            }
        }

        return unread;
    }

    private static OldUse? InDoubt(SourceSet sources, SourceSet alone, string path) =>
        Bindings.FirstDifference(sources, alone, path) is { } token
            ? new OldUse(path, token.GetLocation().GetLineSpan().StartLinePosition.Line + 1, $"`{token.Text}` means something else, or may, with the global usings of the file's own project, so the file stays as it is.")
            : null;

    /// <summary>Whether the file has something of the old API, by its names alone.</summary>
    public static bool MayUseOldApi(SyntaxTree tree) => tree.GetRoot().DescendantTokens().Any(token => OldNames.Contains(token.ValueText));

    private static IEnumerable<INamespaceOrTypeSymbol> Declared(INamespaceSymbol space) =>
        space.GetMembers().SelectMany(member => member is INamespaceSymbol inner ? Declared(inner).Prepend(inner) : [member]);

    /// <summary>The same code at the same places, without its global usings, which are those of its own project only.</summary>
    private static SyntaxTree WithoutGlobalUsings(SyntaxTree tree)
    {
        var global = tree.GetCompilationUnitRoot().Usings.Where(directive => directive.GlobalKeyword.IsKind(SyntaxKind.GlobalKeyword)).ToArray();
        if (global.Length == 0)
        {
            return tree;
        }

        var text = tree.ToString().ToCharArray();
        foreach (var directive in global)
        {
            text.AsSpan(directive.SpanStart, directive.Span.Length).Fill(' ');
        }

        return SourceSet.Parse(new string(text), tree.FilePath);
    }

    /// <summary>The <c>#if</c> that decides on a using of the file, switched on or off.</summary>
    private static SyntaxTrivia? ConditionalUsing(CompilationUnitSyntax root)
    {
        if (!root.ContainsDirectives)
        {
            return null;
        }

        var last = root.DescendantNodes(node => node is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax).OfType<UsingDirectiveSyntax>().LastOrDefault();
        var trivia = root.DescendantTrivia().ToArray();
        var off = trivia.FirstOrDefault(part => part.IsKind(SyntaxKind.DisabledTextTrivia) && UsesNamespace().IsMatch(part.ToFullString()));
        var before = trivia.FirstOrDefault(part => part.IsKind(SyntaxKind.IfDirectiveTrivia) && last is not null && part.SpanStart < last.SpanStart);
        return before != default ? before : off != default ? off : null;
    }

    [GeneratedRegex(@"^\s*(global\s+)?using\s+[^(]*;", RegexOptions.Multiline)]
    private static partial Regex UsesNamespace();

    [GeneratedRegex(@"[$@%]\((?:[^()]|\((?:[^()]|\([^()]*\))*\))*\)")]
    private static partial Regex Property();
}
