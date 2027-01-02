namespace Fabric.Core.Upgrade;

/// <summary>A package a project file lists, and where: <c>PackageVersion</c> or <c>PackageReference</c>, with its other attributes.</summary>
/// <param name="Item">The MSBuild item that lists it.</param>
/// <param name="Package">The package's identifier, as the entry writes it.</param>
/// <param name="Metadata">Its version and everything else the entry says, as <c>name=value</c>, in the order of their names.</param>
/// <param name="Conditions">The conditions it stands under, the outermost first; empty when it always counts.</param>
/// <param name="Line">Its line in the merged file, conflict markers included.</param>
/// <param name="Conflict">Which conflict it, or a condition around it, stands in; 0 when it reads the same however conflicts are resolved.</param>
/// <param name="FromTheirs">Whether it reads like this on the merged-in side of that conflict.</param>
public sealed record PackageEntry(
    string Item,
    string Package,
    string Metadata,
    IReadOnlyList<string> Conditions,
    int Line,
    int Conflict,
    bool FromTheirs)
{
    /// <summary>The other packages the same entry lists, as in <c>Include="Npgsql;MailKit"</c>.</summary>
    public IReadOnlyList<string> ListedWith { get; init; } = [];
}
