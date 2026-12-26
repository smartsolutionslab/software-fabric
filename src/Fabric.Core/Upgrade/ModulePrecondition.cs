using Fabric.Core.Generation;

namespace Fabric.Core.Upgrade;

/// <summary>
/// What every <c>add-module</c> asks of the project, whether it creates files only or merges (ADR-0005, amended
/// 2026-12-26): that this fabric wrote it. <c>fabric.yaml</c> records one version for the whole project (ADR-0016 D5), so a
/// module from another one would make the next upgrade take files that were never written as already there.
/// </summary>
public static class ModulePrecondition
{
    /// <summary>Why <c>add-module</c> refuses the project, or <c>null</c> when this fabric wrote it.</summary>
    public static string? NotThisFabric(FabricRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        if (record.Generator == GeneratorVersion.Current)
        {
            return null;
        }

        if (record.Generator is { } newer && Releases.IsNewer(newer, GeneratorVersion.Current))
        {
            return $"{FabricFile.FileName} was written by fabric {newer}, newer than this fabric {GeneratorVersion.Current}; " +
                $"install fabric {newer} or later (ADR-0016 D4).";
        }

        var writer = record.Generator is { } version ? $"was written by fabric {version}" : "records no generator version";
        return $"{FabricFile.FileName} {writer}, not this fabric {GeneratorVersion.Current}; run fabric upgrade first, so that " +
            "one version wrote the whole project, the new module included (ADR-0005).";
    }
}
