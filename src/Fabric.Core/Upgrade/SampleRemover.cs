using Fabric.Core.Catalog;
using Fabric.Core.Choices;
using Fabric.Core.Generation;
using Fabric.Core.Packs;

namespace Fabric.Core.Upgrade;

/// <summary>
/// <c>fabric remove-sample</c> (ADR-0029): records in <c>fabric.yaml</c> that a module removed a sample, and three-way
/// merges what this fabric writes with that record into the project, with what it writes without it as the merge base, as
/// <c>fabric change</c> merges a choice (ADR-0016 C3). Every check runs before the project is touched.
/// </summary>
public static class SampleRemover
{
    public static UpgradeResult Remove(
        string projectDirectory,
        string module,
        string sample,
        bool keepMigration,
        CatalogModel catalog,
        IReadOnlyDictionary<string, PackManifest> packs)
    {
        ArgumentNullException.ThrowIfNull(projectDirectory);
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(sample);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(packs);

        var fabricYamlPath = Path.Combine(projectDirectory, FabricFile.FileName);
        if (!File.Exists(fabricYamlPath))
        {
            return Failure([$"no {FabricFile.FileName} in {projectDirectory}; run remove-sample in a generated project or pass --project."]);
        }

        FabricRecord record;
        using (var reader = File.OpenText(fabricYamlPath))
        {
            record = FabricFile.Read(reader, fabricYamlPath);
        }

        if (!record.Choices.Modules.ContainsKey(module))
        {
            return Failure([$"{FabricFile.FileName} records no module {module}; fabric remove-sample removes a sample from a module the project has."]);
        }

        if (record.Choices.SamplesRemovedFrom(module).Contains(sample))
        {
            return Failure([$"{FabricFile.FileName} already records that module {module} removed the sample {sample}; there is nothing to remove."]);
        }

        var (repository, gitError) = GitRepository.Open(projectDirectory);
        if (repository is null)
        {
            return Failure([gitError!]);
        }

        if (GeneratedMerge.NotThisFabric(record, catalog, "fabric remove-sample", "the removed sample") is { } refusal)
        {
            return Failure([refusal]);
        }

        var baseGeneration = Generator.Regenerate(catalog, packs, record);
        if (baseGeneration.Errors.Count > 0)
        {
            return Failure([$"fabric {GeneratorVersion.Current} cannot regenerate {FabricFile.FileName}:", .. baseGeneration.Errors]);
        }

        var written = baseGeneration.Files.ToDictionary(file => file.Path, file => file.Content, StringComparer.Ordinal);
        List<ComposedFile> sampleFiles = [.. Composer.SampleFiles(catalog, packs, record.Choices, module).Where(file => written.ContainsKey(file.Target))];
        if (!sampleFiles.Any(file => file.File.Sample == sample))
        {
            var samples = string.Join(", ", sampleFiles.Select(file => file.File.Sample).Distinct().Order(StringComparer.Ordinal));
            return Failure([$"module {module} has no sample {sample}; it has {(samples.Length == 0 ? "none" : samples)}."]);
        }

        List<string> migration = [.. sampleFiles.Where(file => file.File.Sample == sample && file.File.SampleMigration).Select(file => file.Target)];
        if (keepMigration && migration.Count == 0)
        {
            return Failure([$"the sample {sample} has no migration to keep; leave out --keep-migration."]);
        }

        var theirs = Generator.Regenerate(catalog, packs, record with { Choices = Without(record.Choices, module, sample) });
        if (theirs.Errors.Count > 0)
        {
            return Failure([$"{FabricFile.FileName} without {module}'s sample {sample} cannot be generated:", .. theirs.Errors]);
        }

        // A kept file is in neither tree, so the merge leaves the project's as it is, and so does every later upgrade.
        var (asWritten, own) = Migrations(repository, projectDirectory, migration, written);
        var kept = keepMigration || own ? migration.ToHashSet(StringComparer.Ordinal) : [];
        var (outcome, mergeError) = GeneratedMerge.Merge(
            repository,
            record.Name,
            [.. baseGeneration.Files.Where(file => !kept.Contains(file.Path))],
            theirs.Files,
            ("project", $"with {sample}", $"remove-sample {module} {sample}"));
        if (outcome is null)
        {
            return Failure([mergeError!]);
        }

        var summary = UpgradeSummary.WriteRemovedSample(
            record.Name,
            module,
            sample,
            outcome,
            theirs.Files.Any(file => file.Path == UpgradeSummary.OpenApiDocument),
            theirs.Files.Any(file => file.Path == UpgradeSummary.BaseApi),
            MigrationNotes(asWritten, keepMigration, own));
        return new UpgradeResult(summary, [])
        {
            Experimental = theirs.Experimental,
        };
    }

    private static ProjectChoices Without(ProjectChoices choices, string module, string sample) => choices with
    {
        RemovedSamples = new Dictionary<string, IReadOnlyList<string>>(choices.RemovedSamples)
        {
            [module] = [.. choices.SamplesRemovedFrom(module), sample],
        },
    };

    /// <summary>
    /// What the project has where the sample's migration goes: files of the sample's as fabric wrote them (<c>AsWritten</c>),
    /// and files of its own or the sample's it changed (<c>Own</c>), such as the snapshot of a later migration. Those build on
    /// the sample's, so deleting it would break them.
    /// </summary>
    private static (bool AsWritten, bool Own) Migrations(
        GitRepository repository,
        string projectDirectory,
        List<string> migration,
        Dictionary<string, string> written)
    {
        if (migration.Count == 0)
        {
            return (false, false);
        }

        var present = repository.IndexedFiles([.. migration.Select(path => path[..path.LastIndexOf('/')]).Distinct(StringComparer.Ordinal)]);
        var asWritten = present.Count(path => migration.Contains(path) &&
            WithoutCarriageReturns(File.ReadAllText(Path.Combine(projectDirectory, path))) == WithoutCarriageReturns(written[path]));
        return (asWritten > 0, asWritten < present.Count);
    }

    /// <summary>A checkout may have CRLF line endings (autocrlf), which are not an edit.</summary>
    private static string WithoutCarriageReturns(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);

    private static List<string> MigrationNotes(bool asWritten, bool keepMigration, bool own)
    {
        if (!asWritten)
        {
            return [];
        }

        if (!keepMigration && !own)
        {
            return [
                "- that no database outside your machine has the sample's table: its migration is deleted. If one has, undo this",
                "  (git reset --hard) and run remove-sample again with --keep-migration.",
            ];
        }

        var reason = keepMigration ? "you passed --keep-migration" : "the module has migrations of its own, which build on it";
        return [
            $"- that the module's migrations match its model: the sample's migration is kept, because {reason};",
            "  add the migration that drops the sample's table (dotnet ef migrations add); until then the MigrationRunner fails.",
        ];
    }

    private static UpgradeResult Failure(IReadOnlyList<string> errors) => new(null, errors);
}
