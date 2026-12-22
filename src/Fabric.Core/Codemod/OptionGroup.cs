using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Fabric.Core.Codemod;

/// <summary>Every option of one type in the project: the edits that rewrite them all, and the uses that keep them all.</summary>
internal sealed class OptionGroup(string name)
{
    private readonly List<(string Path, TextChange Change)> edits = [];

    private readonly List<OldUse> blocks = [];

    public string Name => name;

    public IReadOnlyList<(string Path, TextChange Change)> Edits => edits;

    public IReadOnlyList<OldUse> Blocks => blocks;

    public void Add(SyntaxNode node, IReadOnlyList<TextChange> changes) => edits.AddRange(changes.Select(change => (node.SyntaxTree.FilePath, change)));

    public void Block(SyntaxNode node, string reason) => blocks.Add(Syntax.Left(node, $"`{Syntax.Shown(node)}` {reason}, so `{name}` stays."));
}
