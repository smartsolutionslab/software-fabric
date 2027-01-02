namespace Fabric.Core.Upgrade;

/// <summary>A package a merge left more than once in one project file, with its entries in the file's order (#1171).</summary>
public sealed record DuplicatePackage(string Path, IReadOnlyList<PackageEntry> Entries);
