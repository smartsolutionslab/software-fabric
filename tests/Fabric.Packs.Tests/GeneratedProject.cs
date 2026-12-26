using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using Fabric.Core.Codemod;
using Fabric.Core.Generation;
using Fabric.Core.Upgrade;

namespace Fabric.Packs.Tests;

/// <summary>A saas-standard-react project generated from the real packs (stand-ins for the rest) into a temp directory.</summary>
internal sealed partial class GeneratedProject : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("fabric-saas-").FullName;
    private readonly StandIns standIns = new();
    private readonly IReadOnlyDictionary<string, Core.Packs.PackManifest> packs;

    public GeneratedProject(string profile, params string[] overrides)
        : this(profile, [], overrides)
    {
    }

    /// <param name="replacements">Packs that take the place of the real pack or stand-in for their option.</param>
    public GeneratedProject(string profile, IReadOnlyList<Core.Packs.PackManifest> replacements, params string[] overrides)
        : this(profile, replacements, "shop", null, overrides)
    {
    }

    /// <summary>A project generated under a name and root namespace of its own, as <c>fabric new --name --namespace</c> does.</summary>
    public static GeneratedProject Named(string profile, string name, string rootNamespace, params string[] overrides) =>
        new(profile, [], name, rootNamespace, overrides);

    private GeneratedProject(
        string profile,
        IReadOnlyList<Core.Packs.PackManifest> replacements,
        string name,
        string? rootNamespace,
        string[] overrides)
    {
        // What a generated project uses is what the generator asks of its packs by key; finding the options that need a
        // stand-in reads all of them and is no use of every pack (#987).
        var completed = standIns.Complete(Repository.Catalog, Repository.UnrecordedPacks, profile, overrides).ToDictionary();
        foreach (var replacement in replacements)
        {
            completed[replacement.Option] = replacement;
        }

        packs = new RecordedPacks(completed, PackUse.Log, enumerationIsUse: false);
        ProjectDirectory = Path.Combine(root, name);

        var generated = Generator.New(Repository.Catalog, packs, name, profile, overrides, rootNamespace);
        generated.Errors.ShouldBeEmpty();
        ProjectWriter.Write(ProjectDirectory, generated.Files).ShouldBeNull();
    }

    /// <summary>The target framework a generated project builds for, as the core pack's Directory.Build.props sets it.</summary>
    public static string TargetFramework { get; } = TargetFrameworkElement().Match(
        File.ReadAllText(Path.Combine(Repository.UnrecordedRoot, "packs", "base", "core", "templates", "Directory.Build.props.sbn"))).Groups[1].Value;

    public string ProjectDirectory { get; }

    public void AddModule(string name, params string[] overrides)
    {
        var record = FabricFile.Read(new StringReader(File.ReadAllText(Path.Combine(ProjectDirectory, FabricFile.FileName))), FabricFile.FileName);
        var addition = Generator.AddModule(Repository.Catalog, packs, record, name, overrides);
        addition.Errors.ShouldBeEmpty();
        ProjectWriter.Add(ProjectDirectory, addition.Created, addition.FabricYaml!, addition.OpenApi).ShouldBeNull();
    }

    /// <summary>
    /// Writes the project again as <c>fabric upgrade</c> regenerates it, from its <c>fabric.yaml</c> with these modules
    /// recorded in this order, each with its overrides of the module defaults: one per <c>add-module</c>.
    /// </summary>
    public void Regenerate(params (string Name, string[] Overrides)[] modules)
    {
        var record = FabricFile.Read(new StringReader(File.ReadAllText(Path.Combine(ProjectDirectory, FabricFile.FileName))), FabricFile.FileName);
        OrderedDictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string>>> recorded = [];
        foreach (var (name, overrides) in modules)
        {
            recorded.Add(name, overrides
                .Select(assignment => assignment.Split('=', 2))
                .ToDictionary(assignment => assignment[0], assignment => (IReadOnlyList<string>)assignment[1].Split(','), StringComparer.Ordinal));
        }

        var regenerated = Generator.Regenerate(Repository.Catalog, packs, record with { Choices = record.Choices with { Modules = recorded } });
        regenerated.Errors.ShouldBeEmpty();
        Directory.Delete(ProjectDirectory, recursive: true);
        ProjectWriter.Write(ProjectDirectory, regenerated.Files).ShouldBeNull();
    }

    /// <summary>
    /// Writes the project again from its <c>fabric.yaml</c> with these samples recorded as removed from the module
    /// (ADR-0029), which is what <c>fabric remove-sample</c> leaves in a project nobody edited.
    /// </summary>
    public void RemoveSamples(string module, params string[] samples)
    {
        var fabricYaml = File.ReadAllText(Path.Combine(ProjectDirectory, FabricFile.FileName));
        var recorded = FabricFile.Read(
            new StringReader(RemovedSamples.Recorded(fabricYaml, module, samples)),
            FabricFile.FileName);
        var regenerated = Generator.Regenerate(
            Repository.Catalog,
            packs,
            recorded);
        regenerated.Errors.ShouldBeEmpty();
        Directory.Delete(ProjectDirectory, recursive: true);
        ProjectWriter.Write(ProjectDirectory, regenerated.Files).ShouldBeNull();
    }

    /// <summary>Commits the project as it is, in a git repository of its own.</summary>
    public void Commit(string message)
    {
        foreach (var arguments in new string[][] { ["init", "--quiet"], ["add", "--all"], ["-c", "user.name=fabric", "-c", "user.email=fabric@example.com", "commit", "--quiet", "-m", message] })
        {
            var (exitCode, output) = Shell.Run(ProjectDirectory, "git", arguments);
            exitCode.ShouldBe(0, output);
        }
    }

    /// <summary>Changes the committed project's choices as <c>fabric change</c> does, and answers with its summary.</summary>
    public string Change(params string[] assignments) =>
        Summary(ChoiceChanger.Change(ProjectDirectory, assignments, Repository.Catalog, packs));

    /// <summary>Changes a module's own choices in the committed project as <c>fabric change --module</c> does, and answers with its summary.</summary>
    public string ChangeModule(string module, params string[] assignments) =>
        Summary(ChoiceChanger.Change(ProjectDirectory, assignments, Repository.Catalog, packs, module));

    /// <summary>Rewrites the committed project's own code as <c>fabric codemod</c> does, and answers with its summary.</summary>
    public string Codemod() => Summary(ProjectCodemod.Run(ProjectDirectory, Repository.Catalog, packs));

    private static string Summary(UpgradeResult result)
    {
        result.Errors.ShouldBeEmpty();
        return result.Summary.ShouldNotBeNull();
    }

    /// <summary>
    /// Drops the module's sample (#734) as AGENTS.md says: every file and folder with Sample in its name in the module and
    /// its tests, its integration test and its Migrations folder, and in the web app its page's hook, form and tests. For a test that needs
    /// the module without it; a test that writes the page itself writes its data file too.
    /// </summary>
    public void DeleteSample(string module)
    {
        var name = Core.Generation.Names.ToPascalCase(module);
        string[] roots = [Path.Combine(ProjectDirectory, "src", "Modules", name), Path.Combine(ProjectDirectory, "tests", "Modules", name + ".Tests")];
        foreach (var root in roots.Where(Directory.Exists))
        {
            foreach (var directory in Directory.EnumerateDirectories(root, "*Sample*", SearchOption.AllDirectories).ToList().Where(Directory.Exists))
            {
                Directory.Delete(directory, recursive: true);
            }

            foreach (var file in Directory.EnumerateFiles(root, "*Sample*", SearchOption.AllDirectories).ToList())
            {
                File.Delete(file);
            }
        }

        var migrations = Path.Combine(ProjectDirectory, "src", "Modules", name, name + ".Infrastructure", "Migrations");
        if (Directory.Exists(migrations))
        {
            Directory.Delete(migrations, recursive: true);
        }

        File.Delete(Path.Combine(ProjectDirectory, "tests", "Integration.Tests", name + "SamplesTests.cs"));

        // The module page's sample (#734, PR 2): its hook, form and their tests, and the end-to-end test.
        var page = Path.Combine(ProjectDirectory, "web", "app", "src", "modules", module);
        if (Directory.Exists(page))
        {
            foreach (var file in Directory.EnumerateFiles(page, "*Sample*").ToList())
            {
                File.Delete(file);
            }
        }

        File.Delete(Path.Combine(ProjectDirectory, "web", "app", "e2e", module + "-samples.spec.ts"));
        if (File.Exists(Path.Combine(page, name + "Page.data.ts")))
        {
            File.WriteAllText(
                Path.Combine(page, name + "Page.data.ts"),
                "export const examples: Record<string, unknown> = {};\n\nexport const emptyExamples: Record<string, unknown> = {};\n");
        }
    }

    public void Write(string relativePath, string content)
    {
        var path = Path.Combine(ProjectDirectory, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    /// <summary>
    /// Writes each top-level type of a C# source with a file-scoped namespace into its own file in the directory, named
    /// after the type, as the generated project requires (SA1402, SA1649). Every file gets the source's usings and
    /// namespace; a type's doc comments, attributes and the pragmas right above it go with it.
    /// </summary>
    public void WriteTypes(string relativeDirectory, string source)
    {
        var lines = source.ReplaceLineEndings("\n").Split('\n');
        var namespaceLine = Array.FindIndex(lines, line => line.StartsWith("namespace ", StringComparison.Ordinal));
        namespaceLine.ShouldBeGreaterThanOrEqualTo(0, "WriteTypes needs a file-scoped namespace.");
        var header = string.Join('\n', lines[..(namespaceLine + 1)]);

        List<(string Name, int Start)> types = [];
        for (var index = namespaceLine + 1; index < lines.Length; index++)
        {
            var declaration = TopLevelType().Match(lines[index]);
            if (!declaration.Success)
            {
                continue;
            }

            var start = index;
            while (start > namespaceLine + 1 && (lines[start - 1].StartsWith("///", StringComparison.Ordinal) || lines[start - 1].StartsWith('[') || lines[start - 1].StartsWith("#pragma", StringComparison.Ordinal)))
            {
                start--;
            }

            types.Add((declaration.Groups["name"].Value, start));
        }

        types.ShouldNotBeEmpty("WriteTypes found no top-level type.");
        for (var position = 0; position < types.Count; position++)
        {
            var end = position + 1 < types.Count ? types[position + 1].Start : lines.Length;
            var body = string.Join('\n', lines[types[position].Start..end]).TrimEnd();
            Write(Path.Combine(relativeDirectory, $"{types[position].Name}.cs"), $"{header}\n\n{body}\n");
        }
    }

    public void Build()
    {
        var (exitCode, output) = TryBuild();
        exitCode.ShouldBe(0, output);
    }

    /// <summary>Builds one project of the generated solution, and what it references, in Release.</summary>
    public void Build(string projectDirectory)
    {
        var (exitCode, output) = DotNetCommand(new Dictionary<string, string>(), "build", projectDirectory, "-c", "Release");
        exitCode.ShouldBe(0, output);
    }

    public (int ExitCode, string Output) DotNetCommand(IReadOnlyDictionary<string, string> environment, params string[] arguments) =>
        DotNet.Run(ProjectDirectory, environment, arguments);

    public (int ExitCode, string Output) TryBuild() =>
        DotNet.Run(ProjectDirectory, new Dictionary<string, string>(), "build", "build.proj", "-c", "Release");

    /// <summary>Runs one test project of the generated solution, already built in Release.</summary>
    public (int ExitCode, string Output) Test(string project, IReadOnlyDictionary<string, string>? environment = null) =>
        DotNet.Run(ProjectDirectory, environment ?? new Dictionary<string, string>(), "test", "--project", project, "-c", "Release", "--no-build", "--no-ansi");

    /// <summary>Starts the built host on a free port, outside Aspire, with the given configuration.</summary>
    /// <param name="project">The host's project directory: src/Host, or src/Edge (whose assembly is named Host too).</param>
    /// <param name="assembly">The host's assembly, where it is not named Host, as a service host's is not.</param>
    public RunningHost StartHost(IReadOnlyDictionary<string, string> environment, string project = "src/Host", string assembly = "Host")
    {
        var port = FreePort();
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = Path.Combine(ProjectDirectory, project, "bin", "Release", TargetFramework),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.ArgumentList.Add($"{assembly}.dll");
        start.Environment["ASPNETCORE_URLS"] = $"http://127.0.0.1:{port}";
        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
        foreach (var (key, value) in environment)
        {
            start.Environment[key] = value;
        }

        return new RunningHost(Process.Start(start)!, new Uri($"http://127.0.0.1:{port}"));
    }

    public void Dispose()
    {
        standIns.Dispose();

        // Processes a stopped AppHost started (the Vite server, its installer) can still be writing for a moment.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                Directory.Delete(root, recursive: true);
                return;
            }
            catch (IOException) when (attempt < 10)
            {
                Thread.Sleep(TimeSpan.FromSeconds(1));
            }
        }
    }

    [GeneratedRegex(@"^(?:(?:public|internal|static|sealed|abstract|partial|readonly|ref)\s+)*(?:class|record\s+struct|record|struct|interface|enum|delegate\s+\S+)\s+(?<name>\w+)")]
    private static partial Regex TopLevelType();

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    [GeneratedRegex("<TargetFramework>([^<]+)</TargetFramework>")]
    private static partial Regex TargetFrameworkElement();
}
