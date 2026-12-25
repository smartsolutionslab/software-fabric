using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Fabric.Core.Codemod;

/// <summary>
/// Code written for <c>option</c>: <c>Option&lt;T&gt;</c> becomes <c>T?</c> wherever a type is written, <c>None</c> and
/// <c>Some(x)</c> become <c>null</c> and <c>x</c>, and <c>if (!o.HasValue) return ...;</c> with the reads of <c>o.Value</c>
/// behind it becomes <c>if (o is not { } value) return ...;</c>. The last also where <c>o</c> is a <c>T?</c> already.
/// </summary>
internal sealed class AbsencePlan
{
    private readonly SourceSet sources;

    private readonly FreeNames names = new();

    private readonly Dictionary<ITypeSymbol, OptionGroup> groups = new(SymbolEqualityComparer.Default);

    private readonly List<RewriteUnit> guards = [];

    private readonly List<OldUse> left = [];

    private readonly HashSet<SyntaxNode> settled = [];

    private readonly Dictionary<string, OldUse> failed = new(StringComparer.Ordinal);

    private AbsencePlan(SourceSet sources) => this.sources = sources;

    public static RewritePlan Of(SourceSet sources)
    {
        var plan = new AbsencePlan(sources);
        foreach (var tree in sources.Trees.Where(tree => !sources.IsWrittenByFabric(tree)))
        {
            if (sources.Attempt(tree.FilePath, () => plan.Read(tree)) is { } failure)
            {
                plan.Forget(failure);
            }
        }

        plan.Undecided();
        plan.Inactive();
        OptionGroup[] ordered = [.. plan.groups.Values.OrderBy(group => group.Name, StringComparer.Ordinal)];
        plan.left.AddRange(ordered.SelectMany(group => group.Blocks));
        return new RewritePlan(
            [.. ordered.Where(group => group.Blocks.Count == 0 && group.Edits.Count > 0).Select(group => new RewriteUnit($"`{group.Name}`", group.Edits, IsLocal: false)), .. plan.guards],
            plan.left);
    }

    /// <summary>A file that could not be read to its end keeps what it may use, like one that is not read.</summary>
    private void Forget(OldUse failure)
    {
        failed.Add(failure.Path, failure);
        left.Add(failure);
        guards.RemoveAll(guard => guard.Edits[0].Path == failure.Path);
        foreach (var group in groups.Values.Where(group => group.Edits.Any(edit => edit.Path == failure.Path)))
        {
            group.Block(failure);
        }
    }

    private void Read(SyntaxTree tree)
    {
        var model = sources.Model(tree);
        var nodes = tree.GetRoot().DescendantNodes().ToArray();
        if (!sources.IsEditable(tree))
        {
            ReadOnly(model, nodes);
            return;
        }

        foreach (var access in nodes.OfType<MemberAccessExpressionSyntax>().Where(access => access.Name.Identifier.ValueText == "HasValue"))
        {
            Guard(model, access);
        }

        foreach (var expression in nodes.OfType<ExpressionSyntax>())
        {
            if (sources.Kernel.OptionOf(model.GetSymbolInfo(expression).Symbol as ITypeSymbol) is { } named)
            {
                if (expression is GenericNameSyntax generic)
                {
                    Signature(model, generic, named);
                }
            }
            else
            {
                Use(model, expression);
                Called(model, expression);
                Hidden(model, expression);
            }
        }

        foreach (var pattern in nodes.OfType<PatternSyntax>())
        {
            if (sources.Kernel.OptionOf(model.GetTypeInfo(pattern).Type) is { } matched)
            {
                Group(matched).Block(pattern, "matches the option itself");
            }
        }

        var escapes = new Escapes(sources.Kernel, model);
        foreach (var node in nodes)
        {
            foreach (var held in escapes.From(node).Where(held => !Group(held).IsBlockedAt(node)))
            {
                Group(held).Block(node, "goes on as a type that does not name the option");
            }
        }

        foreach (var name in nodes.OfType<SimpleNameSyntax>().Where(name => IsOldCase(name) && !name.Ancestors().Any(ancestor => ancestor is PatternSyntax) && Syntax.IsUnknown(model, name)))
        {
            left.Add(Syntax.Left(name, $"`{Syntax.Shown(name)}` is a type of the old API that is no longer there; match the value with `is {{ }} value` or `is null`."));
        }

        foreach (var access in nodes.OfType<MemberAccessExpressionSyntax>().Where(access => !settled.Contains(access)))
        {
            if (access.Name.Identifier.ValueText is "HasValue" or "Value" or "Match" or "Map" or "GetOrDefault" &&
                sources.Kernel.IsOldMemberOfReference(model.GetTypeInfo(access.Expression).Type, model.GetSymbolInfo(access).Symbol))
            {
                left.Add(Syntax.Left(access, $"`{Syntax.Shown(access)}` is the old API; match the value with `is {{ }} value` or `is null`."));
            }
        }
    }

    /// <summary>
    /// Code that a compilation symbol switches off is not read, and the compiler does not check it here: every option its
    /// file uses stays, every one it names, and every one that a declaration it names holds. Where it names one by a name
    /// that is none of theirs, such as an alias, all stay. So it is for a file that is not read.
    /// </summary>
    private void Inactive()
    {
        foreach (var tree in sources.Trees.Where(tree => !sources.IsWrittenByFabric(tree)))
        {
            var inactive = Syntax.Inactive(tree);
            var hasFailed = failed.TryGetValue(tree.FilePath, out var unread);
            var isUnread = hasFailed || sources.Unread.TryGetValue(tree.FilePath, out unread);
            if (inactive.Count == 0 && !isUnread)
            {
                continue;
            }

            var model = sources.Model(tree);
            var used = hasFailed ? [] : tree.GetRoot().DescendantNodes().OfType<ExpressionSyntax>()
                .Select(expression => sources.Kernel.OptionOf(model.GetTypeInfo(expression).Type ?? model.GetSymbolInfo(expression).Symbol as ITypeSymbol))
                .OfType<ITypeSymbol>()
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

    private IEnumerable<OptionGroup> MayUse(string code, HashSet<ITypeSymbol> used)
    {
        var words = Syntax.Words(code);
        var named = Syntax.TypesHeldBy("Option", code);
        var isUnclear = !Syntax.IsReadable(code) || !named.All(name => groups.Any(group => IsCalled(group.Key, name)));
        return groups
            .Where(group => used.Contains(group.Key) || isUnclear || named.Any(name => IsCalled(group.Key, name)) || words.Overlaps(group.Value.Declared) || group.Value.IsReachedUnnamed)
            .Select(group => group.Value);
    }

    /// <summary>Whether a name may be that of a case of the old union: <c>Some&lt;T&gt;</c>, or <c>None</c> as a type.</summary>
    private static bool IsOldCase(SimpleNameSyntax name) =>
        name is GenericNameSyntax { Identifier.ValueText: "Some", Arity: 1 } or IdentifierNameSyntax { Identifier.ValueText: "None", Parent: TypeArgumentListSyntax or TypeOfExpressionSyntax };

    private static bool IsCalled(ITypeSymbol held, string name) =>
        held.Name == name || held.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat) == name;

    /// <summary>A file that must not change keeps every option that comes into it. A type parameter of such a file is its own, as the Kernel's.</summary>
    private void ReadOnly(SemanticModel model, SyntaxNode[] nodes)
    {
        var consumption = new Consumption(sources.Kernel, model);
        foreach (var node in nodes)
        {
            foreach (var held in consumption.Of(node).Where(held => !IsOfAFileThatStays(held) && !Group(held).IsBlockedAt(node)))
            {
                Group(held).Block(node, "is in a file this command does not change");
            }
        }
    }

    private bool IsOfAFileThatStays(ITypeSymbol held) =>
        held is ITypeParameterSymbol && held.DeclaringSyntaxReferences.All(reference => !sources.IsEditable(reference.SyntaxTree));

    /// <summary>
    /// What a file that must not change asks of a type of a package may be an option all the same, as a package gives back
    /// what it was given: it keeps those of the member it names, or those that are reached without a name.
    /// </summary>
    private void Undecided()
    {
        foreach (var tree in sources.Trees.Where(tree => !sources.IsEditable(tree) && !sources.IsWrittenByFabric(tree) && !failed.ContainsKey(tree.FilePath)))
        {
            var consumption = new Consumption(sources.Kernel, sources.Model(tree));
            foreach (var node in tree.GetRoot().DescendantNodes())
            {
                if (!consumption.IsUndecided(node, out var name))
                {
                    continue;
                }

                foreach (var group in groups.Values.Where(group => (name is null ? group.IsReachedUnnamed : group.Declared.Contains(name)) && !group.IsBlockedAt(node)))
                {
                    group.Block(node, "may be the option, in a file this command does not change");
                }
            }
        }
    }

    private OptionGroup Group(ITypeSymbol held)
    {
        if (!groups.TryGetValue(held, out var group))
        {
            group = new OptionGroup($"Option<{held.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)}>");
            groups.Add(held, group);
        }

        return group;
    }

    private void Signature(SemanticModel model, GenericNameSyntax name, ITypeSymbol held)
    {
        var group = Group(held);
        if (WhyNotCertain(model, name) is { } reason)
        {
            group.Block(name, reason);
            foreach (var inner in sources.Kernel.OptionsIn(held))
            {
                Group(inner).Block(name, reason);
            }

            return;
        }

        SyntaxNode whole = name;
        while (whole.Parent is QualifiedNameSyntax qualified && qualified.Right == whole || whole.Parent is AliasQualifiedNameSyntax alias && alias.Name == whole || whole.Parent is MemberAccessExpressionSyntax member && member.Name == whole)
        {
            whole = whole.Parent;
        }

        if (whole.Parent is MemberAccessExpressionSyntax access && access.Expression == whole)
        {
            Made(model, group, held, access);
            return;
        }

        group.Declared.UnionWith(Syntax.DeclaredWith(whole));
        group.IsReachedUnnamed |= Syntax.IsReachedUnnamed(whole);
        if (Syntax.IsNamed(whole))
        {
            group.Block(whole.Parent!.Parent!.Parent!, "names the type itself");
        }
        else if (held is ITypeParameterSymbol { IsReferenceType: false, HasValueTypeConstraint: false })
        {
            group.Block(whole, $"holds the type parameter {held.Name}, which may be a value type: `{held.Name}?` would not be able to be absent then");
        }
        else if (held.TypeKind == TypeKind.Error)
        {
            group.Block(whole, "holds a type of a package, which this command does not read");
        }
        else if (whole.Parent is TypeOfExpressionSyntax or ObjectCreationExpressionSyntax or BaseTypeSyntax or UsingDirectiveSyntax or NullableTypeSyntax or DeclarationPatternSyntax or RecursivePatternSyntax or TypePatternSyntax or BinaryExpressionSyntax or TypeConstraintSyntax)
        {
            group.Block(whole.Parent!, "needs the type itself");
        }
        else if (Syntax.Unwrap(whole, name.TypeArgumentList.Arguments[0], after: "?") is { } edits)
        {
            group.Add(whole, edits);
        }
        else
        {
            group.Block(whole, "holds a comment that would go with it");
        }
    }

    /// <summary>
    /// Why an option that stands in another type may not be a <c>T?</c> there, at any depth: in another option, in a
    /// <c>typeof</c> or a type pattern, or in a generic type or method that is not the runtime's and may ask what it holds.
    /// </summary>
    private string? WhyNotCertain(SemanticModel model, GenericNameSyntax name)
    {
        if (name.TypeArgumentList.DescendantNodes().OfType<GenericNameSyntax>().Any(inner => IsOption(model, inner)))
        {
            return "holds an option in an option";
        }

        foreach (var outer in name.Ancestors().TakeWhile(ancestor => ancestor is TypeSyntax or TypeArgumentListSyntax or TupleElementSyntax or TypeOfExpressionSyntax or TypePatternSyntax or DeclarationPatternSyntax or RecursivePatternSyntax))
        {
            switch (outer)
            {
                case TypeOfExpressionSyntax or PatternSyntax:
                    return $"is in `{Syntax.Shown(outer)}`, which needs the type itself";
                case GenericNameSyntax generic when IsOption(model, generic):
                    return "holds an option in an option";
                case GenericNameSyntax generic when generic.TypeArgumentList.Span.Contains(name.Span) && !IsOfRuntime(model, generic):
                    return $"is given to the generic code of `{Syntax.Shown(generic)}`, which may ask for its type";
                default:
                    break;
            }
        }

        return null;
    }

    private bool IsOption(SemanticModel model, GenericNameSyntax name) => sources.Kernel.OptionOf(model.GetSymbolInfo(name).Symbol as ITypeSymbol) is not null;

    private static bool IsOfRuntime(SemanticModel model, GenericNameSyntax name) =>
        model.GetSymbolInfo(name).Symbol switch
        {
            INamedTypeSymbol type => type.TypeKind != TypeKind.Error && !type.Locations.Any(location => location.IsInSource),
            IMethodSymbol method => IsFromResult(method),
            _ => false,
        };

    /// <summary><c>Task.FromResult</c> and <c>ValueTask.FromResult</c>, which only pass on what they are given.</summary>
    private static bool IsFromResult(IMethodSymbol method) =>
        method is { Name: "FromResult", ContainingType: { Name: "Task" or "ValueTask", Arity: 0 } type } && type.ContainingNamespace.ToDisplayString() == "System.Threading.Tasks";

    /// <summary>A generic method that takes an option, in whatever it is given, may ask for its type.</summary>
    private void Called(SemanticModel model, ExpressionSyntax expression)
    {
        if (expression is not (SimpleNameSyntax or BaseObjectCreationExpressionSyntax) || model.GetSymbolInfo(expression).Symbol is not IMethodSymbol method || IsFromResult(method))
        {
            return;
        }

        var own = expression is SimpleNameSyntax ? method.TypeArguments : [];
        var extended = method.ContainingType is { IsExtension: true } extension ? extension.TypeArguments : [];
        var made = method is { MethodKind: MethodKind.Constructor, ContainingType: { } type } && type.Locations.Any(location => location.IsInSource) && sources.Kernel.OptionOf(type) is null ? type.TypeArguments : [];
        foreach (var held in own.Concat(extended).Concat(made).SelectMany(sources.Kernel.OptionsIn))
        {
            Group(held).Block(expression, "is generic code given the option, which may ask for its type");
        }
    }

    /// <summary>
    /// What a call gives that holds an argument of a package has no type for the compiler here, so its uses are not checked:
    /// an option may then only be asked for <c>HasValue</c> or <c>Value</c>, which a <c>T?</c> answers too.
    /// </summary>
    private void Hidden(SemanticModel model, ExpressionSyntax expression)
    {
        if (!KnownTypes.IsHidden(model, expression) || KnownTypes.Of(model, expression) is not { } type)
        {
            return;
        }

        var held = sources.Kernel.OptionOf(type);
        var isPassedOn = expression.Parent is AwaitExpressionSyntax or ParenthesizedExpressionSyntax or ExpressionStatementSyntax ||
            expression.Parent is EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax { Type.IsVar: true } } };
        var isAsked = held is not null && expression.Parent is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "HasValue" or "Value" } access && access.Expression == expression &&
            !KernelTypes.HasUnknownBase(held) && (held.IsValueType || model.LookupSymbols(access.SpanStart, held, access.Name.Identifier.ValueText).IsEmpty);
        foreach (var option in isPassedOn || isAsked ? [] : sources.Kernel.OptionsIn(type))
        {
            Group(option).Block(expression, "is from a call this command cannot read whole");
        }
    }

    /// <summary>A field or property that starts as null needs no initializer, and CA1805 refuses one.</summary>
    private static TextChange? Initializer(MemberAccessExpressionSyntax none)
    {
        if (none.Parent is not EqualsValueClauseSyntax { Parent: { } declared } initializer || Syntax.HoldsComment(initializer))
        {
            return null;
        }

        var start = initializer.GetFirstToken().GetPreviousToken().Span.End;
        return declared switch
        {
            VariableDeclaratorSyntax { Parent.Parent: FieldDeclarationSyntax } => new TextChange(TextSpan.FromBounds(start, initializer.Span.End), string.Empty),
            PropertyDeclarationSyntax property when initializer.GetTrailingTrivia().Concat(property.SemicolonToken.LeadingTrivia).All(Syntax.IsBlank) => new TextChange(TextSpan.FromBounds(start, property.SemicolonToken.Span.End), string.Empty),
            _ => null,
        };
    }

    /// <summary><c>Option&lt;T&gt;.None</c> and <c>Option&lt;T&gt;.Some(x)</c>.</summary>
    private void Made(SemanticModel model, OptionGroup group, ITypeSymbol held, MemberAccessExpressionSyntax access)
    {
        var name = access.Name.Identifier.ValueText;
        var type = access.Expression.DescendantNodesAndSelf().OfType<GenericNameSyntax>().First().TypeArgumentList.Arguments[0].ToString() + "?";
        if (Syntax.HoldsComment(access))
        {
            group.Block(access, "holds a comment that would go with it");
        }
        else if (name == "None")
        {
            group.Add(access, [Initializer(access) ?? new TextChange(access.Span, IsTyped(model, access) ? "null" : $"({type})null")]);
        }
        else if (name == "Some" && access.Parent is InvocationExpressionSyntax { ArgumentList.Arguments: [var argument] } call)
        {
            if (argument.DescendantNodes().OfType<GenericNameSyntax>().Where(inner => IsOption(model, inner)).ToArray() is { Length: > 0 } inside)
            {
                foreach (var option in inside.Select(inner => sources.Kernel.OptionOf(model.GetSymbolInfo(inner).Symbol as ITypeSymbol)!).Append(held))
                {
                    Group(option).Block(call, "makes one option inside another");
                }

                return;
            }

            if (!held.IsValueType && MayBeNull(model, argument.Expression))
            {
                group.Block(call, "may be given a null, which an option refuses");
                return;
            }

            if (argument.DescendantNodes().Any(node => node.IsKind(SyntaxKind.DefaultLiteralExpression)))
            {
                group.Block(call, "holds a `default`, which would become `null`");
                return;
            }

            var typed = IsTyped(model, call);
            var bare = typed ? Syntax.TakesAnyExpression(call) : Syntax.IsPrimary(argument.Expression);
            var (before, after) = (typed ? string.Empty : $"({type})", bare ? string.Empty : ")");
            if (Syntax.Unwrap(call, argument.Expression, before + (bare ? string.Empty : "("), after) is { } edits)
            {
                group.Add(call, edits);
            }
            else
            {
                group.Block(call, "holds a comment that would go with it");
            }
        }
        else
        {
            group.Block(access, "uses the option itself");
        }
    }

    private static bool MayBeNull(SemanticModel model, ExpressionSyntax value) =>
        model.GetTypeInfo(value).Nullability.FlowState != NullableFlowState.NotNull ||
        value.DescendantNodesAndSelf().Any(node => node.IsKind(SyntaxKind.SuppressNullableWarningExpression) || node.IsKind(SyntaxKind.DefaultLiteralExpression) || node.IsKind(SyntaxKind.DefaultExpression));

    /// <summary>Whether where the option stands states its type, so that <c>null</c> and the bare value need none.</summary>
    private static bool IsTyped(SemanticModel model, SyntaxNode made) => made.Parent switch
    {
        ConditionalExpressionSyntax or ParenthesizedExpressionSyntax => IsTyped(model, made.Parent),
        SwitchExpressionArmSyntax arm => IsTyped(model, arm.Parent!),
        ReturnStatementSyntax or ArrowExpressionClauseSyntax =>
            made.Ancestors().First(ancestor => ancestor is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax or MemberDeclarationSyntax) is not AnonymousFunctionExpressionSyntax,
        EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax { Type.IsVar: true } } } => false,
        EqualsValueClauseSyntax or AssignmentExpressionSyntax => true,
        ArgumentSyntax { Parent.Parent: { } call } => IsTheOnlyOne(model, call),
        _ => false,
    };

    /// <summary>Whether the call can mean no other method, whatever type its arguments have.</summary>
    private static bool IsTheOnlyOne(SemanticModel model, SyntaxNode call) =>
        model.GetSymbolInfo(call).Symbol is IMethodSymbol { IsGenericMethod: false } && HasOneCandidate(model, call);

    /// <summary>Whether the sources show all that the call may reach; a type from a package's base may bring more.</summary>
    private static bool HasOneCandidate(SemanticModel model, SyntaxNode call) =>
        model.GetMemberGroup(call is InvocationExpressionSyntax invocation ? invocation.Expression : call)
            .Where(member => !member.IsImplicitlyDeclared).ToList() is [var only] && !KernelTypes.HasUnknownBase(only.ContainingType);

    /// <summary>An expression that is an option may be passed on as one, or asked for its value; anything else needs the option itself.</summary>
    private void Use(SemanticModel model, ExpressionSyntax expression)
    {
        var info = model.GetTypeInfo(expression);
        if (IsGivenToUnread(model, expression))
        {
            foreach (var given in sources.Kernel.OptionsIn(info.Type))
            {
                Group(given).Block(expression, "is given to code this command does not read");
            }
        }

        if (info.Type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable && sources.Kernel.OptionOf(nullable.TypeArguments[0]) is { } wrapped)
        {
            Group(wrapped).Block(expression, "may be null beside being an empty option, which one `null` could not tell apart");
            return;
        }

        var held = sources.Kernel.OptionOf(info.Type);
        var target = sources.Kernel.OptionOf(info.ConvertedType);
        if (held is null)
        {
            if (target is not null && info.Type is not null && !SymbolEqualityComparer.Default.Equals(info.Type, target))
            {
                Group(target).Block(expression, "is converted to the option");
            }

            return;
        }

        var group = Group(held);
        if (target is null && info.ConvertedType is not null)
        {
            group.Block(expression, $"is passed on as {info.ConvertedType.ToMinimalDisplayString(model, expression.SpanStart)}");
        }
        else if (expression is ImplicitObjectCreationExpressionSyntax)
        {
            group.Block(expression, "makes the option itself");
        }
        else if (expression.Parent is MemberAccessExpressionSyntax access && access.Expression == expression)
        {
            Member(model, group, held, access);
        }
        else if (expression.Parent is BinaryExpressionSyntax or IsPatternExpressionSyntax or SwitchStatementSyntax or SwitchExpressionSyntax or InterpolationSyntax or CastExpressionSyntax)
        {
            group.Block(expression.Parent, "uses the option itself");
        }
    }

    /// <summary>
    /// Whether the expression is an argument, or what a lambda argument returns, of a call the sources do not resolve: a
    /// package may have an overload for the rewritten type.
    /// </summary>
    private static bool IsGivenToUnread(SemanticModel model, SyntaxNode expression)
    {
        while (true)
        {
            switch (expression.Parent)
            {
                case ParenthesizedExpressionSyntax or LambdaExpressionSyntax:
                    expression = expression.Parent;
                    break;
                case ConditionalExpressionSyntax conditional when conditional.Condition != expression:
                    expression = conditional;
                    break;
                case SwitchExpressionArmSyntax { Parent: { } choice } arm when arm.Expression == expression:
                    expression = choice;
                    break;
                case ReturnStatementSyntax returned when returned.Ancestors().First(ancestor => ancestor is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax or MemberDeclarationSyntax) is AnonymousFunctionExpressionSyntax function:
                    expression = function;
                    break;
                case ArgumentSyntax { Parent.Parent: { } call } when !Syntax.IsNamed(expression) && call is not TupleExpressionSyntax:
                    return model.GetSymbolInfo(call).Symbol is null && !HasOneCandidate(model, call);
                default:
                    return false;
            }
        }
    }

    private void Member(SemanticModel model, OptionGroup group, ITypeSymbol held, MemberAccessExpressionSyntax access)
    {
        var name = access.Name.Identifier.ValueText;
        if (name is not ("HasValue" or "Value"))
        {
            group.Block(access, "uses the option itself");
        }
        else if (KernelTypes.HasUnknownBase(held))
        {
            group.Block(access, $"would read {held.ToMinimalDisplayString(model, access.SpanStart)}, which derives from a type of a package that may have a {name} of its own");
        }
        else if (settled.Add(access) && held.IsReferenceType && !model.LookupSymbols(access.SpanStart, held, name).IsEmpty)
        {
            group.Block(access, $"would read {held.ToMinimalDisplayString(model, access.SpanStart)}'s own {name}");
        }
    }

    /// <summary>The third shape, on an option or on a <c>T?</c> that still answers <c>HasValue</c>.</summary>
    private void Guard(SemanticModel model, MemberAccessExpressionSyntax access)
    {
        var type = model.GetTypeInfo(access.Expression).Type;
        var held = sources.Kernel.OptionOf(type);
        if (held is null && !sources.Kernel.IsOldMemberOfReference(type, model.GetSymbolInfo(access).Symbol))
        {
            if (type is { IsReferenceType: true, TypeKind: not TypeKind.Error } && KernelTypes.HasUnknownBase(type))
            {
                left.Add(Syntax.Left(access, $"`{Syntax.Shown(access)}`: {type.ToMinimalDisplayString(model, access.SpanStart)} derives from a type of a package, which may have a HasValue of its own."));
            }

            return;
        }

        if (access.Parent is not PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.LogicalNotExpression } condition ||
            condition.Parent is not IfStatementSyntax { Else: null } guard || guard.Condition != condition ||
            guard.Parent is not (BlockSyntax or SwitchSectionSyntax) || access.Expression is not IdentifierNameSyntax name ||
            model.GetSymbolInfo(name).Symbol is not { Kind: SymbolKind.Local or SymbolKind.Parameter } symbol)
        {
            return;
        }

        // An earlier guard of the same option has claimed the reads behind it already.
        MemberAccessExpressionSyntax[] reads =
        [
            .. guard.Parent.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Where(read =>
                read.SpanStart > guard.Span.End && read.Name.Identifier.ValueText == "Value" && !settled.Contains(read) && !Syntax.IsNamed(read) &&
                SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(read.Expression).Symbol, symbol)),
        ];
        if (WhyNotMatched(model, guard, symbol, held, reads) is { } reason)
        {
            // An option of this type may still become a T?; the guard then stays, on the old API.
            if (held is null)
            {
                settled.Add(access);
                left.Add(Syntax.Left(access, $"`{Syntax.Shown(access)}`: {reason}"));
            }

            return;
        }

        if (held is null && !reads.All(read => sources.Kernel.IsOldMemberOfReference(type, model.GetSymbolInfo(read).Symbol)))
        {
            settled.Add(access);
            left.Add(Syntax.Left(access, $"`{Syntax.Shown(access)}`: {type!.ToMinimalDisplayString(model, access.SpanStart)} has a Value of its own, so what `{name}.Value` means is not certain."));
            return;
        }

        List<TextChange> edits = [];
        var pattern = "null";
        if (reads.Length > 0)
        {
            var value = names.Take(guard, $"{name.Identifier.ValueText}Value");
            pattern = $"not {{ }} {value}";
            edits.AddRange(reads.Select(read => new TextChange(read.Span, value)));
        }

        edits.Add(new TextChange(condition.Span, $"{name} is {pattern}"));
        settled.Add(access);
        settled.UnionWith(reads);
        if (held is null)
        {
            guards.Add(new RewriteUnit("this guard", [.. edits.Select(edit => (guard.SyntaxTree.FilePath, edit))], IsLocal: true));
        }
        else
        {
            Group(held).Add(guard, edits);
        }
    }

    private static string? WhyNotMatched(SemanticModel model, IfStatementSyntax guard, ISymbol symbol, ITypeSymbol? held, MemberAccessExpressionSyntax[] reads)
    {
        if (Syntax.HoldsComment(guard.Condition) || reads.Any(Syntax.HoldsComment))
        {
            return "holds a comment that would go with it.";
        }

        if (model.AnalyzeControlFlow(guard.Statement) is not { Succeeded: true, EndPointIsReachable: false })
        {
            return $"the guard's body does not leave, so `{symbol.Name}` may still be absent behind it.";
        }

        return Certainty.WhyItMayChange(model, guard, symbol, readOnlyInGuard: false) ?? Certainty.WhyItsReadsDiffer(held, reads);
    }
}
