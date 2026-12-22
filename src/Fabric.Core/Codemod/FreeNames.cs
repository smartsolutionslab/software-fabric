using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Fabric.Core.Codemod;

/// <summary>Names for new locals that nothing in the member they are declared in uses yet.</summary>
internal sealed class FreeNames
{
    private readonly Dictionary<SyntaxNode, HashSet<string>> used = [];

    /// <summary>The first of <paramref name="names"/> that is free there, or the last one with the lowest free number behind it.</summary>
    public string Take(SyntaxNode place, params string[] names)
    {
        var member = Syntax.MemberOf(place);
        if (!used.TryGetValue(member, out var taken))
        {
            taken = [.. member.DescendantTokens().Where(token => token.IsKind(SyntaxKind.IdentifierToken)).Select(token => token.ValueText)];
            taken.UnionWith(Syntax.Inactive(place.SyntaxTree).SelectMany(trivia => SyntaxFactory.ParseTokens(trivia.ToFullString())).Select(token => token.ValueText));
            used.Add(member, taken);
        }

        var numbered = Enumerable.Range(2, int.MaxValue - 2).Select(number => $"{names[^1]}{number}");
        return names.Concat(numbered).First(taken.Add);
    }
}
