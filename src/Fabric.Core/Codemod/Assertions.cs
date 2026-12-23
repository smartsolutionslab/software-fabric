using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Fabric.Core.Codemod;

/// <summary>
/// A statement that asserts whether a result succeeded, <c>result.IsSuccess.ShouldBeTrue();</c> or
/// <c>result.IsSuccess.Should().BeTrue();</c>, as one on the case the result holds. A <c>Result&lt;T&gt;</c> is asked for the
/// type of its <c>Value</c>, as the packs' own tests do; the <c>Value</c> of a <c>Result&lt;T, TError&gt;</c> is the
/// success's until fabric 0.14.0, so that one is matched with <c>is</c>.
/// </summary>
internal sealed class Assertions(SourceSet sources, SemanticModel model)
{
    private static readonly SymbolDisplayFormat Full = SymbolDisplayFormat.CSharpErrorMessageFormat.RemoveMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    /// <summary>The edits for an assertion on <paramref name="asked"/>, the read of <c>IsSuccess</c> or <c>IsFailure</c>, or nothing for any other code.</summary>
    public IReadOnlyList<TextChange>? On(MemberAccessExpressionSyntax asked)
    {
        if (Verb(asked) is not { } verb || HoldsComment(asked, verb) ||
            sources.Kernel.ResultOf(KnownTypes.Of(model, asked.Expression)) is not var (value, error) || !sources.AreApart(value, error) || !IsNamed(value))
        {
            return null;
        }

        var name = verb.Identifier.ValueText;
        var succeeded = (asked.Name.Identifier.ValueText == "IsSuccess") == name.EndsWith("True", StringComparison.Ordinal);
        var held = Name(succeeded ? value : error, asked.SpanStart);
        var prefix = name[..name.LastIndexOf("Be", StringComparison.Ordinal)];
        if (sources.Kernel.NamesItsError(KnownTypes.Of(model, asked.Expression)))
        {
            return
            [
                new(new TextSpan(asked.SpanStart, 0), "("),
                new(TextSpan.FromBounds(asked.Expression.Span.End, asked.Span.End), $" is {held})"),
                new(verb.Span, $"{prefix}BeTrue"),
            ];
        }

        var isExact = succeeded && (value.IsValueType || value.IsSealed);
        List<TextChange> edits = [new(asked.Name.Span, "Value"), new(verb.Span, $"{prefix}{(isExact ? "BeOfType" : "BeAssignableTo")}<{held}>")];
        if (asked.Parent is MemberAccessExpressionSyntax { Name: { } should } && should != verb)
        {
            // The same text, but another Should: the one of an object.
            edits.Add(new(should.Span, should.ToString()));
        }

        return edits;
    }

    /// <summary>The method that asserts, where the whole statement is one of the two shapes and no code of the project answers it.</summary>
    private IdentifierNameSyntax? Verb(MemberAccessExpressionSyntax asked)
    {
        var verb = sources.Assertions switch
        {
            "shouldly" when asked.Parent is MemberAccessExpressionSyntax { Name: IdentifierNameSyntax { Identifier.ValueText: "ShouldBeTrue" or "ShouldBeFalse" } name, Parent: InvocationExpressionSyntax { ArgumentList.Arguments.Count: <= 1 } } => name,
            "awesome-assertions" when asked.Parent is MemberAccessExpressionSyntax
            {
                Name: IdentifierNameSyntax { Identifier.ValueText: "Should" } should,
                Parent: InvocationExpressionSyntax { ArgumentList.Arguments.Count: 0, Parent: MemberAccessExpressionSyntax { Name: IdentifierNameSyntax { Identifier.ValueText: "BeTrue" or "BeFalse" } name, Parent: InvocationExpressionSyntax } },
            } && IsOfLibrary(asked, should) => name,
            _ => null,
        };
        return verb?.Parent?.Parent?.Parent is ExpressionStatementSyntax && IsOfLibrary(asked, verb) ? verb : null;
    }

    /// <summary>Whether the library's method is called, as far as the type of the result is known to the compiler.</summary>
    private bool IsOfLibrary(MemberAccessExpressionSyntax asked, SimpleNameSyntax name) =>
        AssertionLibrary.Declares(model.GetSymbolInfo(name).Symbol) || (KnownTypes.IsHidden(model, asked.Expression) && Syntax.IsUnknown(model, name));

    private static bool HoldsComment(MemberAccessExpressionSyntax asked, IdentifierNameSyntax verb) =>
        verb.Parent!.DescendantTrivia().Any(trivia => trivia.SpanStart >= asked.Expression.Span.End && trivia.SpanStart < verb.SpanStart && !Syntax.IsBlank(trivia));

    /// <summary>Whether <c>is</c> and a type argument take the type as it is written: one the sources declare, without an option in it.</summary>
    private bool IsNamed(ITypeSymbol type) => type switch
    {
        IArrayTypeSymbol array => IsNamed(array.ElementType),
        INamedTypeSymbol { IsTupleType: false, IsAnonymousType: false, TypeKind: TypeKind.Class or TypeKind.Struct or TypeKind.Enum or TypeKind.Interface or TypeKind.Delegate } named =>
            sources.Kernel.OptionOf(named) is null && named.TypeArguments.All(IsNamed),
        _ => false,
    };

    /// <summary>The type as short as the usings that surely apply to the file allow.</summary>
    private string Name(ITypeSymbol type, int position)
    {
        var usings = sources.NamespacesIn(model.SyntaxTree, position);
        return Spaces(type).All(usings.Contains) ? type.ToMinimalDisplayString(model, position) : type.ToDisplayString(Full);
    }

    private static IEnumerable<string> Spaces(ITypeSymbol type) => type switch
    {
        IArrayTypeSymbol array => Spaces(array.ElementType),
        INamedTypeSymbol { SpecialType: SpecialType.None } named => named.TypeArguments.SelectMany(Spaces).Prepend(named.ContainingNamespace.ToDisplayString()),
        _ => [],
    };
}
