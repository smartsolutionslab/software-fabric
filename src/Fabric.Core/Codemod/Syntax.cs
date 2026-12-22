using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Fabric.Core.Codemod;

/// <summary>What the two passes ask of a piece of syntax.</summary>
internal static class Syntax
{
    private const int ShownLength = 80;

    public static OldUse Left(SyntaxNode node, string reason) =>
        new(node.SyntaxTree.FilePath, node.GetLocation().GetLineSpan().StartLinePosition.Line + 1, reason);

    /// <summary>The code as a report quotes it: on one line, cut when long.</summary>
    public static string Shown(SyntaxNode node)
    {
        var text = string.Join(' ', node.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return text.Length > ShownLength ? text[..ShownLength] + "..." : text;
    }

    /// <summary>
    /// The edits that leave only <paramref name="kept"/> of <paramref name="whole"/>, or nothing when a comment would go
    /// with the rest.
    /// </summary>
    public static IReadOnlyList<TextChange>? Unwrap(SyntaxNode whole, SyntaxNode kept, string before = "", string after = "")
    {
        var dropped = whole.DescendantTrivia().Where(trivia => whole.Span.Contains(trivia.Span) && !kept.Span.Contains(trivia.Span));
        return dropped.All(IsBlank)
            ? [new(TextSpan.FromBounds(whole.SpanStart, kept.SpanStart), before), new(TextSpan.FromBounds(kept.Span.End, whole.Span.End), after)]
            : null;
    }

    /// <summary>Whether a comment stands inside the node, not before or behind it.</summary>
    public static bool HoldsComment(SyntaxNode node) =>
        node.DescendantTrivia().Any(trivia => node.Span.Contains(trivia.Span) && !IsBlank(trivia));

    /// <summary>Whether the node is what a <c>nameof</c> names, whose text a rewrite would change.</summary>
    public static bool IsNamed(SyntaxNode node) =>
        node.Parent is ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: "nameof" } } };

    /// <summary>The code of the file that a compilation symbol (<c>#if</c>) switches off, which has no syntax to read.</summary>
    public static IReadOnlyList<SyntaxTrivia> Inactive(SyntaxTree tree) =>
        tree.GetRoot().ContainsDirectives ? [.. tree.GetRoot().DescendantTrivia().Where(trivia => trivia.IsKind(SyntaxKind.DisabledTextTrivia))] : [];

    /// <summary>Whether a compilation symbol decides on some of the code.</summary>
    public static bool DependsOnSymbols(SyntaxNode node) =>
        node.ContainsDirectives && node.DescendantTrivia().Any(trivia => trivia.IsKind(SyntaxKind.IfDirectiveTrivia) || trivia.IsKind(SyntaxKind.DisabledTextTrivia));

    /// <summary>What a using brings, as directives take it behind <c>using</c>.</summary>
    public static string Directive(UsingDirectiveSyntax directive) =>
        (directive.Alias is { } alias ? $"{alias.Name.Identifier.Text} = " : directive.StaticKeyword.IsKind(SyntaxKind.StaticKeyword) ? "static " : string.Empty) + directive.NamespaceOrType;

    public static HashSet<string> Words(string code) =>
        [.. SyntaxFactory.ParseTokens(code).Where(token => token.IsKind(SyntaxKind.IdentifierToken)).Select(token => token.ValueText)];

    /// <summary>
    /// The simple name of what each <paramref name="generic"/> of code that is not read holds, or an empty name for
    /// one that is written without a type.
    /// </summary>
    public static HashSet<string> TypesHeldBy(string generic, string code)
    {
        SyntaxToken[] tokens = [.. SyntaxFactory.ParseTokens(code)];
        HashSet<string> held = [];
        for (var at = 0; at < tokens.Length; at++)
        {
            if (!tokens[at].IsKind(SyntaxKind.IdentifierToken) || tokens[at].ValueText != generic)
            {
                continue;
            }

            var name = string.Empty;
            for (var next = at + 2; at + 1 < tokens.Length && tokens[at + 1].IsKind(SyntaxKind.LessThanToken) && next < tokens.Length; next++)
            {
                if (tokens[next].Kind() is SyntaxKind.LessThanToken or SyntaxKind.GreaterThanToken)
                {
                    break;
                }

                name = tokens[next].Text;
            }

            held.Add(name);
        }

        return held;
    }

    /// <summary>The names other code reaches a declaration by that has the type in its signature; none for a type in a body.</summary>
    public static IEnumerable<string> DeclaredWith(SyntaxNode type)
    {
        foreach (var ancestor in type.Ancestors().TakeWhile(ancestor => ancestor is not (StatementSyntax or ArrowExpressionClauseSyntax)))
        {
            var names = ancestor switch
            {
                ParameterSyntax parameter => [parameter.Identifier],
                VariableDeclarationSyntax variables => variables.Variables.Select(variable => variable.Identifier),
                MemberDeclarationSyntax member => member.ChildTokens().Where(token => token.IsKind(SyntaxKind.IdentifierToken)),
                _ => [],
            };
            foreach (var name in names)
            {
                yield return name.ValueText;
            }

            if (ancestor is MemberDeclarationSyntax)
            {
                yield break;
            }
        }
    }

    /// <summary>Whether any expression may stand where <paramref name="expression"/> stands, without parentheses.</summary>
    public static bool TakesAnyExpression(SyntaxNode expression) => expression.Parent switch
    {
        ReturnStatementSyntax or ArrowExpressionClauseSyntax or ArgumentSyntax or EqualsValueClauseSyntax or SwitchExpressionArmSyntax
            or ParenthesizedExpressionSyntax or YieldStatementSyntax => true,
        LambdaExpressionSyntax lambda => lambda.Body == expression,
        AssignmentExpressionSyntax assignment => assignment.Right == expression,
        ConditionalExpressionSyntax conditional => conditional.Condition != expression,
        _ => false,
    };

    public static bool IsPrimary(ExpressionSyntax expression) =>
        expression is IdentifierNameSyntax or MemberAccessExpressionSyntax or InvocationExpressionSyntax or LiteralExpressionSyntax
            or ElementAccessExpressionSyntax or ParenthesizedExpressionSyntax or ObjectCreationExpressionSyntax or ThisExpressionSyntax;

    /// <summary>Whether neither the sources nor the runtime have anything of the name there.</summary>
    public static bool IsUnknown(SemanticModel model, ExpressionSyntax name) =>
        model.GetSymbolInfo(name) is { Symbol: null, CandidateSymbols.IsEmpty: true } && model.GetTypeInfo(name).Type is null or { TypeKind: TypeKind.Error };

    /// <summary>Whether the statement is, or is a block of, one <c>return</c>.</summary>
    public static bool IsOneReturn(StatementSyntax statement) =>
        statement is ReturnStatementSyntax or BlockSyntax { Statements: [ReturnStatementSyntax] };

    /// <summary>The member or accessor the code belongs to, whose names a new local must not take.</summary>
    public static SyntaxNode MemberOf(SyntaxNode node) =>
        node.Ancestors().FirstOrDefault(ancestor => ancestor is MemberDeclarationSyntax and not GlobalStatementSyntax) ?? node.SyntaxTree.GetRoot();

    /// <summary>Whether the sources show all that the call may reach; a type from a package's base may bring more.</summary>
    public static bool HasOneCandidate(SemanticModel model, SyntaxNode call) =>
        model.GetMemberGroup(call is InvocationExpressionSyntax invocation ? invocation.Expression : call)
            .Where(member => !member.IsImplicitlyDeclared).ToList() is [var only] && !KernelTypes.HasUnknownBase(only.ContainingType);

    /// <summary>
    /// Whether the expression is an argument, or what a lambda argument returns, of a call the sources do not resolve: a
    /// package may have an overload for the rewritten type.
    /// </summary>
    public static bool IsGivenToUnread(SemanticModel model, SyntaxNode expression)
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
                case ArgumentSyntax { Parent.Parent: { } call } when !IsNamed(expression) && call is not TupleExpressionSyntax:
                    return model.GetSymbolInfo(call).Symbol is null && !HasOneCandidate(model, call);
                default:
                    return false;
            }
        }
    }

    public static bool IsBlank(SyntaxTrivia trivia) => trivia.IsKind(SyntaxKind.WhitespaceTrivia) || trivia.IsKind(SyntaxKind.EndOfLineTrivia);
}
