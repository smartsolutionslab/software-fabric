using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Fabric.Core.Codemod;

/// <summary>
/// What every name, constructor call, indexer and operator of the sources means. A rewrite may change the type of what is
/// passed around, and another overload or an inherited member then takes the place of the one meant, without any compiler
/// error; so what is not rewritten itself must mean the same after a rewrite as before.
/// </summary>
internal sealed class Bindings(SourceSet sources)
{
    private readonly Lazy<IReadOnlyList<(string Path, SyntaxToken Token, ISymbol? Symbol)>> all = new(() => Read(sources));

    /// <summary>The first name the units' edits leave as it is but give another meaning, as the rewritten sources hold it.</summary>
    public OldUse? FirstChanged(IReadOnlyList<RewriteUnit> units, SourceSet after)
    {
        var moves = units.SelectMany(unit => unit.Edits).ToLookup(edit => edit.Path, edit => edit.Change, StringComparer.Ordinal);
        Dictionary<string, (SyntaxNode Root, SemanticModel Model)> rewritten = new(StringComparer.Ordinal);
        foreach (var tree in after.Trees)
        {
            rewritten.Add(tree.FilePath, (tree.GetRoot(), after.Model(tree)));
        }

        foreach (var (path, token, symbol) in all.Value)
        {
            if (moves[path].Any(edit => edit.Span.OverlapsWith(token.Span)))
            {
                continue;
            }

            var (root, model) = rewritten[path];
            var place = Moves.Start(token.SpanStart, moves[path]);
            var found = root.FindToken(place);
            var now = found.SpanStart == place && Bound(found) is { } node ? Meant(model, node) : null;
            if (Identity(symbol, moves) != Identity(now, null) && !after.Kernel.IsSuccessorOfOptionMember(symbol, now) && !after.Kernel.IsSuccessorOfResultMember(symbol, now) && !IsHttpAnswer(after, symbol, now))
            {
                var line = token.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                return new OldUse(path, line, $"`{token.Text}` would mean another member");
            }
        }

        return null;
    }

    private bool IsHttpAnswer(SourceSet after, ISymbol? before, ISymbol? now) =>
        KernelTypes.IsSuccessorOfHttpAnswer(before, now) && IsFromFabric(sources, before!) && IsFromFabric(after, now!);

    private static bool IsFromFabric(SourceSet sources, ISymbol symbol) =>
        symbol.DeclaringSyntaxReferences is [var declared, ..] && sources.IsWrittenByFabric(declared.SyntaxTree);

    /// <summary>The first name of a file that means one thing in some sources and another in others with the same code.</summary>
    public static SyntaxToken? FirstDifference(SourceSet sources, SourceSet others, string path)
    {
        var (tree, other) = (sources.Trees.Single(tree => tree.FilePath == path), others.Trees.Single(tree => tree.FilePath == path));
        var (model, otherModel) = (sources.Model(tree), others.Model(other));
        var otherRoot = other.GetRoot();
        foreach (var token in tree.GetCompilationUnitRoot().DescendantTokens(node => node is not UsingDirectiveSyntax))
        {
            if (Bound(token) is { } node && Bound(otherRoot.FindToken(token.SpanStart)) is { } same && Identity(Meant(model, node), null) != Identity(Meant(otherModel, same), null))
            {
                return token;
            }
        }

        return null;
    }

    private static List<(string Path, SyntaxToken Token, ISymbol? Symbol)> Read(SourceSet sources)
    {
        List<(string Path, SyntaxToken Token, ISymbol? Symbol)> read = [];
        foreach (var tree in sources.Trees)
        {
            var model = sources.Model(tree);
            foreach (var token in tree.GetRoot().DescendantTokens())
            {
                if (Bound(token) is { } node)
                {
                    read.Add((tree.FilePath, token, Meant(model, node)));
                }
            }
        }

        return read;
    }

    /// <summary>
    /// What a node means, also where an argument is not read and only one member could be meant; a rewrite may make such an
    /// argument readable.
    /// </summary>
    private static ISymbol? Meant(SemanticModel model, SyntaxNode node)
    {
        var info = model.GetSymbolInfo(node);
        return info.Symbol ?? (info.CandidateSymbols is [var only] && (only.ContainingType is not { } type || !KernelTypes.HasUnknownBase(type)) ? only : null);
    }

    /// <summary>The node whose symbol the token stands for, if any. <c>var</c> stands for whatever type there is.</summary>
    private static SyntaxNode? Bound(SyntaxToken token) => token.Parent switch
    {
        SimpleNameSyntax name when name.Identifier == token => name.IsVar ? null : name,
        BaseObjectCreationExpressionSyntax made when made.NewKeyword == token => made,
        ConstructorInitializerSyntax initializer when initializer.ThisOrBaseKeyword == token => initializer,
        BracketedArgumentListSyntax { Parent: ElementAccessExpressionSyntax access } brackets when brackets.OpenBracketToken == token => access,
        BinaryExpressionSyntax binary when binary.OperatorToken == token => binary,
        AssignmentExpressionSyntax assignment when assignment.OperatorToken == token => assignment,
        PrefixUnaryExpressionSyntax unary when unary.OperatorToken == token => unary,
        PostfixUnaryExpressionSyntax unary when unary.OperatorToken == token => unary,
        _ => null,
    };

    /// <summary>The declaration a symbol comes from: its place, moved by the edits, or its name in the runtime.</summary>
    private static string? Identity(ISymbol? symbol, ILookup<string, Microsoft.CodeAnalysis.Text.TextChange>? moves)
    {
        if (symbol is null)
        {
            return null;
        }

        var declared = ((symbol as IMethodSymbol)?.ReducedFrom ?? symbol).OriginalDefinition;
        if (declared is not INamespaceSymbol && declared.Locations.FirstOrDefault(location => location.IsInSource) is { SourceTree: { } tree } location)
        {
            var start = location.SourceSpan.Start;
            return $"{declared.Kind} {declared.Name} {tree.FilePath} {(moves is null ? start : Moves.Start(start, moves[tree.FilePath]))}";
        }

        // An operator of the language has the types it works on in its name; those of a value held by an option change.
        return declared is IMethodSymbol { MethodKind: MethodKind.BuiltinOperator } or IDiscardSymbol
            ? $"{declared.Kind} {declared.Name}"
            : declared.GetDocumentationCommentId() ?? $"{declared.Kind} {declared.Name}";
    }
}
