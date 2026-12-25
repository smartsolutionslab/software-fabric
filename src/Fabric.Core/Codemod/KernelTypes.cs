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

    /// <summary>How often one declaration of the sources may be met inside itself before its bases count as going on without end.</summary>
    private const int Nested = 8;

    private readonly Dictionary<ITypeSymbol, IReadOnlyList<ITypeSymbol>> optionsIn = new(SymbolEqualityComparer.Default);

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

    /// <summary>What the options hold that a type is, or is made of: its arguments, and those of the bases a type of the sources has.</summary>
    public IReadOnlyList<ITypeSymbol> OptionsIn(ITypeSymbol? type)
    {
        if (type is null)
        {
            return [];
        }

        if (!optionsIn.TryGetValue(type, out var options))
        {
            optionsIn[type] = options = MayHoldOption(type) ? [.. OptionsIn(type, new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default))] : [];
        }

        return options;
    }

    /// <summary>
    /// Whether an option is among the declarations a type is made of. Those are few, where the types made of them may go on
    /// without end, as in <c>Node&lt;T&gt; : List&lt;Node&lt;T[]&gt;&gt;</c>.
    /// </summary>
    private bool MayHoldOption(ITypeSymbol type)
    {
        HashSet<ITypeSymbol> read = new(SymbolEqualityComparer.Default);
        Stack<ITypeSymbol?> parts = new([type]);
        while (parts.TryPop(out var part))
        {
            if (OptionOf(part) is not null)
            {
                return true;
            }

            foreach (var next in part is not null && read.Add(part) ? MadeOf(part).Concat(Inherited(part.OriginalDefinition)) : [])
            {
                parts.Push(next);
            }
        }

        return false;
    }

    /// <summary>A type may hold itself through a base, as in <c>Node : List&lt;Option&lt;Node&gt;&gt;</c>, so one that is being read holds nothing more.</summary>
    private List<ITypeSymbol> OptionsIn(ITypeSymbol? type, HashSet<ITypeSymbol> reading)
    {
        if (type is null || !reading.Add(type))
        {
            return [];
        }

        if (IsInSource(type) && reading.Count(outer => SymbolEqualityComparer.Default.Equals(outer.OriginalDefinition, type.OriginalDefinition)) > Nested)
        {
            throw new InvalidOperationException($"the bases of `{type.OriginalDefinition.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)}` never end, so the options in it are not known");
        }

        IEnumerable<ITypeSymbol> All(IEnumerable<ITypeSymbol?> types) => types.SelectMany(one => OptionsIn(one, reading));
        List<ITypeSymbol> options = OptionOf(type) is { } held ? [held, .. OptionsIn(held, reading)] : [.. All(MadeOf(type))];
        var inherited = All(Inherited(type)).Where(option => !options.Contains(option, SymbolEqualityComparer.Default));
        options.AddRange(inherited.ToHashSet<ITypeSymbol>(SymbolEqualityComparer.Default));

        reading.Remove(type);
        return options;
    }

    /// <summary>The types that are written in a type: its elements, arguments, constraints or properties.</summary>
    private static IEnumerable<ITypeSymbol?> MadeOf(ITypeSymbol type) => type switch
    {
        IArrayTypeSymbol array => [array.ElementType],
        ITypeParameterSymbol parameter => parameter.ConstraintTypes,
        INamedTypeSymbol { IsAnonymousType: true } made => made.GetMembers().OfType<IPropertySymbol>().Select(property => property.Type),
        INamedTypeSymbol named => named.TypeArguments.Prepend(named.ContainingType),
        _ => [],
    };

    /// <summary>The bases and interfaces of a type of the sources, but for the option's own.</summary>
    private IEnumerable<ITypeSymbol?> Inherited(ITypeSymbol type) =>
        type is INamedTypeSymbol && IsInSource(type) && OptionOf(type) is null ? type.AllInterfaces.Append(type.BaseType) : [];

    private static bool IsInSource(ITypeSymbol type) => type.Locations.Any(location => location.IsInSource);

    /// <summary>Whether the type is <c>Result&lt;T, TError&gt;</c>, not <c>Result&lt;T&gt;</c>.</summary>
    public bool NamesItsError(ITypeSymbol? type) => resultOfError is not null && SymbolEqualityComparer.Default.Equals(type?.OriginalDefinition, resultOfError);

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

    private bool IsOf(ISymbol symbol, string type)
    {
        var declaring = symbol.ContainingType;
        while (declaring?.ContainingType is { } outer)
        {
            declaring = outer;
        }

        return declaring?.Name == type && declaring.ContainingNamespace.ToDisplayString() == kernel;
    }
}
