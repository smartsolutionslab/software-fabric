using Fabric.Core.Packs;

namespace Fabric.Core.Rendering;

public sealed record RenderedProject(IReadOnlyList<RenderedFile> Files, IReadOnlyList<string> Errors)
{
    /// <summary>The report-only rules among the files written (ADR-0021), ordered by name.</summary>
    public IReadOnlyList<ReportOnlyRule> ReportOnlyRules { get; init; } = [];
}
