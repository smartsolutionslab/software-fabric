namespace Fabric.Core.Codemod;

/// <summary>
/// The Kernel's files of the API of <c>typed-outcomes</c> and <c>option</c> that fabric 0.13.0 alone wrote with
/// <c>union</c> and <c>nullable</c> (ADR-0016 C5). They tell what a use of that API means; 0.14.0 removed them.
/// </summary>
internal static class OldApi
{
    public const string Results = "src/Kernel/ResultTransition.cs";

    public const string Absence = "src/Kernel/Option.cs";

    /// <summary>The fabric that removed the files.</summary>
    public const string RemovedIn = "0.14.0";
}
