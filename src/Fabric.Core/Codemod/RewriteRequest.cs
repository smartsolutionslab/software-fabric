namespace Fabric.Core.Codemod;

/// <summary>What to rewrite: the project's sources, and which of the two old APIs its choices replaced (ADR-0016 C5).</summary>
/// <param name="RootNamespace">The namespace whose <c>Kernel</c> declares the results and the option.</param>
/// <param name="GlobalUsings">The project's own global usings, as <c>using</c> directives take them (<c>Shop.Kernel</c>, <c>static Shop.Kernel.X</c>).</param>
/// <param name="Results">Whether the project's result style is <c>union</c>.</param>
/// <param name="Absence">Whether the project's absence is <c>nullable</c>.</param>
public sealed record RewriteRequest(
    string RootNamespace,
    IReadOnlyList<string> GlobalUsings,
    IReadOnlyList<SourceFile> Files,
    bool Results,
    bool Absence)
{
    /// <summary>The option of <c>backend.test.assertions</c> the project's tests assert with, or nothing to leave them.</summary>
    public string? Assertions { get; init; }
}
