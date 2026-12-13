namespace Fabric.Cli.Tests;

/// <summary>
/// <c>fabric upgrade</c> of a project made before #925 gave its host's <c>Program.cs</c>, a file projects are expected
/// to edit, two lines: PostgreSQL's concurrency-conflict responses and Wolverine's command line (<c>codegen write</c>),
/// which runs the host. The old generator is this build with the real packs minus those two slot contributions.
/// </summary>
public sealed class HostProgramUpgradeTests : IDisposable
{
    private const string OldVersion = "0.12.0";

    private const string HostProgram = "src/Host/Program.cs";

    private const string OwnLine = "builder.Services.AddHttpClient(\"partner\");\n";

    private readonly string root = Directory.CreateTempSubdirectory("fabric-upgrade-program-").FullName;

    private readonly string project;

    private readonly string oldFabric;

    public HostProgramUpgradeTests()
    {
        project = Path.Combine(root, "shop");
        var oldPacks = Path.Combine(root, "packs");
        CopyDirectory(Paths.RepositoryPacks, oldPacks);
        WithoutLine(Path.Combine(oldPacks, "backend", "database", "postgres", "pack.yaml"), "slot: host.services");
        WithoutLine(Path.Combine(oldPacks, "backend", "bus", "library", "wolverine", "pack.yaml"), "slot: host.run");

        oldFabric = OldFabric.Create(root, OldVersion, Paths.RepositoryCatalog, oldPacks);
        Run(oldFabric, ["new", project, "--profile", "saas-standard-react"]);
        Run(oldFabric, ["add-module", "billing", "--project", project]);
        Git.Run(project, "init", "-q");
        Git.Commit(project, "generate with fabric 0.12.0");
    }

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Fact]
    public void A_host_program_the_project_edited_keeps_its_edit_and_gains_the_conflict_responses_and_wolverines_command_line()
    {
        var path = Path.Combine(project, HostProgram);
        var before = File.ReadAllText(path);
        before.ShouldNotContain("AddConcurrencyConflictResponses");
        before.ShouldContain("app.Run();");
        File.WriteAllText(path, before.Replace("builder.AddServiceDefaults();\n", "builder.AddServiceDefaults();\n" + OwnLine, StringComparison.Ordinal));
        Git.Commit(project, "a partner client");

        var run = CliRun.Of("upgrade", "--project", project, "--from", oldFabric, "--catalog", Paths.RepositoryCatalog, "--packs", Paths.RepositoryPacks);

        run.ExitCode.ShouldBe(0, run.Error);
        Git.Run(project, "ls-files", "-u").ShouldBeEmpty();
        run.Output.ShouldNotContain("conflict");
        var after = File.ReadAllText(path);
        after.ShouldContain(OwnLine);
        after.ShouldContain("builder.Services.AddConcurrencyConflictResponses();");
        after.ShouldContain("return await JasperFx.CommandLineHostingExtensions.RunJasperFxCommands(app, args);");
    }

    private static void WithoutLine(string manifest, string marker)
    {
        var lines = File.ReadAllLines(manifest);
        List<string> kept = [.. lines.Where(line => !line.Contains(marker, StringComparison.Ordinal))];
        kept.Count.ShouldBe(lines.Length - 1, $"{manifest} has one {marker} line");
        File.WriteAllLines(manifest, kept);
    }

    private static void Run(string fabric, string[] arguments)
    {
        var (exitCode, output, error) = Programs.Run(fabric, Path.GetDirectoryName(fabric)!, arguments);
        exitCode.ShouldBe(0, output + error);
    }

    private static void CopyDirectory(string source, string target)
    {
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }
    }
}
