using Fabric.Core.Catalog;
using Fabric.Core.Generation;
using Fabric.Core.Packs;
using Fabric.Core.Upgrade;

namespace Fabric.Core.Codemod;

/// <summary>
/// <c>fabric codemod</c> (ADR-0016 C5, O5): rewrites a project's own code from the API of <c>typed-outcomes</c> and
/// <c>option</c> to <c>union</c> and <c>nullable</c>, once <c>fabric change</c> has moved it there. A command of its own, so
/// that its diff can be reviewed alone; nothing is committed. Every check runs before a file is touched.
/// </summary>
public static class ProjectCodemod
{
    public static UpgradeResult Run(string projectDirectory, CatalogModel catalog, IReadOnlyDictionary<string, PackManifest> packs)
    {
        ArgumentNullException.ThrowIfNull(projectDirectory);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(packs);

        var fabricYamlPath = Path.Combine(projectDirectory, FabricFile.FileName);
        if (!File.Exists(fabricYamlPath))
        {
            return Failure($"no {FabricFile.FileName} in {projectDirectory}; run codemod in a generated project or pass --project.");
        }

        FabricRecord record;
        using (var reader = File.OpenText(fabricYamlPath))
        {
            record = FabricFile.Read(reader, fabricYamlPath);
        }

        var results = Records(record, "backend.result-style", "union");
        var absence = Records(record, "backend.absence", "nullable");
        if (!results && !absence)
        {
            return Failure(
                $"{FabricFile.FileName} records neither backend.result-style=union nor backend.absence=nullable, the choices this command moves " +
                "code to; fabric 0.13.0 alone changes a project to them, and its codemod moves the code (ADR-0016 C5).");
        }

        var (repository, gitError) = GitRepository.Open(projectDirectory);
        if (repository is null)
        {
            return Failure(gitError!);
        }

        if (NewerFabric.Refusal(record) is { } refusal)
        {
            return Failure(refusal);
        }

        if (record.Generator != GeneratorVersion.Current || record.Catalog != catalog.Hash)
        {
            return Failure(
                $"{FabricFile.FileName} was written by fabric {record.Generator ?? "without a version"} with catalog {record.Catalog ?? "none"}, not by this " +
                $"fabric {GeneratorVersion.Current} with catalog {catalog.Hash}; run fabric upgrade first, so that the files fabric wrote are told from the project's own. " +
                "Fabric 0.14.0 removed the API this command rewrites: move the code of a project fabric 0.13.0 wrote before that upgrade, with the codemod of fabric 0.13.0 (ADR-0016 C5).");
        }

        if (!File.Exists(Path.Combine(projectDirectory, OldApi.Results)) && !File.Exists(Path.Combine(projectDirectory, OldApi.Absence)))
        {
            return Failure(
                $"{record.Name} has neither {OldApi.Results} nor {OldApi.Absence}, the old API that tells what the project's code means: fabric {OldApi.RemovedIn} " +
                "removed it. If the code still uses it, go back to the commit before the upgrade, run the codemod of fabric 0.13.0 there, then upgrade (ADR-0016 C5).");
        }

        var generated = Generator.Regenerate(catalog, packs, record);
        if (generated.Errors.Count > 0)
        {
            return new UpgradeResult(null, [$"{FabricFile.FileName} cannot be generated:", .. generated.Errors]);
        }

        var sources = ProjectSources.Read(repository, projectDirectory, generated.Files);
        var rewriting = OldApiRewriter.Rewrite(new RewriteRequest(record.RootNamespace, sources.GlobalUsings, sources.Files, results, absence) { Assertions = Assertions(record) });
        foreach (var file in rewriting.Changed)
        {
            sources.Write(file);
        }

        return new UpgradeResult(CodemodSummary.Write(record.Name, rewriting), []);
    }

    private static bool Records(FabricRecord record, string dimension, string option) =>
        record.Choices.Project.TryGetValue(dimension, out var values) && values is [var value] && value == option;

    private static string? Assertions(FabricRecord record) =>
        record.Choices.Project.TryGetValue("backend.test.assertions", out var values) && values is [var library] ? library : null;

    private static UpgradeResult Failure(string error) => new(null, [error]);
}
