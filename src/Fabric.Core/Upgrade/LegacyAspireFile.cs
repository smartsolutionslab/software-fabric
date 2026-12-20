namespace Fabric.Core.Upgrade;

/// <summary>
/// A file of the project's own AppHost or test code that uses the API for .NET projects Aspire 17 drops (#900), with
/// what it uses, as <see cref="LegacyAspireCode.Usages"/> labels it.
/// </summary>
public sealed record LegacyAspireFile(string Path, IReadOnlyList<string> Usages);
