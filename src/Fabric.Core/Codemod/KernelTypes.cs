using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Fabric.Core.Codemod;

/// <summary>The Kernel's results and option, as the sources declare them.</summary>
internal sealed class KernelTypes(CSharpCompilation compilation, string kernel)
{
    private const string Http = "Microsoft.AspNetCore.Http";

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

    public bool IsApiError(ITypeSymbol type) => apiError is not null && SymbolEqualityComparer.Default.Equals(type, apiError);

    public bool IsOrDerivesFromApiError(SourceSet sources, ITypeSymbol type) => apiError is not null && type.TypeKind != TypeKind.Error && sources.IsOne(type, apiError);

    /// <summary>Whether a value of the type may be an error too, so that a result would not tell the two apart.</summary>
    public bool CouldBeApiError(SourceSet sources, ITypeSymbol type) =>
        apiError is null || (type is not ITypeParameterSymbol && (sources.IsOne(type, apiError) || sources.IsOne(apiError, type)));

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
        method is { Name: "Success" or "Failure", IsStatic: true, Parameters.Length: 1, OriginalDefinition.ReturnType: ITypeParameterSymbol } && IsOf(method, "ResultTransition");

    /// <summary>Whether the call is a result type's own factory, <c>Result&lt;T, TError&gt;.Success(x)</c> or <c>Failure(x)</c>.</summary>
    public bool IsResultFactory(IMethodSymbol? method) =>
        method is { Name: "Success" or "Failure", IsStatic: true, Parameters.Length: 1 } && ResultOf(method.ContainingType) is not null;

    /// <summary>Whether a member is the old API's on a result, the type's own or the transition's.</summary>
    public bool IsOldMemberOfResult(ISymbol member) => ResultOf(member.ContainingType) is not null || IsOf(member, "ResultTransition");

    /// <summary>
    /// Whether a member of this name, bound to <paramref name="symbol"/>, is the old API's on a <c>T?</c>. Where the type
    /// has a package's type above it, that one may bring a member of the name, which would then be meant.
    /// </summary>
    public bool IsOldMemberOfReference(ITypeSymbol? type, ISymbol? symbol) =>
        type is { IsReferenceType: true } && symbol is not null && IsOf(symbol, "AbsenceTransition") && !HasUnknownBase(type);

    /// <summary>Whether <c>HasValue</c> or <c>Value</c> of an option became that of the <c>T?</c> it was rewritten to.</summary>
    public bool IsSuccessorOfOptionMember(ISymbol? before, ISymbol? now) =>
        before is { Name: "HasValue" or "Value", ContainingType: { } type } && now?.Name == before.Name &&
        option is not null && type.OriginalDefinition.ToDisplayString() == option.ToDisplayString() &&
        (IsOf(now, "AbsenceTransition") || now.ContainingType?.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T);

    /// <summary>
    /// Whether a member of <c>Result&lt;T, ApiError&gt;</c> became the one of the same name that <c>Result&lt;T&gt;</c> has
    /// for the same purpose.
    /// </summary>
    public bool IsSuccessorOfResultMember(ISymbol? before, ISymbol? now)
    {
        if (before is null || now is null || before.Name != now.Name)
        {
            return false;
        }

        var isOld = resultOfError is not null && before.ContainingType?.OriginalDefinition.ToDisplayString() == resultOfError.ToDisplayString();
        return (isOld || IsOf(before, "ResultTransition")) && IsOf(now, "ResultTransition");
    }

    /// <summary>Whether two members are the HTTP answer of the same name, the transition's and the lasting one; the same only as fabric wrote them.</summary>
    public static bool IsSuccessorOfHttpAnswer(ISymbol? before, ISymbol? now) =>
        before is not null && now?.Name == before.Name && IsIn(before, "ResultTransitionHttpExtensions", Http) && IsIn(now, "ResultHttpExtensions", Http);

    /// <summary>Whether a type above this one is not among the sources, so that what it brings is not known.</summary>
    public static bool HasUnknownBase(ITypeSymbol type)
    {
        if (type is ITypeParameterSymbol parameter)
        {
            return parameter.ConstraintTypes.Any(HasUnknownBase);
        }

        for (var above = type; above is not null; above = above.BaseType)
        {
            if (above.TypeKind == TypeKind.Error)
            {
                return true;
            }
        }

        return type.TypeKind == TypeKind.Interface && type.AllInterfaces.Any(contract => contract.TypeKind == TypeKind.Error);
    }

    private bool IsOf(ISymbol symbol, string type) => IsIn(symbol, type, kernel);

    private static bool IsIn(ISymbol symbol, string type, string space)
    {
        var declaring = symbol.ContainingType;
        while (declaring?.ContainingType is { } outer)
        {
            declaring = outer;
        }

        return declaring?.Name == type && declaring.ContainingNamespace.ToDisplayString() == space;
    }
}
