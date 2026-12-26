using Fabric.Core.Generation;

namespace Fabric.Core.Upgrade;

/// <summary>
/// The refusal every command that works on a generated project shares (ADR-0016 D4): a project a newer fabric wrote needs
/// that version or a later one, since this one cannot know what the newer one wrote and would take the project back.
/// </summary>
internal static class NewerFabric
{
    /// <summary>Why the project is refused, or <c>null</c> when no newer fabric wrote it.</summary>
    public static string? Refusal(FabricRecord record) =>
        record.Generator is { } newer && Releases.IsNewer(newer, GeneratorVersion.Current)
            ? $"{FabricFile.FileName} was written by fabric {newer}, newer than this fabric {GeneratorVersion.Current}; " +
              $"install fabric {newer} or later (ADR-0016 D4)."
            : null;
}
