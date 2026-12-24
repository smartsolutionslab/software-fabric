using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Fabric.Core.Codemod;

/// <summary>
/// The options that come into a file that stays as it is, named there or not: by the type of an expression, by what it is
/// converted to, or by the signature of whatever it calls or reads. Rewritten, they would be something else in it.
/// </summary>
internal sealed class Consumption(KernelTypes kernel, SemanticModel model)
{
    /// <summary>What the options hold that a piece of the file takes part in.</summary>
    public IEnumerable<ITypeSymbol> Of(SyntaxNode node) => (node switch
    {
        ExpressionSyntax expression => OfExpression(expression),
        CommonForEachStatementSyntax loop => OfLoop(loop),
        _ => [],
    }).SelectMany(kernel.OptionsIn);

    /// <summary>
    /// Whether the piece asks something of a type the compiler does not know for what may be the project's:
    /// <paramref name="name"/> is the member it names, or nothing where it reads one without a name.
    /// </summary>
    public bool IsUndecided(SyntaxNode node, out string? name)
    {
        name = null;
        switch (node)
        {
            case SimpleNameSyntax { Parent: MemberAccessExpressionSyntax or MemberBindingExpressionSyntax } member when Member(member) == member && Syntax.IsUnknown(model, member):
                name = member.Identifier.ValueText;
                return true;
            case ElementAccessExpressionSyntax read:
                return IsUnknown(read.Expression);
            case CommonForEachStatementSyntax loop:
                return IsUnknown(loop.Expression);
            case AssignmentExpressionSyntax { Left: TupleExpressionSyntax or DeclarationExpressionSyntax } taken:
                return IsUnknown(taken.Right);
            default:
                return false;
        }
    }

    private static SimpleNameSyntax? Member(SimpleNameSyntax name) => name.Parent switch
    {
        MemberAccessExpressionSyntax access => access.Name,
        MemberBindingExpressionSyntax binding => binding.Name,
        _ => null,
    };

    private bool IsUnknown(ExpressionSyntax expression) => KnownTypes.Of(model, expression) is null;

    private IEnumerable<ITypeSymbol?> OfExpression(ExpressionSyntax expression)
    {
        var info = model.GetTypeInfo(expression);
        var found = model.GetSymbolInfo(expression);
        var parts = expression is AssignmentExpressionSyntax { Left: TupleExpressionSyntax or DeclarationExpressionSyntax } taken ? Signatures(model.GetDeconstructionInfo(taken)) : [];
        return
        [
            info.Type, info.ConvertedType, KnownTypes.Of(model, expression),
            .. Signature(model.GetConversion(expression).MethodSymbol),
            .. found.CandidateSymbols.Append(found.Symbol).SelectMany(Signature),
            .. parts,
        ];
    }

    private IEnumerable<ITypeSymbol?> OfLoop(CommonForEachStatementSyntax loop)
    {
        var info = model.GetForEachStatementInfo(loop);
        var parts = loop is ForEachVariableStatementSyntax taken ? Signatures(model.GetDeconstructionInfo(taken)) : [];
        return [info.ElementType, .. Signature(info.GetEnumeratorMethod), .. Signature(info.CurrentProperty), .. Signature(info.ElementConversion.MethodSymbol), .. parts];
    }

    private static IEnumerable<ITypeSymbol?> Signatures(DeconstructionInfo info) =>
        Signature(info.Method).Concat(info.Nested.SelectMany(Signatures));

    /// <summary>The types of a declaration, as it is used and as it is written, where a type parameter may stand for one.</summary>
    private static IEnumerable<ITypeSymbol?> Signature(ISymbol? symbol)
    {
        if (symbol is null)
        {
            return [];
        }

        var used = Types(symbol);
        return SymbolEqualityComparer.Default.Equals(symbol, symbol.OriginalDefinition) ? used : used.Concat(Types(symbol.OriginalDefinition));
    }

    private static IEnumerable<ITypeSymbol?> Types(ISymbol symbol) => symbol switch
    {
        ITypeSymbol type => [type],
        IMethodSymbol method => [method.ReturnType, .. method.Parameters.Select(parameter => parameter.Type)],
        IPropertySymbol property => [property.Type, .. property.Parameters.Select(parameter => parameter.Type)],
        IFieldSymbol field => [field.Type],
        IEventSymbol raised => [raised.Type],
        _ => [],
    };
}
