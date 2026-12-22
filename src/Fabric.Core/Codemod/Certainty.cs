using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Fabric.Core.Codemod;

/// <summary>Whether what a guard matched is still what the code behind it reads: a rewrite that names the value reads it once.</summary>
internal static class Certainty
{
    /// <summary>Why a local or parameter may hold something else by the time it is read again, or nothing if it cannot.</summary>
    public static string? WhyItMayChange(SemanticModel model, IfStatementSyntax guard, ISymbol symbol, bool readOnlyInGuard)
    {
        if (symbol is IParameterSymbol { RefKind: not RefKind.None } or ILocalSymbol { RefKind: not RefKind.None } ||
            symbol.DeclaringSyntaxReferences.Any(declared => declared.GetSyntax() is ParameterSyntax { Parent.Parent: TypeDeclarationSyntax }))
        {
            return $"`{symbol.Name}` may change elsewhere, so what was matched may not be what is read.";
        }

        var member = Syntax.MemberOf(guard);
        if (Syntax.DependsOnSymbols(member))
        {
            return $"code switched off by a compilation symbol in the same member may assign `{symbol.Name}`.";
        }

        var assigned = member.DescendantNodes().OfType<IdentifierNameSyntax>().Any(name =>
            name.Identifier.ValueText == symbol.Name && IsWritten(model, name, out var isAliased) &&
            (!readOnlyInGuard || isAliased || guard.Span.Contains(name.Span) || IsInFunction(name, member)) &&
            SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(name).Symbol, symbol));
        return assigned ? $"`{symbol.Name}` is assigned again, so what was matched may not be what is read." : null;
    }

    /// <summary>
    /// Why one copy of the value may not stand for every read of it, or nothing if it may: each read of a struct gives a new
    /// copy, which a member that is not <c>readonly</c> may change.
    /// </summary>
    public static string? WhyItsReadsDiffer(SemanticModel model, ITypeSymbol? type, MemberAccessExpressionSyntax[] reads) =>
        type is { IsValueType: true, IsReadOnly: false } && reads.Any(read => read.Parent is MemberAccessExpressionSyntax access && access.Expression == read && !IsReadOnly(model.GetSymbolInfo(access).Symbol))
            ? $"a {type.Name} changes itself in what is called on it, so one copy may not stand for every read."
            : null;

    private static bool IsReadOnly(ISymbol? member) => member switch
    {
        IFieldSymbol => true,
        IPropertySymbol property => property.GetMethod is null or { IsReadOnly: true },
        IMethodSymbol method => method.IsReadOnly || method.IsExtensionMethod || method.ContainingType.SpecialType is SpecialType.System_Object or SpecialType.System_ValueType,
        _ => false,
    };

    private static bool IsInFunction(SyntaxNode node, SyntaxNode member) =>
        node.Ancestors().TakeWhile(ancestor => ancestor != member).Any(ancestor => ancestor is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax);

    private static bool IsWritten(SemanticModel model, SyntaxNode name, out bool isAliased)
    {
        SyntaxNode written = name;
        while (written.Parent is ParenthesizedExpressionSyntax or PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.SuppressNullableWarningExpression } or ArgumentSyntax { Parent: TupleExpressionSyntax })
        {
            written = written.Parent is ArgumentSyntax element ? element.Parent! : written.Parent;
        }

        isAliased = written.Parent is RefExpressionSyntax or PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.AddressOfExpression };
        return isAliased || written.Parent switch
        {
            AssignmentExpressionSyntax assignment => assignment.Left == written,
            ArgumentSyntax argument => !argument.RefKindKeyword.IsKind(SyntaxKind.None),
            PrefixUnaryExpressionSyntax unary => unary.Kind() is SyntaxKind.PreIncrementExpression or SyntaxKind.PreDecrementExpression,
            PostfixUnaryExpressionSyntax unary => unary.Kind() is SyntaxKind.PostIncrementExpression or SyntaxKind.PostDecrementExpression,
            MemberAccessExpressionSyntax access => access.Expression == written && TakesByReference(model.GetSymbolInfo(access).Symbol),
            _ => false,
        };
    }

    /// <summary>Whether an extension member may assign what it is called on.</summary>
    private static bool TakesByReference(ISymbol? member) =>
        member is IMethodSymbol { ReducedFrom.Parameters: [{ RefKind: RefKind.Ref }, ..] } or { ContainingType.ExtensionParameter.RefKind: RefKind.Ref };
}
