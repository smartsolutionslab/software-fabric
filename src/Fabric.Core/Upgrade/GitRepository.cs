namespace Fabric.Core.Upgrade;

/// <summary>
/// The project's git repository, and the three-way merge of ADR-0016 D8: base and theirs are written as tree objects
/// that no commit refers to, and merged into the working tree and index with base named as the merge base. Nothing is
/// committed, and nothing but the merge's own objects is added to the repository.
/// </summary>
internal sealed class GitRepository
{
    private readonly string top;

    private readonly string gitDirectory;

    private GitRepository(string top, string gitDirectory)
    {
        this.top = top;
        this.gitDirectory = gitDirectory;
    }

    /// <summary>The repository whose top is <paramref name="directory"/>, with a commit and a clean working tree, or why not.</summary>
    public static (GitRepository? Repository, string? Error) Open(string directory)
    {
        var top = Path.GetFullPath(directory);
        if (!Directory.Exists(top))
        {
            return (null, $"{directory} does not exist.");
        }

        var prefix = Git(top, "rev-parse", "--show-prefix");
        if (prefix.ExitCode != 0 || prefix.Output.Trim().Length > 0)
        {
            return (null, $"{directory} is not the top of a git repository; fabric upgrade leaves its changes and conflicts in one (ADR-0016 D8).");
        }

        if (Git(top, "rev-parse", "--verify", "--quiet", "HEAD").ExitCode != 0)
        {
            return (null, $"{directory} has no commit yet; commit the project first, so the upgrade is the only change.");
        }

        var status = Git(top, "status", "--porcelain", "--untracked-files=all");
        if (status.ExitCode != 0 || status.Output.Length > 0)
        {
            return (null, $"{directory} has uncommitted changes; commit or stash them first, so the upgrade is the only change (ADR-0016 D8).");
        }

        return (new GitRepository(top, Git(top, "rev-parse", "--absolute-git-dir").Output.Trim()), null);
    }

    /// <summary>
    /// Commits every file under <paramref name="directory"/>, a scratch tree, to a repository of its own, made there first
    /// if it has none, without the machine's identity, signing or hooks.
    /// </summary>
    public static void CommitScratch(string directory)
    {
        Required(Git(directory, "init", "-q"));
        Required(Git(directory, "add", "--all", "--force"));
        Required(Git(
            directory,
            "-c",
            "user.name=fabric",
            "-c",
            "user.email=fabric@localhost",
            "-c",
            "commit.gpgsign=false",
            "commit",
            "-q",
            "--allow-empty",
            "--no-verify",
            "-m",
            "fabric upgrade base"));
    }

    /// <summary>
    /// Writes every file under <paramref name="directory"/> into the repository as a tree object, through a scratch index,
    /// with the repository's own attributes and settings, as committing those files to it would.
    /// </summary>
    public string WriteTree(string directory, string indexFile)
    {
        var environment = new Dictionary<string, string> { ["GIT_INDEX_FILE"] = indexFile };
        Required(Git(directory, environment, $"--git-dir={gitDirectory}", $"--work-tree={directory}", "add", "--all", "--force", "--", "."));
        var tree = Required(Git(directory, environment, $"--git-dir={gitDirectory}", "write-tree")).Trim();
        File.Delete(indexFile);
        return tree;
    }

    /// <summary>Whether <paramref name="treeish"/> (a tree, or HEAD) holds <paramref name="path"/>.</summary>
    public bool Has(string treeish, string path) => Git(top, "cat-file", "-e", $"{treeish}:{path}").ExitCode == 0;

    /// <summary>
    /// The paths under <paramref name="directory"/> whose content differs between <paramref name="tree"/> and HEAD, a
    /// path on one side only included, compared as git compares them, with the repository's attributes.
    /// </summary>
    public IReadOnlyList<string> ChangedSince(string tree, string directory) =>
        Required(Git(top, "diff", "--name-only", "--no-renames", "-z", tree, "HEAD", "--", $":(literal){directory}"))
            .Split('\0', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>
    /// The regular files (not symlinks or submodules) the index holds under <paramref name="directories"/>, at any stage,
    /// each once, in ordinal order.
    /// </summary>
    public IReadOnlyList<string> IndexedFiles(params string[] directories)
    {
        SortedSet<string> paths = new(StringComparer.Ordinal);
        foreach (var entry in Required(Git(top, ["ls-files", "-s", "-z", "--", .. directories.Select(directory => $":(literal){directory}")]))
            .Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var tab = entry.IndexOf('\t', StringComparison.Ordinal);
            if (entry[..entry.IndexOf(' ', StringComparison.Ordinal)] is "100644" or "100755")
            {
                paths.Add(entry[(tab + 1)..]);
            }
        }

        return [.. paths];
    }

    /// <summary>
    /// Merges <paramref name="theirs"/> into HEAD with <paramref name="mergeBase"/> as the merge base. Paths one side
    /// changed are resolved by <c>read-tree --aggressive</c>; paths both changed, or both added, are merged with
    /// <c>git merge-file</c>, labelled as <paramref name="labels"/> says, and left unmerged where the edits overlap. A file
    /// the project deleted and theirs renamed is merged as one theirs has under its old name (<see cref="DeletedFiles"/>).
    /// </summary>
    public UpgradeOutcome Merge(string mergeBase, string theirs, (string Project, string Base, string Theirs) labels, string scratch)
    {
        var (baseEntries, project, theirPaths) = (Entries(mergeBase), Paths("HEAD"), Paths(theirs));
        var basePaths = baseEntries.Keys.ToHashSet(StringComparer.Ordinal);
        var renamed = DeletedFiles.Renamed(
            basePaths,
            project,
            theirPaths,
            (path, inBase) => Blob(inBase ? mergeBase : theirs, path));
        var renamedFrom = renamed.ToDictionary(rename => rename.To, rename => rename.From, StringComparer.Ordinal);
        var renamedBase = renamed.Count == 0 ? mergeBase : WithRenames(mergeBase, baseEntries, renamed, scratch);
        Required(Git(top, "read-tree", "-m", "-u", "--aggressive", renamedBase, "HEAD", theirs));

        List<ChangedFile> merged = [];
        List<UpgradeConflict> conflicts = [];
        var (unmerged, notRegularFiles) = Unmerged();
        foreach (var (path, stages) in unmerged)
        {
            var kind = stages switch
            {
                [1, 2, 3] => ConflictKind.BothChanged,
                [2, 3] => ConflictKind.BothAdded,
                [1, 3] => ConflictKind.DeletedByProject,
                _ => ConflictKind.DeletedByGenerator,
            };

            // A symlink or submodule on any side is a type change, never merged as text: writing the result through a
            // link would change whatever it points at.
            var isText = kind is ConflictKind.BothChanged or ConflictKind.BothAdded && !notRegularFiles.Contains(path);
            if (isText && MergeFile(path, stages.Contains(1), labels, scratch))
            {
                merged.Add(new ChangedFile(kind == ConflictKind.BothAdded ? 'A' : 'M', path));
            }
            else
            {
                conflicts.Add(new UpgradeConflict(path, kind) { RenamedFrom = renamedFrom.GetValueOrDefault(path) });
            }
        }

        var mergedPaths = merged.Select(file => file.Path).ToHashSet(StringComparer.Ordinal);
        var staged = Required(Git(top, "diff", "--cached", "--name-status", "--no-renames", "-z", "HEAD")).Split('\0');
        List<ChangedFile> taken = [];
        for (var index = 0; index + 1 < staged.Length; index += 2)
        {
            if (staged[index] != "U" && !mergedPaths.Contains(staged[index + 1]))
            {
                taken.Add(new ChangedFile(staged[index][0], staged[index + 1]));
            }
        }

        // Only a file both sides have can list a package of each; one of them deleted in a conflict is the other's alone.
        List<(string Path, IReadOnlyList<DuplicatePackage>? Duplicates)> projectFiles =
        [
            .. merged.Select(file => file.Path)
                .Concat(conflicts.Where(conflict => conflict.Kind is ConflictKind.BothChanged or ConflictKind.BothAdded).Select(conflict => conflict.Path))
                .Where(path => DuplicatePackages.IsProjectFile(path) && !notRegularFiles.Contains(path))
                .Order(StringComparer.Ordinal)
                .Select(path => (path, DuplicatePackages.Find(path, Blob("HEAD", path), Blob(theirs, path), File.ReadAllText(Path.Combine(top, path))))),
        ];

        var edited = Git(top, "diff", "--quiet", mergeBase, "HEAD").ExitCode != 0;
        return new UpgradeOutcome(
            [.. taken.OrderBy(file => file.Path, StringComparer.Ordinal)],
            [.. merged.OrderBy(file => file.Path, StringComparer.Ordinal)],
            [.. conflicts.OrderBy(conflict => conflict.Path, StringComparer.Ordinal)],
            edited)
        {
            LeftOut = [.. renamed.Where(rename => !conflicts.Exists(conflict => conflict.Path == rename.To))],
            BesideDeleted = DeletedFiles.Beside(
                taken.Where(file => file.Status == 'A').Select(file => file.Path).Order(StringComparer.Ordinal),
                basePaths,
                project,
                theirPaths,
                renamed),
            DuplicatePackages = [.. projectFiles.SelectMany(file => file.Duplicates ?? [])],
            UnreadableProjectFiles = [.. projectFiles.Where(file => file.Duplicates is null).Select(file => file.Path)],
        };
    }

    private string Blob(string treeish, string path) => Required(Git(top, "cat-file", "blob", $"{treeish}:{path}"));

    /// <summary>
    /// The base tree with each renamed file under its new name. Merged against it, a deleted file theirs renamed and
    /// changed is git's modify/delete conflict, and one it only renamed stays deleted, as under an unchanged name.
    /// </summary>
    private string WithRenames(string mergeBase, Dictionary<string, string> entries, IReadOnlyList<DeletedRename> renamed, string scratch)
    {
        Directory.CreateDirectory(scratch);
        var index = Path.Combine(scratch, "renamed.index");
        var environment = new Dictionary<string, string> { ["GIT_INDEX_FILE"] = index };
        Required(Git(top, environment, "read-tree", mergeBase));
        foreach (var (from, _) in renamed)
        {
            Required(Git(top, environment, "update-index", "--force-remove", "--", from));
        }

        foreach (var (from, to) in renamed)
        {
            Required(Git(top, environment, "update-index", "--add", "--replace", "--cacheinfo", $"{entries[from]},{to}"));
        }

        var tree = Required(Git(top, environment, "write-tree")).Trim();
        File.Delete(index);
        return tree;
    }

    private HashSet<string> Paths(string treeish) => [.. Entries(treeish).Keys];

    /// <summary>Every file of a tree, by path, as <c>git update-index --cacheinfo</c> takes it: its mode and object.</summary>
    private Dictionary<string, string> Entries(string treeish)
    {
        Dictionary<string, string> entries = new(StringComparer.Ordinal);
        foreach (var entry in Required(Git(top, "ls-tree", "-r", "-z", treeish)).Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var tab = entry.IndexOf('\t', StringComparison.Ordinal);
            var fields = entry[..tab].Split(' ');
            entries.Add(entry[(tab + 1)..], $"{fields[0]},{fields[2]}");
        }

        return entries;
    }

    /// <summary>
    /// Every unmerged path, ordered, with the stages git holds for it, and the paths where a stage is anything but a
    /// regular file (a symlink, a submodule).
    /// </summary>
    private (SortedDictionary<string, List<int>> Paths, HashSet<string> NotRegularFiles) Unmerged()
    {
        SortedDictionary<string, List<int>> paths = new(StringComparer.Ordinal);
        HashSet<string> notRegularFiles = new(StringComparer.Ordinal);
        foreach (var entry in Required(Git(top, "ls-files", "--unmerged", "-z")).Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var (info, path) = (entry[..entry.IndexOf('\t', StringComparison.Ordinal)], entry[(entry.IndexOf('\t', StringComparison.Ordinal) + 1)..]);
            var fields = info.Split(' ');
            var stage = fields[2][0] - '0';
            if (fields[0] is not ("100644" or "100755"))
            {
                notRegularFiles.Add(path);
            }

            if (!paths.TryGetValue(path, out var stages))
            {
                paths.Add(path, stages = []);
            }

            stages.Add(stage);
        }

        foreach (var stages in paths.Values)
        {
            stages.Sort();
        }

        return (paths, notRegularFiles);
    }

    /// <summary>
    /// Merges one path's stages with <c>git merge-file</c>, an empty file standing in for a missing base, and writes the
    /// result, conflict markers included, over the project's file. A clean result is staged.
    /// </summary>
    /// <returns>Whether it merged without a conflict.</returns>
    private bool MergeFile(string path, bool hasBase, (string Project, string Base, string Theirs) labels, string scratch)
    {
        Directory.CreateDirectory(scratch);
        var (project, mergeBase, theirs) = (Path.Combine(scratch, "project"), Path.Combine(scratch, "base"), Path.Combine(scratch, "theirs"));
        Required(GitToFile(top, project, "cat-file", "blob", $":2:{path}"));
        Required(GitToFile(top, theirs, "cat-file", "blob", $":3:{path}"));
        if (hasBase)
        {
            Required(GitToFile(top, mergeBase, "cat-file", "blob", $":1:{path}"));
        }
        else
        {
            File.WriteAllBytes(mergeBase, []);
        }

        var result = Git(scratch, "merge-file", "--diff3", "-L", labels.Project, "-L", labels.Base, "-L", labels.Theirs, project, mergeBase, theirs);
        if (result.ExitCode is < 0 or > 127)
        {
            return false;
        }

        var target = Path.Combine(top, path);
        if (new FileInfo(target).LinkTarget is not null)
        {
            return false;
        }

        File.WriteAllBytes(target, File.ReadAllBytes(project));
        if (result.ExitCode != 0)
        {
            return false;
        }

        Required(Git(top, "update-index", "--", path));
        return true;
    }

    private static ProcessResult Git(string directory, params string[] arguments) => Git(directory, null, arguments);

    private static ProcessResult Git(string directory, IReadOnlyDictionary<string, string>? environment, params string[] arguments) =>
        Processes.Run("git", arguments, directory, environment);

    private static ProcessResult GitToFile(string directory, string outputFile, params string[] arguments) =>
        Processes.Run("git", arguments, directory, outputFile: outputFile);

    private static string Required(ProcessResult result) =>
        result.ExitCode == 0 ? result.Output : throw new IOException($"git failed: {result.Printed}");
}
