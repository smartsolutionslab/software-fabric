using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Fabric.Core.Codemod;

/// <summary>The old result API in code that a compilation symbol switches off, which has names but no meaning to read.</summary>
internal static class SwitchedOff
{
    private static readonly HashSet<string> Old = ["Success", "Failure", "IsSuccess", "IsFailure", "MapError", "SuccessOutcome", "FailureOutcome", "Outcome"];

    /// <summary>What other types have too: only as a member of something, or as the property a pattern asks for.</summary>
    private static readonly HashSet<string> OldMembers = ["Error", "Match"];

    /// <summary>Whether the code reads as C# by itself: no string or comment in it stays open.</summary>
    public static OldUse? Unreadable(SyntaxTree tree) =>
        Syntax.Inactive(tree).FirstOrDefault(inactive => !Syntax.IsReadable(inactive.ToFullString())) is { SyntaxTree: not null } unreadable
            ? new OldUse(tree.FilePath, Line(tree, unreadable.SpanStart), "code that a compilation symbol switches off here cannot be read, so the file is not read and stays as it is.")
            : null;

    public static IEnumerable<OldUse> OldResults(SyntaxTree tree)
    {
        foreach (var inactive in Syntax.Inactive(tree))
        {
            var tokens = Syntax.Tokens(inactive.ToFullString());
            for (var at = 0; at < tokens.Count; at++)
            {
                var name = tokens[at].Token.ValueText;
                if (tokens[at].Token.IsKind(SyntaxKind.IdentifierToken) && (Old.Contains(name) || (OldMembers.Contains(name) && IsMember(tokens, at))))
                {
                    yield return new OldUse(tree.FilePath, Line(tree, inactive.FullSpan.Start + tokens[at].Start), $"`{name}` may be the old API; a compilation symbol switches off the code here, so it is not read.");
                }
            }
        }
    }

    private static bool IsMember(IReadOnlyList<(SyntaxToken Token, int Start)> tokens, int at) =>
        (at > 0 && tokens[at - 1].Token.IsKind(SyntaxKind.DotToken)) || (at + 1 < tokens.Count && tokens[at + 1].Token.IsKind(SyntaxKind.ColonToken));

    private static int Line(SyntaxTree tree, int position) => tree.GetText().Lines.GetLineFromPosition(position).LineNumber + 1;
}
