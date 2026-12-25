using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Fabric.Core.Codemod;

/// <summary>
/// The two shapes of code written for <c>typed-outcomes</c>: <c>return Success(x)</c> becomes <c>return x</c>, and
/// <c>if (r.IsFailure) return Failure(r.Error)</c> becomes <c>if (r is ApiError error) return error</c>.
/// </summary>
internal sealed class ResultPlan
{
    private static readonly string[] OldMembers = ["IsFailure", "IsSuccess", "Error", "Match", "MapError"];

    private readonly SourceSet sources;

    private readonly SemanticModel model;

    private readonly SyntaxNode root;

    private readonly FreeNames names = new();

    private readonly List<TextChange> edits = [];

    private readonly List<OldUse> left = [];

    private readonly HashSet<SyntaxNode> settled = [];

    private readonly Lazy<string?> unreadStatic;

    private ResultPlan(SourceSet sources, SyntaxTree tree)
    {
        unreadStatic = new(() => sources.UnreadStatic(tree));
        this.sources = sources;
        model = sources.Model(tree);
        root = tree.GetRoot();
    }

    public static RewritePlan Of(SourceSet sources)
    {
        List<RewriteUnit> units = [];
        List<OldUse> left = [];
        left.AddRange(sources.Trees.Where(tree => sources.Unread.ContainsKey(tree.FilePath) && (UsingScopes.MayUseOldApi(tree) || SwitchedOff.Unreadable(tree) is not null)).Select(tree => sources.Unread[tree.FilePath]));
        foreach (var (path, plan, failure) in sources.Trees.Where(sources.IsEditable).AsParallel().AsOrdered().Select(tree => Read(sources, tree)))
        {
            if (failure is not null)
            {
                left.Add(failure);
                continue;
            }

            left.AddRange(plan!.left);
            left.AddRange(SwitchedOff.OldResults(sources.Tree(path)));
            if (plan.edits.Count > 0)
            {
                units.Add(new RewriteUnit("this file's results", [.. plan.edits.Select(edit => (path, edit))], IsLocal: true));
            }
        }

        return new RewritePlan(units, left);
    }

    private static (string Path, ResultPlan? Plan, OldUse? Failure) Read(SourceSet sources, SyntaxTree tree)
    {
        ResultPlan? plan = null;
        var failure = sources.Attempt(tree.FilePath, () =>
        {
            plan = new ResultPlan(sources, tree);
            plan.Asserted();
            plan.Failures();
            plan.Outcomes();
            plan.Members();
        });
        return (tree.FilePath, plan, failure);
    }

    private void Asserted()
    {
        var assertions = new Assertions(sources, model);
        foreach (var access in root.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Where(access => access.Name.Identifier.ValueText is "IsSuccess" or "IsFailure"))
        {
            if (assertions.On(access) is { } changes)
            {
                settled.Add(access);
                edits.AddRange(changes);
            }
        }
    }

    private void Failures()
    {
        foreach (var access in root.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Where(access => access.Name.Identifier.ValueText == "IsFailure" && !settled.Contains(access)))
        {
            if (sources.Kernel.ResultOf(model.GetTypeInfo(access.Expression).Type) is not var (value, error))
            {
                continue;
            }

            settled.Add(access);
            if (access.Parent is not IfStatementSyntax { Else: null } guard || guard.Condition != access ||
                access.Expression is not IdentifierNameSyntax name || !Syntax.IsOneReturn(guard.Statement) ||
                model.GetSymbolInfo(name).Symbol is not { Kind: SymbolKind.Local or SymbolKind.Parameter } symbol)
            {
                left.Add(Syntax.Left(access, $"`{Syntax.Shown(access)}` is not `if (result.IsFailure) return ...;` on a local or parameter; match the error with `is` or `switch`."));
                continue;
            }

            // A Result<T> asks the same question itself, so only one that names its error may know better.
            if (sources.Kernel.NamesItsError(model.GetTypeInfo(access.Expression).Type) ? !sources.AreApart(value, error) : !sources.AreDistinct(value, error))
            {
                left.Add(Syntax.Left(access, $"`{Syntax.Shown(access)}`: `{Syntax.Shown(name)} is {error.ToMinimalDisplayString(model, access.SpanStart)}` could be either case, since a {value.ToMinimalDisplayString(model, access.SpanStart)} may be one too."));
                continue;
            }

            // An outer guard whose return holds this one has claimed the reads in it already.
            MemberAccessExpressionSyntax[] reads =
            [
                .. guard.Statement.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Where(read =>
                    read.Name.Identifier.ValueText == "Error" && !settled.Contains(read) && !Syntax.IsNamed(read) &&
                    SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(read.Expression).Symbol, symbol)),
            ];
            if (Syntax.HoldsComment(access) || reads.Any(Syntax.HoldsComment))
            {
                left.Add(Syntax.Left(access, $"`{Syntax.Shown(access)}` holds a comment that would go with it."));
                continue;
            }

            if (reads.Length > 0 && (Certainty.WhyItMayChange(model, guard, symbol, readOnlyInGuard: true) ?? Certainty.WhyItsReadsDiffer(error, reads)) is { } reason)
            {
                left.Add(Syntax.Left(access, $"`{Syntax.Shown(access)}`: {reason}"));
                continue;
            }

            MatchFailure(access, name, reads, error);
        }
    }

    private void MatchFailure(MemberAccessExpressionSyntax condition, IdentifierNameSyntax result, MemberAccessExpressionSyntax[] reads, ITypeSymbol error)
    {
        var pattern = $"{result.Identifier.Text} is {sources.Name(model, error, condition.SpanStart)}";
        if (reads.Length > 0)
        {
            var name = names.Take(condition, "error", $"{result.Identifier.ValueText}Error");
            pattern += $" {name}";
            edits.AddRange(reads.Select(read => new TextChange(read.Span, name)));
            settled.UnionWith(reads);
        }

        edits.Add(new TextChange(condition.Span, pattern));
    }

    private void Outcomes()
    {
        foreach (var call in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            var method = model.GetSymbolInfo(call).Symbol as IMethodSymbol;
            var spelledOut = sources.Kernel.IsResultFactory(method);
            if (!spelledOut && !sources.Kernel.IsOutcome(method))
            {
                continue;
            }

            settled.Add(call.Expression);
            var argument = call.ArgumentList.Arguments[0].Expression;
            var reason = WhyNotMeant(call) ?? (spelledOut ? WhyNotConverted(call, method!, argument) : WhyNotItsArgument(call, method!, argument));
            if (reason is null && Syntax.Unwrap(call, argument) is { } unwrapped)
            {
                edits.AddRange(unwrapped);
            }
            else
            {
                left.Add(Syntax.Left(call, $"`{Syntax.Shown(call)}` {reason ?? "holds a comment that would go with it."}"));
            }
        }
    }

    /// <summary>A name alone may also be a member of what is not read, which then comes first or fits better.</summary>
    private string? WhyNotMeant(InvocationExpressionSyntax call)
    {
        if (call.Expression is not SimpleNameSyntax)
        {
            return null;
        }

        return call.Ancestors().OfType<TypeDeclarationSyntax>().Any(type => model.GetDeclaredSymbol(type) is { } declared && KernelTypes.HasUnknownBase(declared))
            ? "may be a member of a type of a package that this class derives from."
            : unreadStatic.Value is { } type ? $"may be a member of {type}, which this command does not read." : null;
    }

    /// <summary><c>Success(x)</c> gives back <c>x</c>, so <c>x</c> stands for it anywhere, if it has a type without the call.</summary>
    private string? WhyNotItsArgument(InvocationExpressionSyntax call, IMethodSymbol method, ExpressionSyntax argument)
    {
        if (model.GetTypeInfo(argument).Type is not { } type || argument is ImplicitObjectCreationExpressionSyntax || argument.IsKind(SyntaxKind.DefaultLiteralExpression))
        {
            return "gives its value a type; it has no type of its own.";
        }

        var stated = method.Parameters[0].Type;
        if (call.Expression.DescendantNodesAndSelf().OfType<GenericNameSyntax>().Any() && !SymbolEqualityComparer.Default.Equals(type, stated) && !IsTheSameCase(call, type, stated))
        {
            return $"gives its value the type {stated.ToMinimalDisplayString(model, call.SpanStart)}.";
        }

        return !Syntax.TakesAnyExpression(call) ? "is not returned, passed or assigned."
            : IsUntypedChoice(call, argument) ? "is a choice of a `?:` or `switch` that has no type stated for it, so its own type may count."
            : null;
    }

    /// <summary>
    /// Whether the call is one of the choices of a <c>?:</c> or <c>switch</c> whose type the choices themselves decide:
    /// <c>b ? Success(1) : (byte)2</c> is an <c>int</c>, <c>b ? 1 : (byte)2</c> a <c>byte</c>. An <c>object</c> shows which.
    /// </summary>
    private bool IsUntypedChoice(ExpressionSyntax call, ExpressionSyntax argument)
    {
        SyntaxNode whole = call;
        var isChoice = false;
        while (whole.Parent is ConditionalExpressionSyntax or ParenthesizedExpressionSyntax or SwitchExpressionArmSyntax)
        {
            isChoice |= whole.Parent is not ParenthesizedExpressionSyntax;
            whole = whole.Parent is SwitchExpressionArmSyntax arm ? arm.Parent! : whole.Parent;
        }

        if (!isChoice)
        {
            return false;
        }

        var stated = Stated(whole);
        return stated is null ||
            (stated is { SpecialType: SpecialType.System_Object or SpecialType.System_ValueType } or { TypeKind: TypeKind.Dynamic or TypeKind.Interface or TypeKind.TypeParameter } && model.GetConstantValue(argument).HasValue);
    }

    /// <summary>The type written for the place an expression goes to, if one is.</summary>
    private ITypeSymbol? Stated(SyntaxNode expression) => expression.Parent switch
    {
        EqualsValueClauseSyntax { Parent.Parent: VariableDeclarationSyntax declaration } => declaration.Type.IsVar ? null : model.GetTypeInfo(declaration.Type).Type,
        EqualsValueClauseSyntax { Parent: PropertyDeclarationSyntax property } => model.GetTypeInfo(property.Type).Type,
        AssignmentExpressionSyntax assignment => model.GetSymbolInfo(assignment.Left).Symbol is IDiscardSymbol ? null : model.GetTypeInfo(assignment.Left).Type,
        ArgumentSyntax { Parent.Parent: { } called } when model.GetSymbolInfo(called).Symbol is IMethodSymbol method && !IsInferred(method, called) => model.GetTypeInfo(expression).ConvertedType,
        _ => Returned(expression),
    };

    private static bool IsInferred(IMethodSymbol method, SyntaxNode called) =>
        method.IsGenericMethod && called is InvocationExpressionSyntax { Expression: var name } && (name as MemberAccessExpressionSyntax)?.Name is not GenericNameSyntax && name is not GenericNameSyntax;

    /// <summary>
    /// Whether a value of its own type becomes the same case of the result a method returns as one of the type the call
    /// gives it. Anywhere else, the type given may choose an overload or infer a type.
    /// </summary>
    private bool IsTheSameCase(SyntaxNode call, ITypeSymbol own, ITypeSymbol given) =>
        Returned(call) is { } returned && sources.Kernel.ResultOf(returned) is var (value, error) && sources.AreDistinct(value, error) &&
        sources.IsOne(own, given) && sources.IsOne(given, value) != sources.IsOne(given, error) &&
        sources.IsOne(own, value) == sources.IsOne(given, value) && sources.IsOne(own, error) == sources.IsOne(given, error);

    /// <summary><c>Result&lt;T, TError&gt;.Success(x)</c> has the result's type, so <c>x</c> stands for it only where that type is stated.</summary>
    private string? WhyNotConverted(InvocationExpressionSyntax call, IMethodSymbol method, ExpressionSyntax argument)
    {
        if (!SymbolEqualityComparer.Default.Equals(Returned(call), method.ContainingType))
        {
            return "is not returned from a method that states the same result type.";
        }

        var (value, error) = sources.Kernel.ResultOf(method.ContainingType)!.Value;
        if (model.GetTypeInfo(argument).Type is not { TypeKind: not TypeKind.Error } type || argument is ImplicitObjectCreationExpressionSyntax || argument.IsKind(SyntaxKind.DefaultLiteralExpression))
        {
            return "gives its value a type; it has no type of its own.";
        }

        var (own, other) = method.Name == "Success" ? (value, error) : (error, value);
        return sources.IsOne(type, own) && sources.AreDistinct(value, error) && !sources.IsOne(type, other)
            ? null
            : "holds a value that could be either case of the result.";
    }

    /// <summary>The type stated by the method, accessor or local function that returns the expression, awaited or not.</summary>
    private ITypeSymbol? Returned(SyntaxNode expression)
    {
        while (expression.Parent is ConditionalExpressionSyntax or ParenthesizedExpressionSyntax or SwitchExpressionArmSyntax or SwitchExpressionSyntax && Syntax.TakesAnyExpression(expression))
        {
            expression = expression.Parent is SwitchExpressionArmSyntax arm ? arm.Parent! : expression.Parent;
        }

        if (expression.Parent is not (ReturnStatementSyntax or ArrowExpressionClauseSyntax) ||
            expression.Ancestors().FirstOrDefault(ancestor => ancestor is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax or MemberDeclarationSyntax or AccessorDeclarationSyntax) is AnonymousFunctionExpressionSyntax)
        {
            return null;
        }

        return model.GetEnclosingSymbol(expression.SpanStart) switch
        {
            IMethodSymbol { IsAsync: true, ReturnType: INamedTypeSymbol { TypeArguments: [var awaited] } } => awaited,
            IMethodSymbol method => method.ReturnType,
            _ => null,
        };
    }

    /// <summary>What else of the old API is used of a result, called or not: named, never rewritten.</summary>
    private void Members()
    {
        foreach (var name in root.DescendantNodes().OfType<SimpleNameSyntax>())
        {
            var text = name.Identifier.ValueText;
            ExpressionSyntax use = name.Parent switch
            {
                MemberAccessExpressionSyntax access when access.Name == name => access,
                MemberBindingExpressionSyntax binding => binding,
                QualifiedNameSyntax qualified when qualified.Right == name => qualified,
                _ => name,
            };
            if (settled.Contains(use))
            {
                continue;
            }

            if (IsMemberOfResult(use, text))
            {
                left.Add(Syntax.Left(use, $"`{Syntax.Shown(use)}` is the old API; match the result with `is` or `switch`."));
            }
            else if (text is "Success" or "Failure" && Meanings(name).Any(method => sources.Kernel.IsOutcome(method) || sources.Kernel.IsResultFactory(method)))
            {
                left.Add(Syntax.Left(use, $"`{Syntax.Shown(use)}` is the old API; the value or the error converts into the result by itself."));
            }
            else if (IsOldType(name, use) && Syntax.IsUnknown(model, name))
            {
                left.Add(Syntax.Left(use, $"`{Syntax.Shown(use)}` is a type of the old API that is no longer there; match the result with `is` or `switch`."));
            }
        }
    }

    private bool IsMemberOfResult(ExpressionSyntax use, string name) => use switch
    {
        MemberAccessExpressionSyntax access =>
            (OldMembers.Contains(name) || (name == "Value" && (ReadsTypedValue(access) || (KnownTypes.IsHidden(model, access.Expression) && sources.Kernel.NamesItsError(KnownTypes.Of(model, access.Expression)))))) && sources.Kernel.ResultOf(KnownTypes.Of(model, access.Expression)) is not null,
        MemberBindingExpressionSyntax binding =>
            OldMembers.Append("Value").Contains(name) && model.GetSymbolInfo(binding).Symbol is { } member && sources.Kernel.IsOldMemberOfResult(member) && ReadsTypedValue(binding),
        _ => false,
    };

    /// <summary>The methods a name may stand for, also where its arguments are not read or it is not called.</summary>
    private IEnumerable<IMethodSymbol> Meanings(SimpleNameSyntax name)
    {
        var info = model.GetSymbolInfo(name);
        return info.CandidateSymbols.Append(info.Symbol).Concat(model.GetMemberGroup(name)).OfType<IMethodSymbol>();
    }

    private static bool IsOldType(SimpleNameSyntax name, ExpressionSyntax use) => name switch
    {
        GenericNameSyntax { Identifier.ValueText: "SuccessOutcome" or "FailureOutcome", Arity: 1 } => true,
        IdentifierNameSyntax { Identifier.ValueText: "Outcome" } => use.Parent is UsingDirectiveSyntax or MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Success" or "Failure" },
        _ => false,
    };

    /// <summary>A union's own <c>Value</c> is an <c>object?</c>; one of the success's type is the old API's.</summary>
    private bool ReadsTypedValue(ExpressionSyntax access) =>
        model.GetSymbolInfo(access).Symbol is not IPropertySymbol { Name: "Value", Type.SpecialType: SpecialType.System_Object } and not null;
}
