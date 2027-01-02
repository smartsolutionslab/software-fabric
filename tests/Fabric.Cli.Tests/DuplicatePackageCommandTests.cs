using System.Text.RegularExpressions;

namespace Fabric.Cli.Tests;

/// <summary>
/// A project that lists a package itself, in a group of its own, and a merge that brings the same package (#1171): git sees
/// two edits on different lines and no conflict, so <c>change</c>, <c>add-module</c> and <c>upgrade</c> name the package.
/// </summary>
public sealed partial class DuplicatePackageCommandTests : IDisposable
{
    private const string Packages = "Directory.Packages.props";

    private const string BuildingBlocks = "src/BuildingBlocks/BuildingBlocks.csproj";

    private const string OwnVersion = "0.0.1";

    private const string Heading = "packages the merge lists twice; keep one entry of each, then git add";

    private readonly string root = Directory.CreateTempSubdirectory("fabric-duplicate-").FullName;

    private readonly string project;

    public DuplicatePackageCommandTests()
    {
        project = Path.Combine(root, "shop");
    }

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Fact]
    public void A_change_that_brings_a_package_the_project_lists_names_it_with_its_file_and_both_versions()
    {
        New();
        List(Packages, $"""<PackageVersion Include="MailKit" Version="{OwnVersion}" />""");
        List(BuildingBlocks, """<PackageReference Include="MailKit" />""");
        Git.Commit(project, "send e-mail");

        var run = Merge("change", "--set", "backend.email=smtp");

        run.Output.ShouldNotContain("conflicts to resolve");
        var (brought, own) = Entries(Packages, "MailKit");
        var (reference, ownReference) = Entries(BuildingBlocks, "MailKit");
        run.Output.ShouldContain(Lines(
            $"{Heading} (2):",
            $"  {Packages}: PackageVersion MailKit, line {brought.Line} (Version={brought.Version}) and line {own.Line} (Version={OwnVersion}); they differ, so the project decides",
            $"  {BuildingBlocks}: PackageReference MailKit, line {reference.Line} (no version) and line {ownReference.Line} (no version); the same, so either goes"));
    }

    [Fact]
    public void An_add_module_that_merges_names_a_package_the_project_lists()
    {
        New();
        List(Packages, $"""<PackageVersion Include="Marten" Version="{OwnVersion}" />""");
        Git.Commit(project, "our own Marten");

        var run = Merge("add-module", "ledger", "--set", "module.style=event-sourced", "--set", "module.cqrs=logical");

        var (brought, own) = Entries(Packages, "Marten");
        run.Output.ShouldContain(Lines(
            $"{Heading} (1):",
            $"  {Packages}: PackageVersion Marten, line {brought.Line} (Version={brought.Version}) and line {own.Line} (Version={OwnVersion}); they differ, so the project decides"));
    }

    [Fact]
    public void An_upgrade_that_brings_a_package_the_project_lists_names_it()
    {
        var (oldPacks, newPacks) = (CopyPacks("old-packs", mailKit: false), CopyPacks("packs", mailKit: true));
        var oldFabric = OldFabric.Create(root, OwnVersion, Paths.FixtureCatalog, oldPacks);
        OldFabric.Run(oldFabric, "new", project, "--profile", "minimal");
        Git.Run(project, "init", "-q");
        List(Packages, """<PackageVersion Include="MailKit" Version="4.0.0" />""");
        Git.Commit(project, "our own MailKit");

        var run = CliRun.Of("upgrade", "--project", project, "--from", oldFabric, "--catalog", Paths.FixtureCatalog, "--packs", newPacks);

        run.ExitCode.ShouldBe(0, run.Error);
        run.Output.ShouldContain($"  {Packages}: PackageVersion MailKit, line 4 (Version=5.2.1) and line 6 (Version=4.0.0); they differ, so the project decides");
    }

    [Fact]
    public void A_merge_of_a_package_the_project_does_not_list_says_nothing_of_duplicates()
    {
        New();
        List(Packages, $"""<PackageVersion Include="Our.Own" Version="{OwnVersion}" />""");
        Git.Commit(project, "a package of our own");

        var run = Merge("change", "--set", "backend.email=smtp");

        run.Output.ShouldContain($"  M {Packages}");
        run.Output.ShouldNotContain("twice");
    }

    private static string Lines(params string[] lines) => string.Concat(lines.Select(line => line + Environment.NewLine));

    private static string PackagesFile(bool mailKit) =>
        $"<Project>\n  <ItemGroup>\n    <!-- The packages. -->\n{(mailKit ? "    <PackageVersion Include=\"MailKit\" Version=\"5.2.1\" />\n" : string.Empty)}  </ItemGroup>\n</Project>\n";

    private void New()
    {
        CliRun.Of("new", project, "--profile", "lean-crud", "--catalog", Paths.RepositoryCatalog, "--packs", Paths.RepositoryPacks).ExitCode.ShouldBe(0);
        Git.Run(project, "init", "-q");
        Git.Commit(project, "generate");
    }

    private CliRun Merge(params string[] arguments)
    {
        var run = CliRun.Of([.. arguments, "--project", project, "--catalog", Paths.RepositoryCatalog, "--packs", Paths.RepositoryPacks]);
        run.ExitCode.ShouldBe(0, run.Error);
        return run;
    }

    /// <summary>Adds an entry in a group of the project's own at the file's end, away from every line a pack writes.</summary>
    private void List(string path, string entry)
    {
        var text = File.ReadAllText(Path.Combine(project, path));
        var end = text.LastIndexOf("</Project>", StringComparison.Ordinal);
        File.WriteAllText(Path.Combine(project, path), $"{text[..end]}  <ItemGroup>{entry}</ItemGroup>\n{text[end..]}");
    }

    /// <summary>The two entries of a package as they stand in the merged file: the one the merge brought, then the project's.</summary>
    private ((int Line, string Version) Brought, (int Line, string Version) Own) Entries(string path, string package)
    {
        List<(int Line, string Version)> entries =
        [
            .. File.ReadAllLines(Path.Combine(project, path))
                .Index()
                .Where(line => line.Item.Contains($"Include=\"{package}\"", StringComparison.Ordinal))
                .Select(line => (line.Index + 1, Version().Match(line.Item).Groups[1].Value)),
        ];
        entries.Count.ShouldBe(2, path);
        return (entries[0], entries[1]);
    }

    /// <summary>The fixture packs with a <c>Directory.Packages.props</c>, which lists MailKit or nothing.</summary>
    private string CopyPacks(string name, bool mailKit)
    {
        var target = Path.Combine(root, name);
        foreach (var file in Directory.EnumerateFiles(Paths.FixturePacks, "*", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(target, Path.GetRelativePath(Paths.FixturePacks, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }

        var core = Path.Combine(target, "base", "core");
        File.WriteAllText(Path.Combine(core, "templates", "packages.sbn"), PackagesFile(mailKit));
        var manifest = Path.Combine(core, "pack.yaml");
        File.WriteAllText(
            manifest,
            File.ReadAllText(manifest).Replace("files:\n", $"files:\n  - {{ template: templates/packages.sbn, target: {Packages} }}\n", StringComparison.Ordinal));
        return target;
    }

    [GeneratedRegex("Version=\"([^\"]+)\"")]
    private static partial Regex Version();
}
