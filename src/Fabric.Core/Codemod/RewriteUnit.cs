using Microsoft.CodeAnalysis.Text;

namespace Fabric.Core.Codemod;

/// <summary>Edits that are made together or not at all.</summary>
/// <param name="Name">What the unit rewrites, as a report names it.</param>
/// <param name="IsLocal">Whether every edit is in the bodies of one file, where no other file can notice it.</param>
internal sealed record RewriteUnit(string Name, IReadOnlyList<(string Path, TextChange Change)> Edits, bool IsLocal)
{
    /// <summary>What tells the unit from others while the sources change.</summary>
    public string Key => IsLocal ? $"{Name} {Edits[0].Path}" : Name;
}
