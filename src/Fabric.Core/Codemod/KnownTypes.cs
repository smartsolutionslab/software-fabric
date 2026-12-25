using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Fabric.Core.Codemod;

/// <summary>
/// The type of an expression, also where the compiler gives it none since something of a package stands in it: an
/// <c>await</c> of a call whose arguments are not all read, or a local that starts as one.
/// </summary>
internal static class KnownTypes
{
    public static ITypeSymbol? Of(SemanticModel model, ExpressionSyntax expression)
    {
        while (true)
        {
            if (model.GetTypeInfo(expression).Type is { TypeKind: not TypeKind.Error } type)
            {
                return type;
            }

            switch (expression)
            {
                case ParenthesizedExpressionSyntax inner:
                    expression = inner.Expression;
                    break;
                case AwaitExpressionSyntax awaited:
                    return Of(model, awaited.Expression) is INamedTypeSymbol { Name: "Task" or "ValueTask", TypeArguments: [var result] } task &&
                        task.ContainingNamespace.ToDisplayString() == "System.Threading.Tasks" ? result : null;
                case InvocationExpressionSyntax call:
                    return model.GetMemberGroup(call.Expression) is [IMethodSymbol { IsGenericMethod: false } only] && !KernelTypes.HasUnknownBase(only.ContainingType) ? only.ReturnType : null;
                case IdentifierNameSyntax name when model.GetSymbolInfo(name).Symbol is ILocalSymbol { DeclaringSyntaxReferences: [var declared] } &&
                    declared.GetSyntax() is VariableDeclaratorSyntax { Initializer.Value: { } start } variable && !start.Span.Contains(name.Span) && variable.Parent is VariableDeclarationSyntax { Type.IsVar: true }:
                    expression = start;
                    break;
                default:
                    return null;
            }
        }
    }

    /// <summary>Whether the compiler has no type for the expression, although one may be known.</summary>
    public static bool IsHidden(SemanticModel model, ExpressionSyntax expression) => model.GetTypeInfo(expression).Type is { TypeKind: TypeKind.Error };
}
