using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Fabric.Core.Codemod;

/// <summary>
/// Where a value whose type holds an option, a <c>List&lt;Option&lt;int&gt;&gt;</c>, goes on as a type that no longer names
/// it: an <c>object</c>, a <c>dynamic</c>, an <c>IList</c>. What reads it there meets the option as it is at run time, which
/// no signature shows, so the option must stay one.
/// </summary>
internal sealed class Escapes(KernelTypes kernel, SemanticModel model)
{
    /// <summary>What the options hold that go on under a type that does not name them.</summary>
    public IEnumerable<ITypeSymbol> From(SyntaxNode node) => node switch
    {
        ExpressionSyntax expression => OfExpression(expression),
        ForEachStatementSyntax loop when model.GetForEachStatementInfo(loop).ElementType is { } element => Lost(element, (model.GetDeclaredSymbol(loop) as ILocalSymbol)?.Type),
        ForEachVariableStatementSyntax loop when model.GetForEachStatementInfo(loop).ElementType is { } element => Lost(Taken(model.GetDeconstructionInfo(loop), element), [model.GetTypeInfo(loop.Variable).Type]),
        _ => [],
    };

    private IEnumerable<ITypeSymbol> OfExpression(ExpressionSyntax expression)
    {
        var info = model.GetTypeInfo(expression);
        if (info.Type is not { } type)
        {
            return OfMethod(expression, info.ConvertedType);
        }

        if (expression is AssignmentExpressionSyntax { Left: TupleExpressionSyntax or DeclarationExpressionSyntax } taken && model.GetTypeInfo(taken.Right).Type is { } right)
        {
            return Lost(Taken(model.GetDeconstructionInfo(taken), right), [model.GetTypeInfo(taken.Left).Type]);
        }

        return kernel.OptionsIn(type).Count > 0 ? OfValue(expression, type, info.ConvertedType) : [];
    }

    private IEnumerable<ITypeSymbol> OfValue(ExpressionSyntax expression, ITypeSymbol type, ITypeSymbol? converted)
    {
        var lost = IsComparedWithNull(expression) ? [] : Lost(type, converted);
        return expression.Parent switch
        {
            CastExpressionSyntax cast => lost.Concat(Lost(type, model.GetTypeInfo(cast.Type).Type)),
            BinaryExpressionSyntax { RawKind: (int)SyntaxKind.AsExpression } cast => lost.Concat(Lost(type, model.GetTypeInfo(cast.Right).Type)),
            BinaryExpressionSyntax { RawKind: (int)SyntaxKind.IsExpression } or InterpolationSyntax => kernel.OptionsIn(type),
            IsPatternExpressionSyntax test => lost.Concat(OfPatterns(type, [test.Pattern])),
            SwitchExpressionSyntax choice when choice.GoverningExpression == expression => lost.Concat(OfPatterns(type, choice.Arms.Select(arm => arm.Pattern))),
            SwitchStatementSyntax choice => lost.Concat(OfPatterns(type, choice.DescendantNodes().OfType<CasePatternSwitchLabelSyntax>().Where(label => label.Parent?.Parent == choice).Select(label => label.Pattern))),
            ExpressionElementSyntax { Parent: CollectionExpressionSyntax all } => lost.Concat(Lost(type, model.GetTypeInfo(all).ConvertedType)),
            SpreadElementSyntax { Parent: CollectionExpressionSyntax all } => lost.Concat(Lost(type, model.GetTypeInfo(all).ConvertedType)),
            MemberAccessExpressionSyntax access when access.Expression == expression => lost.Concat(OfMember(type, access.Name)),
            ConditionalAccessExpressionSyntax access when access.Expression == expression => lost.Concat(access.WhenNotNull.DescendantNodesAndSelf().OfType<MemberBindingExpressionSyntax>().Take(1).SelectMany(binding => OfMember(type, binding.Name))),
            _ => lost,
        };
    }

    /// <summary>What a value is asked for as an <c>object</c>, or as what an extension method takes it for.</summary>
    private IEnumerable<ITypeSymbol> OfMember(ITypeSymbol type, SimpleNameSyntax name) => model.GetSymbolInfo(name).Symbol switch
    {
        IMethodSymbol { Name: "GetType" or "ToString" or "Equals" or "GetHashCode" } => kernel.OptionsIn(type),
        IMethodSymbol { ReducedFrom: not null } method => Lost(type, method.GetConstructedReducedFrom()?.Parameters[0].Type),
        { ContainingType: { IsExtension: true, ExtensionParameter: { } receiver } } => Lost(type, receiver.Type),
        _ => [],
    };

    /// <summary>A method as a delegate: each of the two may name an option the other does not.</summary>
    private IEnumerable<ITypeSymbol> OfMethod(ExpressionSyntax expression, ITypeSymbol? converted)
    {
        if (converted is not INamedTypeSymbol { DelegateInvokeMethod: { } called } || model.GetSymbolInfo(expression).Symbol is not IMethodSymbol method)
        {
            return converted is null || expression is AnonymousFunctionExpressionSyntax || model.GetSymbolInfo(expression).Symbol is not IMethodSymbol unread ? [] : Signature(unread).SelectMany(kernel.OptionsIn);
        }

        return Signature(method).Zip(Signature(called)).SelectMany(pair => Lost(pair.First, pair.Second).Concat(Lost(pair.Second, pair.First)));
    }

    private static IEnumerable<ITypeSymbol> Signature(IMethodSymbol method) => method.Parameters.Select(parameter => parameter.Type).Prepend(method.ReturnType);

    /// <summary>The value tested for a type that does not name its options.</summary>
    private IEnumerable<ITypeSymbol> OfPatterns(ITypeSymbol type, IEnumerable<PatternSyntax> patterns) =>
        patterns.SelectMany(pattern => pattern.DescendantNodesAndSelf(node => node is not SubpatternSyntax).Select(node => node switch
        {
            DeclarationPatternSyntax declared => declared.Type,
            TypePatternSyntax named => named.Type,
            RecursivePatternSyntax { Type: { } named } => named,
            ConstantPatternSyntax constant when model.GetSymbolInfo(constant.Expression).Symbol is ITypeSymbol => constant.Expression,
            _ => null,
        })).OfType<ExpressionSyntax>().SelectMany(named => Lost(type, model.GetTypeInfo(named).Type));

    /// <summary>What a deconstruction takes apart: the parts a <c>Deconstruct</c> gives, or the elements of the tuple.</summary>
    private static List<ITypeSymbol> Taken(DeconstructionInfo info, ITypeSymbol type)
    {
        if (info.Method is null)
        {
            return [type];
        }

        var parts = info.Method.Parameters.Where(parameter => parameter.RefKind == RefKind.Out).Select(parameter => parameter.Type).ToList();
        return [.. parts.SelectMany((part, index) => index < info.Nested.Length ? Taken(info.Nested[index], part) : [part])];
    }

    /// <summary>Comparing with null reads nothing of the value, though the compiler makes an <c>object</c> of it for that.</summary>
    private static bool IsComparedWithNull(ExpressionSyntax expression) =>
        expression.Parent is BinaryExpressionSyntax { RawKind: (int)SyntaxKind.EqualsExpression or (int)SyntaxKind.NotEqualsExpression } comparison &&
        (comparison.Left == expression ? comparison.Right : comparison.Left).IsKind(SyntaxKind.NullLiteralExpression);

    private IEnumerable<ITypeSymbol> Lost(ITypeSymbol from, ITypeSymbol? to) => Lost([from], [to]);

    /// <summary>The options one type names more often than the other: each place in it is one that may go on unnamed.</summary>
    private IEnumerable<ITypeSymbol> Lost(IEnumerable<ITypeSymbol> from, IEnumerable<ITypeSymbol?> to)
    {
        var named = to.SelectMany(kernel.OptionsIn).ToList();
        foreach (var held in from.SelectMany(kernel.OptionsIn))
        {
            var index = named.FindIndex(other => SymbolEqualityComparer.Default.Equals(other, held));
            if (index < 0)
            {
                yield return held;
            }
            else
            {
                named.RemoveAt(index);
            }
        }
    }
}
