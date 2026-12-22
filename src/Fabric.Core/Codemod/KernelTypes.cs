using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Fabric.Core.Codemod;

/// <summary>The Kernel's results and option, as the sources declare them.</summary>
internal sealed class KernelTypes(CSharpCompilation compilation, string kernel)
{
    private readonly INamedTypeSymbol? apiError = compilation.GetTypeByMetadataName($"{kernel}.ApiError");

    private readonly INamedTypeSymbol? result = compilation.GetTypeByMetadataName($"{kernel}.Result`1");

    private readonly INamedTypeSymbol? resultOfError = compilation.GetTypeByMetadataName($"{kernel}.Result`2");

    private readonly INamedTypeSymbol? option = compilation.GetTypeByMetadataName($"{kernel}.Option`1");

    public string Namespace => kernel;

    /// <summary>The value and error types of a result, or nothing for any other type.</summary>
    public (ITypeSymbol Value, ITypeSymbol Error)? ResultOf(ITypeSymbol? type)
    {
        if (type is not INamedTypeSymbol named)
        {
            return null;
        }

        if (result is not null && apiError is not null && SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, result))
        {
            return (named.TypeArguments[0], apiError);
        }

        return resultOfError is not null && SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, resultOfError)
            ? (named.TypeArguments[0], named.TypeArguments[1])
            : null;
    }

    /// <summary>The type an <c>Option&lt;T&gt;</c> holds, or nothing for any other type.</summary>
    public ITypeSymbol? OptionOf(ITypeSymbol? type) =>
        option is not null && type is INamedTypeSymbol named && SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, option)
            ? named.TypeArguments[0]
            : null;

    /// <summary>
    /// Whether the call is the old <c>Success(x)</c> or <c>Failure(x)</c>, which gives back what it is given so that the
    /// caller's result type converts it.
    /// </summary>
    public bool IsOutcome(IMethodSymbol? method) =>
        method is { Name: "Success" or "Failure", IsStatic: true, Parameters.Length: 1, OriginalDefinition.ReturnType: ITypeParameterSymbol } && IsIn(method);

    /// <summary>Whether the call is a result type's own factory, <c>Result&lt;T, TError&gt;.Success(x)</c> or <c>Failure(x)</c>.</summary>
    public bool IsResultFactory(IMethodSymbol? method) =>
        method is { Name: "Success" or "Failure", IsStatic: true, Parameters.Length: 1 } && ResultOf(method.ContainingType) is not null;

    /// <summary>Whether a member of this name, bound to <paramref name="symbol"/> or to nothing, is the old API's on a <c>T?</c>.</summary>
    public bool IsOldMemberOfReference(ITypeSymbol? type, ISymbol? symbol) =>
        type is { IsReferenceType: true, TypeKind: not TypeKind.Error } && (symbol is null || IsIn(symbol));

    private bool IsIn(ISymbol symbol) => symbol.ContainingNamespace?.ToDisplayString() == kernel;
}
