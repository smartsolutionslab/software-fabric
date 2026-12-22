using Microsoft.CodeAnalysis.Text;

namespace Fabric.Core.Codemod;

/// <summary>Edits that are made together or not at all.</summary>
/// <param name="Name">What the unit rewrites, as a report names it.</param>
internal sealed record RewriteUnit(string Name, IReadOnlyList<(string Path, TextChange Change)> Edits);
