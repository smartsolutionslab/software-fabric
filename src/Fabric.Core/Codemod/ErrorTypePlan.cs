using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Fabric.Core.Codemod;

/// <summary>
/// <c>Result&lt;T, ApiError&gt;</c> becomes <c>Result&lt;T&gt;</c> wherever the type is written, and
/// <c>Result&lt;T, ApiError&gt;.Success(x)</c> the value converted to it. The results of one <c>T</c> change together across
/// the project or not at all, with those of every other <c>T</c> that the same generic code takes.
/// </summary>
internal sealed class ErrorTypePlan
{
    private const string Unreadable = "comes from a call this command cannot read";

    /// <summary>What reads the same of a result with and without its error type, whatever its value.</summary>
    private static readonly string[] SameOnBoth = ["IsSuccess", "IsFailure", "Error"];

    private readonly SourceSet sources;

    private readonly Dictionary<ITypeSymbol, TypeGroup> groups = new(SymbolEqualityComparer.Default);

    /// <summary>The groups that change together, each under one of them.</summary>
    private readonly Dictionary<TypeGroup, TypeGroup> together = [];

    /// <summary>Uses of a member by its name alone, of a value whose type is not known.</summary>
    private readonly List<(ExpressionSyntax Use, string Name)> unknown = [];

    private ErrorTypePlan(SourceSet sources) => this.sources = sources;

    public static RewritePlan Of(SourceSet sources)
    {
        var plan = new ErrorTypePlan(sources);
        foreach (var tree in sources.Trees.Where(tree => !sources.IsWrittenByFabric(tree)))
        {
            plan.Read(sources.Model(tree), [.. tree.GetRoot().DescendantNodes()], sources.IsEditable(tree));
        }

        foreach (var (use, name) in plan.unknown)
        {
            foreach (var group in plan.groups.Values.Where(group => group.Declared.Contains(name)))
            {
                group.Block(use, Unreadable);
            }
        }

        plan.Inactive();
        List<RewriteUnit> units = [];
        List<OldUse> left = [];
        foreach (var set in plan.groups.Values.GroupBy(plan.Root).Select(set => set.OrderBy(group => group.Name, StringComparer.Ordinal).ToArray()).OrderBy(set => set[0].Name, StringComparer.Ordinal))
        {
            left.AddRange(set.SelectMany(group => group.Blocks));
            (string Path, TextChange Change)[] edits = [.. set.SelectMany(group => group.Edits)];
            if (set.FirstOrDefault(group => group.Blocks.Count > 0) is { } blocked)
            {
                left.AddRange(set.Where(group => group.Blocks.Count == 0 && group.Edits.Count > 0).Select(group => StaysWith(sources, group, blocked)));
            }
            else if (edits.Length > 0)
            {
                units.Add(new RewriteUnit(string.Join(", ", set.Select(group => $"`{group.Name}`")), edits));
            }
        }

        return new RewritePlan(units, left);
    }

    private static OldUse StaysWith(SourceSet sources, TypeGroup group, TypeGroup blocked)
    {
        var (path, change) = group.Edits.OrderBy(edit => edit.Path, StringComparer.Ordinal).ThenBy(edit => edit.Change.Span).First();
        var line = sources.Trees.Single(tree => tree.FilePath == path).GetLineSpan(change.Span).StartLinePosition.Line + 1;
        return new OldUse(path, line, $"`{group.Name}` stays with `{blocked.Name}`: the same generic code takes both.");
    }

    private void Read(SemanticModel model, SyntaxNode[] nodes, bool isEditable)
    {
        foreach (var expression in nodes.OfType<ExpressionSyntax>())
        {
            var symbol = model.GetSymbolInfo(expression).Symbol;
            if (ValueOf(symbol as ITypeSymbol) is { } named)
            {
                if (expression is GenericNameSyntax generic && !isEditable)
                {
                    Group(named).Block(generic, "is in a file this command does not change");
                }
                else if (expression is GenericNameSyntax written)
                {
                    Signature(model, written, named);
                }
            }
            else
            {
                Use(model, expression);
            }

            if (symbol is null && expression is InvocationExpressionSyntax or BaseObjectCreationExpressionSyntax or MemberAccessExpressionSyntax { Parent: not InvocationExpressionSyntax })
            {
                Unresolved(model, expression);
            }

            if (symbol is not null && expression is SimpleNameSyntax)
            {
                Join(symbol, symbol.OriginalDefinition);
            }
        }

        foreach (var declared in nodes.OfType<TypeDeclarationSyntax>().Select(type => model.GetDeclaredSymbol(type)).OfType<INamedTypeSymbol>())
        {
            Inherited(declared);
        }

        foreach (var pattern in nodes.OfType<PatternSyntax>().Where(pattern => pattern is DeclarationPatternSyntax or RecursivePatternSyntax { Type: not null } or TypePatternSyntax or ConstantPatternSyntax))
        {
            if (model.GetTypeInfo(pattern).ConvertedType is { } matched && ValueOf(matched) is { } value)
            {
                Group(value).Block(pattern, "needs the type itself");
            }
        }

        foreach (var declared in nodes.Where(IsUnset))
        {
            if (ValueOf(model.GetDeclaredSymbol(declared) switch { IFieldSymbol field => field.Type, IPropertySymbol property => property.Type, _ => null }) is { } unset)
            {
                Group(unset).Block(declared, "holds neither case");
            }
        }
    }

    /// <summary>
    /// The value type of a <c>Result&lt;T, ApiError&gt;</c>, or nothing for any other type, <c>Result&lt;T&gt;</c> too.
    /// </summary>
    private ITypeSymbol? ValueOf(ITypeSymbol? type) =>
        type is INamedTypeSymbol { Arity: 2 } && sources.Kernel.ResultOf(type) is var (value, error) && sources.Kernel.IsApiError(error) ? value : null;

    private TypeGroup Group(ITypeSymbol value)
    {
        if (!groups.TryGetValue(value, out var group))
        {
            group = new TypeGroup($"Result<{value.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)}, ApiError>");
            groups.Add(value, group);
        }

        return group;
    }

    private TypeGroup Root(TypeGroup group)
    {
        while (together.TryGetValue(group, out var above))
        {
            group = above;
        }

        return group;
    }

    /// <summary>
    /// Where one symbol has <c>Result&lt;int, ApiError&gt;</c> and the declaration it comes from <c>Result&lt;T, ApiError&gt;</c>,
    /// the two change together.
    /// </summary>
    private void Join(ISymbol one, ISymbol other)
    {
        if (!ReferenceEquals(one, other))
        {
            foreach (var (first, second) in TypesOf(one).Zip(TypesOf(other)))
            {
                Join(first, second);
            }
        }
    }

    private void Join(ITypeSymbol one, ITypeSymbol other)
    {
        if (ValueOf(one) is { } value && ValueOf(other) is { } same && Root(Group(value)) is var root && Root(Group(same)) is var second && root != second)
        {
            together.Add(second, root);
        }

        switch (one, other)
        {
            case (IArrayTypeSymbol first, IArrayTypeSymbol last):
                Join(first.ElementType, last.ElementType);
                break;
            case (INamedTypeSymbol first, INamedTypeSymbol last) when SymbolEqualityComparer.Default.Equals(first.OriginalDefinition, last.OriginalDefinition):
                foreach (var (inner, held) in first.TypeArguments.Zip(last.TypeArguments))
                {
                    Join(inner, held);
                }

                break;
        }
    }

    private static IEnumerable<ITypeSymbol> TypesOf(ISymbol symbol) => symbol switch
    {
        IMethodSymbol method => method.Parameters.Select(parameter => parameter.Type).Prepend(method.ReturnType),
        IPropertySymbol property => property.Parameters.Select(parameter => parameter.Type).Prepend(property.Type),
        IFieldSymbol field => [field.Type],
        IEventSymbol raised => [raised.Type],
        INamedTypeSymbol { DelegateInvokeMethod: { } invoked } => TypesOf(invoked),
        _ => [],
    };

    /// <summary>What a type implements and overrides has the same results as its own members.</summary>
    private void Inherited(INamedTypeSymbol type)
    {
        foreach (var member in type.AllInterfaces.SelectMany(contract => contract.GetMembers()))
        {
            Join(member, member.OriginalDefinition);
            if (type.FindImplementationForInterfaceMember(member) is { } implementation)
            {
                Join(implementation, member);
                Join(implementation, implementation.OriginalDefinition);
            }
        }

        foreach (var member in type.GetMembers())
        {
            var above = (member as IMethodSymbol)?.OverriddenMethod ?? (ISymbol?)(member as IPropertySymbol)?.OverriddenProperty;
            if (above is not null)
            {
                Join(member, above);
                Join(above, above.OriginalDefinition);
            }
        }
    }

    private void Signature(SemanticModel model, GenericNameSyntax name, ITypeSymbol value)
    {
        var group = Group(value);
        SyntaxNode whole = name;
        while (whole.Parent is QualifiedNameSyntax qualified && qualified.Right == whole || whole.Parent is AliasQualifiedNameSyntax alias && alias.Name == whole || whole.Parent is MemberAccessExpressionSyntax member && member.Name == whole)
        {
            whole = whole.Parent;
        }

        group.Declared.UnionWith(Syntax.DeclaredWith(whole));
        if (value.TypeKind == TypeKind.Error)
        {
            group.Block(whole, "holds a type of a package, which this command does not read");
        }
        else if (sources.Kernel.CouldBeApiError(sources, value))
        {
            group.Block(whole, "holds a value that could be either case");
        }
        else if (whole.Parent is MemberAccessExpressionSyntax access && access.Expression == whole)
        {
            Made(model, group, value, name, access);
        }
        else if (Syntax.IsNamed(whole) || Outermost(whole).Parent is TypeOfExpressionSyntax or BinaryExpressionSyntax or UsingDirectiveSyntax or TypeConstraintSyntax or DeclarationPatternSyntax or RecursivePatternSyntax or TypePatternSyntax or ConstantPatternSyntax)
        {
            group.Block(whole.Parent!, "needs the type itself");
        }
        else if (whole.Parent is DefaultExpressionSyntax or ObjectCreationExpressionSyntax || whole.Parent is ArrayTypeSyntax { Parent: ArrayCreationExpressionSyntax { Initializer: null } })
        {
            group.Block(whole.Parent!, "holds neither case");
        }
        else if (WithoutError(name) is { } edits)
        {
            group.Add(whole, edits);
        }
        else
        {
            group.Block(whole, "holds a comment that would go with it");
        }
    }

    /// <summary>The whole type that one is written in: an array of it, or a generic type that takes it.</summary>
    private static SyntaxNode Outermost(SyntaxNode type)
    {
        while (type.Parent is TypeSyntax or TypeArgumentListSyntax or TupleElementSyntax)
        {
            type = type.Parent;
        }

        return type;
    }

    /// <summary>The edits that take the error type out. The type's own name is written anew, as it means another type then.</summary>
    private static TextChange[]? WithoutError(GenericNameSyntax name)
    {
        var (value, end) = (name.TypeArgumentList.Arguments[0], name.TypeArgumentList.GreaterThanToken.SpanStart);
        var gone = TextSpan.FromBounds(value.Span.End, end);
        return name.DescendantTrivia().Any(trivia => gone.Contains(trivia.Span) && !Syntax.IsBlank(trivia))
            ? null
            : [new TextChange(name.Identifier.Span, name.Identifier.Text), new TextChange(gone, string.Empty)];
    }

    /// <summary><c>Result&lt;T, ApiError&gt;.Success(x)</c> and <c>.Failure(x)</c>, where <c>x</c> can become no other case.</summary>
    private void Made(SemanticModel model, TypeGroup group, ITypeSymbol value, GenericNameSyntax type, MemberAccessExpressionSyntax access)
    {
        if (access.Parent is not InvocationExpressionSyntax { ArgumentList.Arguments: [{ Expression: var made }] } call || !sources.Kernel.IsResultFactory(model.GetSymbolInfo(call).Symbol as IMethodSymbol))
        {
            group.Block(access, "is not a call of the factory that this command can read");
            return;
        }

        var own = model.GetTypeInfo(made).Type;
        var isError = own is not null && sources.Kernel.IsOrDerivesFromApiError(sources, own);
        var isCase = access.Name.Identifier.ValueText == "Failure" ? isError : !isError && own is { TypeKind: not TypeKind.Error } && sources.IsOne(own, value);
        if (!isCase || made is ImplicitObjectCreationExpressionSyntax || made.IsKind(SyntaxKind.DefaultLiteralExpression))
        {
            group.Block(call, "gives its value a type; without it the value is not proven to be the same case of the result");
            return;
        }

        var written = type.TypeArgumentList.Arguments[0];
        var named = access.Expression.ToString()[..(written.Span.End - access.Expression.SpanStart)] + ">";
        if (HoldsResult(model, written) || Syntax.HoldsComment(access))
        {
            group.Block(call, "cannot be written as a conversion without losing a part of it");
            return;
        }

        var (isPrimary, isAlone) = (Syntax.IsPrimary(made), Syntax.TakesAnyExpression(call));
        var before = $"{(isAlone ? string.Empty : "(")}({named}){(isPrimary ? string.Empty : "(")}";
        var after = $"{(isPrimary ? string.Empty : ")")}{(isAlone ? string.Empty : ")")}";
        if (Syntax.Unwrap(call, made, before, after) is { } edits)
        {
            group.Add(call, edits);
        }
        else
        {
            group.Block(call, "holds a comment that would go with it");
        }
    }

    private bool HoldsResult(SemanticModel model, TypeSyntax type) =>
        type.DescendantNodesAndSelf().OfType<TypeSyntax>().Any(part => ValueOf(model.GetSymbolInfo(part).Symbol as ITypeSymbol) is not null);

    private void Use(SemanticModel model, ExpressionSyntax expression)
    {
        var info = model.GetTypeInfo(expression);
        if (IsUsedByUnread(model, expression))
        {
            foreach (var given in ResultsIn(info.Type))
            {
                Group(given).Block(expression, "is given to code this command does not read");
            }
        }

        if (ValueOf(info.Type ?? info.ConvertedType) is not { } value)
        {
            return;
        }

        var group = Group(value);
        if (info.ConvertedType is { } target && ValueOf(target is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable ? nullable.TypeArguments[0] : target) is null)
        {
            group.Block(expression, $"is passed on as {target.ToMinimalDisplayString(model, expression.SpanStart)}");
        }
        else if (expression is ImplicitObjectCreationExpressionSyntax or DefaultExpressionSyntax || expression.IsKind(SyntaxKind.DefaultLiteralExpression))
        {
            group.Block(expression, "holds neither case");
        }
        else if (expression.Parent is InterpolationSyntax)
        {
            group.Block(expression, "is written out as text");
        }
        else if (expression.Parent is MemberAccessExpressionSyntax access && access.Expression == expression)
        {
            Member(model, group, value, access, access.Name);
        }
        else if (expression.Parent is ConditionalAccessExpressionSyntax { WhenNotNull: var behind } conditional && conditional.Expression == expression && behind.DescendantNodesAndSelf().OfType<MemberBindingExpressionSyntax>().FirstOrDefault() is { } binding)
        {
            Member(model, group, value, binding, binding.Name);
        }
    }

    /// <summary>
    /// A call that is given something of a package does not resolve, and what it returns has no type here: a result among it
    /// would be read without this command seeing it.
    /// </summary>
    private void Unresolved(SemanticModel model, ExpressionSyntax expression)
    {
        ArgumentSyntax[] arguments = [.. (expression as InvocationExpressionSyntax)?.ArgumentList.Arguments ?? (expression as BaseObjectCreationExpressionSyntax)?.ArgumentList?.Arguments ?? []];
        ISymbol[] candidates = [.. model.GetSymbolInfo(expression).CandidateSymbols, .. expression is InvocationExpressionSyntax call ? model.GetMemberGroup(call.Expression) : []];
        if (arguments.FirstOrDefault(argument => IsUnknown(model, argument.Expression)) is { } given)
        {
            foreach (var value in candidates.OfType<IMethodSymbol>().SelectMany(method => method.Parameters).SelectMany(parameter => ResultsIn(parameter.Type)).ToArray())
            {
                Group(value).Block(given.Expression, Unreadable);
            }
        }

        if (!IsUnknown(model, expression) || IsReadTheSame(model, expression))
        {
            return;
        }

        IEnumerable<ITypeSymbol> returned = candidates.Length > 0
            ? candidates.SelectMany(candidate => TypesOf(candidate).Take(1)).SelectMany(ResultsIn)
            : arguments.Select(argument => model.GetTypeInfo(argument.Expression).Type).OfType<ITypeSymbol>().SelectMany(type => type.AllInterfaces).SelectMany(ResultsIn);
        foreach (var value in returned.ToArray())
        {
            Group(value).Block(expression, Unreadable);
        }

        var member = expression is InvocationExpressionSyntax invoked ? invoked.Expression : expression;
        if (candidates.Length == 0 && member is MemberAccessExpressionSyntax access)
        {
            unknown.Add((expression, access.Name.Identifier.ValueText));
        }
    }

    /// <summary>Whether an expression is of a type this command does not know, other than one that has none by itself.</summary>
    private static bool IsUnknown(SemanticModel model, ExpressionSyntax expression) =>
        model.GetTypeInfo(expression).Type is null or { TypeKind: TypeKind.Error } &&
        expression is not (AnonymousFunctionExpressionSyntax or LiteralExpressionSyntax or ImplicitObjectCreationExpressionSyntax or CollectionExpressionSyntax);

    /// <summary>Whether nothing but what reads the same on both results is read of what the expression gives.</summary>
    private static bool IsReadTheSame(SemanticModel model, ExpressionSyntax expression)
    {
        ExpressionSyntax read = expression;
        while (read.Parent is AwaitExpressionSyntax or ParenthesizedExpressionSyntax)
        {
            read = (ExpressionSyntax)read.Parent;
        }

        return read.Parent switch
        {
            ExpressionStatementSyntax => true,
            MemberAccessExpressionSyntax access => access.Expression == read && SameOnBoth.Contains(access.Name.Identifier.ValueText),
            EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax { Parent.Parent: LocalDeclarationStatementSyntax } local } =>
                Syntax.MemberOf(local).DescendantNodes().OfType<IdentifierNameSyntax>()
                    .Where(name => name.Identifier.ValueText == local.Identifier.ValueText && SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(name).Symbol, model.GetDeclaredSymbol(local)))
                    .All(name => name.Parent is MemberAccessExpressionSyntax access && access.Expression == name && SameOnBoth.Contains(access.Name.Identifier.ValueText)),
            _ => false,
        };
    }

    private static void Member(SemanticModel model, TypeGroup group, ITypeSymbol value, ExpressionSyntax use, SimpleNameSyntax name)
    {
        if (name.Identifier.ValueText == "Value")
        {
            group.Block(use, $"is an `object?` on `Result<{value.ToMinimalDisplayString(model, use.SpanStart)}>`");
        }
        else if (model.GetSymbolInfo(name).Symbol?.ContainingType?.SpecialType is SpecialType.System_Object or SpecialType.System_ValueType)
        {
            group.Block(use, "depends on the type itself");
        }
    }

    private IEnumerable<ITypeSymbol> ResultsIn(ITypeSymbol? type) => type switch
    {
        IArrayTypeSymbol array => ResultsIn(array.ElementType),
        INamedTypeSymbol named when ValueOf(named) is { } value => [value, .. ResultsIn(value)],
        INamedTypeSymbol named => named.TypeArguments.SelectMany(ResultsIn),
        _ => [],
    };

    /// <summary>Whether the expression is given to a call the sources do not resolve, or such a member is called on it.</summary>
    private static bool IsUsedByUnread(SemanticModel model, ExpressionSyntax expression) =>
        Syntax.IsGivenToUnread(model, expression) ||
        (expression.Parent is MemberAccessExpressionSyntax access && access.Expression == expression && model.GetSymbolInfo(access) is { Symbol: null, CandidateSymbols.IsEmpty: true });

    /// <summary>A field or property that starts without a value holds neither case until it is given one.</summary>
    private static bool IsUnset(SyntaxNode node) => node switch
    {
        VariableDeclaratorSyntax { Initializer: null, Parent.Parent: FieldDeclarationSyntax field } => !field.Modifiers.Any(SyntaxKind.ReadOnlyKeyword),
        PropertyDeclarationSyntax { Initializer: null, AccessorList: { } accessors } property =>
            !property.Modifiers.Any(SyntaxKind.RequiredKeyword) && !property.Modifiers.Any(SyntaxKind.AbstractKeyword) && property.Parent is not InterfaceDeclarationSyntax &&
            accessors.Accessors.All(accessor => accessor is { Body: null, ExpressionBody: null }) && accessors.Accessors.Any(accessor => !accessor.IsKind(SyntaxKind.GetAccessorDeclaration)),
        _ => false,
    };

    /// <summary>As for the options: what code that is not read may use stays.</summary>
    private void Inactive()
    {
        foreach (var tree in sources.Trees.Where(tree => !sources.IsWrittenByFabric(tree)))
        {
            var inactive = Syntax.Inactive(tree);
            var isUnread = sources.Unread.TryGetValue(tree.FilePath, out var unread);
            if (inactive.Count == 0 && !isUnread)
            {
                continue;
            }

            var model = sources.Model(tree);
            var used = tree.GetRoot().DescendantNodes().OfType<ExpressionSyntax>()
                .SelectMany(expression => ResultsIn(model.GetTypeInfo(expression).Type ?? model.GetSymbolInfo(expression).Symbol as ITypeSymbol))
                .ToHashSet<ITypeSymbol>(SymbolEqualityComparer.Default);
            foreach (var trivia in inactive)
            {
                foreach (var group in MayUse(trivia.ToFullString(), used))
                {
                    group.Block(trivia);
                }
            }

            foreach (var group in isUnread ? MayUse(tree.ToString(), used) : [])
            {
                group.Block(unread!);
            }
        }
    }

    /// <summary>The groups that code uses, by the types of its file or by the names in it; every one where it names a result itself.</summary>
    private IEnumerable<TypeGroup> MayUse(string code, HashSet<ITypeSymbol> used)
    {
        var words = Syntax.Words(code);
        return groups
            .Where(group => used.Contains(group.Key) || words.Contains("ApiError") || words.Overlaps(group.Value.Declared))
            .Select(group => group.Value);
    }
}
