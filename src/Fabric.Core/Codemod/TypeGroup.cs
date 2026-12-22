using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Fabric.Core.Codemod;

/// <summary>Every option of one type in the project, or every result of one that names <c>ApiError</c>: the edits that rewrite them all, and the uses that keep them all.</summary>
internal sealed class TypeGroup(string name)
{
    private readonly List<(string Path, TextChange Change)> edits = [];

    private readonly List<OldUse> blocks = [];

    public string Name => name;

    public IReadOnlyList<(string Path, TextChange Change)> Edits => edits;

    /// <summary>The names of what is declared with the type, by which code reaches it without naming it.</summary>
    public HashSet<string> Declared { get; } = [];

    public IReadOnlyList<OldUse> Blocks => blocks;

    public void Add(SyntaxNode node, IReadOnlyList<TextChange> changes) => edits.AddRange(changes.Select(change => (node.SyntaxTree.FilePath, change)));

    /// <summary>Keeps them for the sake of code that is switched off.</summary>
    public void Block(SyntaxTrivia inactive)
    {
        var line = inactive.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
        blocks.Add(new OldUse(inactive.SyntaxTree!.FilePath, line, $"code that a compilation symbol switches off here may use the type, so `{name}` stays."));
    }

    /// <summary>Keeps them for the sake of a file that is not read.</summary>
    public void Block(OldUse unread) => blocks.Add(unread with { Reason = $"{unread.Reason} It may use the type, so `{name}` stays." });

    public void Block(SyntaxNode node, string reason) => blocks.Add(Syntax.Left(node, $"`{Syntax.Shown(node)}` {reason}, so `{name}` stays."));
}
