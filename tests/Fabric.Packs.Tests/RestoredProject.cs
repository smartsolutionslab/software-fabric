using System.Globalization;

namespace Fabric.Packs.Tests;

/// <summary>
/// A project with the modules billing and shipping, restored and not built, whose <c>test.sh</c> runs with a stand-in
/// for <c>dotnet</c>. Its evals reference Billing, as a use case of a module's own does.
/// </summary>
public sealed class RestoredProject : IDisposable
{
    /// <summary>
    /// <c>dotnet test</c> writes the project's name, its arguments, when it started and when it ended, and three lines; it
    /// fails for the project FAILING names. <c>dotnet msbuild</c>, the coverage gate, writes its arguments.
    /// </summary>
    private const string StandIn = """
        #!/usr/bin/env bash
        if [ "$1" = msbuild ]; then
          printf '%s ' "$@" > "$RECORD/gate"
          exit 0
        fi
        name="$(basename "$3" .csproj)"
        mkdir "$RECORD/$name"
        printf '%s\n' "$@" > "$RECORD/$name/arguments"
        for last; do case "$last" in *.cobertura.xml) mkdir -p "$(dirname "$last")"; echo report > "$last" ;; esac; done
        date +%s%N > "$RECORD/$name/start"
        for line in 1 2 3; do
          echo "$name line $line"
          sleep 0.1
        done
        date +%s%N > "$RECORD/$name/end"
        [ "$name" != "$FAILING" ]
        """;

    private readonly GeneratedProject project;
    private readonly DirectoryInfo work = Directory.CreateTempSubdirectory("fabric-test-script-");

    public RestoredProject()
        : this([])
    {
    }

    /// <summary>With more overrides than the profile's own choices.</summary>
    internal RestoredProject(string[] overrides)
    {
        project = new GeneratedProject("saas-ai-react", overrides);
        project.AddModule("billing");
        project.AddModule("shipping");
        var evals = Path.Combine(project.ProjectDirectory, "tests", "Evals", "Evals.csproj");
        File.WriteAllText(evals, File.ReadAllText(evals).Replace(
            "</Project>",
            "  <ItemGroup>\n    <ProjectReference Include=\"../../src/Modules/Billing/Billing.Application/Billing.Application.csproj\" />\n  </ItemGroup>\n</Project>",
            StringComparison.Ordinal));
        var (exitCode, output) = project.DotNetCommand(new Dictionary<string, string>(), "restore", "build.proj");
        exitCode.ShouldBe(0, output);

        var bin = work.CreateSubdirectory("bin").FullName;
        File.WriteAllText(Path.Combine(bin, "dotnet"), StandIn + "\n");
        Shell.Run(bin, "chmod", "+x", "dotnet").ExitCode.ShouldBe(0);
        TestProjects =
        [
            .. Directory.EnumerateFiles(Path.Combine(project.ProjectDirectory, "tests"), "*.Tests.csproj", SearchOption.AllDirectories)
                .Select(path => Path.GetFileNameWithoutExtension(path)),
        ];
    }

    internal string Root => project.ProjectDirectory;

    internal CiWorkflow Workflow => new(File.ReadAllText(Path.Combine(Root, CiWorkflow.File)));

    /// <summary>The names of the project's test projects.</summary>
    internal IReadOnlyList<string> TestProjects { get; }

    /// <summary>Runs test.sh with these arguments and a source of tests/Integration.Tests more, which it takes away again.</summary>
    internal TestScriptRun TestWith(string file, string content, params string[] arguments)
    {
        var path = Path.Combine("tests", "Integration.Tests", file);
        project.Write(path, content);
        try
        {
            return Test(arguments);
        }
        finally
        {
            File.Delete(Path.Combine(project.ProjectDirectory, path));
        }
    }

    /// <summary>Runs test.sh with these arguments.</summary>
    internal TestScriptRun Test(string[] arguments, string failing = "") =>
        Run(environment => Shell.Run(project.ProjectDirectory, environment, "bash", [".github/scripts/test.sh", .. arguments]), failing);

    /// <summary>
    /// Runs the script of the backend job's test step as the runner does, for these outputs of affected.sh, after the
    /// changes job made of them what test.sh is given.
    /// </summary>
    internal TestScriptRun TestStep(IReadOnlyDictionary<string, string> affected)
    {
        var step = Workflow.Steps("backend").Where(step => CiWorkflow.Scalar(step, "name") == "Test").ShouldHaveSingleItem();
        return Step(step, Plan(affected).ToDictionary(entry => $"needs.changes.outputs.{entry.Key}", entry => entry.Value));
    }

    /// <summary>What the changes job's step <c>integration</c> makes of the outputs of affected.sh.</summary>
    internal IReadOnlyDictionary<string, string> Plan(IReadOnlyDictionary<string, string> affected)
    {
        var output = Path.Combine(work.FullName, $"{Guid.CreateVersion7()}.output");
        var step = Workflow.Steps("changes").Where(step => CiWorkflow.Scalar(step, "id") == "integration").ShouldHaveSingleItem();
        var context = affected.ToDictionary(entry => $"steps.affected.outputs.{entry.Key}", entry => entry.Value);
        var (exitCode, log) = CiWorkflow.Run(step, Root, context, new Dictionary<string, string> { ["GITHUB_OUTPUT"] = output });
        exitCode.ShouldBe(0, log);
        return File.ReadAllLines(output).Select(line => line.Split('=', 2)).ToDictionary(parts => parts[0], parts => parts[1]);
    }

    /// <summary>Runs the script of a step of the workflow as the runner does, with these values in the workflow's context.</summary>
    internal TestScriptRun Step(YamlDotNet.RepresentationModel.YamlMappingNode step, IReadOnlyDictionary<string, string> context) =>
        Run(environment => CiWorkflow.Run(step, project.ProjectDirectory, context, environment), "");

    public void Dispose()
    {
        project.Dispose();
        work.Delete(recursive: true);
    }

    private TestScriptRun Run(Func<IReadOnlyDictionary<string, string>, (int ExitCode, string Output)> script, string failing)
    {
        var record = Directory.CreateDirectory(Path.Combine(work.FullName, Guid.CreateVersion7().ToString()));
        var (exitCode, output) = script(new Dictionary<string, string>
        {
            ["PATH"] = $"{Path.Combine(work.FullName, "bin")}:{Environment.GetEnvironmentVariable("PATH")}",
            ["RECORD"] = record.FullName,
            ["FAILING"] = failing,
        });

        var times = record.EnumerateDirectories()
            .Select(directory => (directory.Name, Start: Read(directory, "start"), End: Read(directory, "end")))
            .OrderBy(entry => entry.Start)
            .ToList();
        var arguments = record.EnumerateDirectories().ToDictionary(
            directory => directory.Name,
            directory => (IReadOnlyList<string>)File.ReadAllLines(Path.Combine(directory.FullName, "arguments")));
        var gate = Path.Combine(record.FullName, "gate");
        return new TestScriptRun(exitCode, output, times, arguments, File.Exists(gate) ? File.ReadAllText(gate) : null);
    }

    private static long Read(DirectoryInfo directory, string file) =>
        long.Parse(File.ReadAllText(Path.Combine(directory.FullName, file)), CultureInfo.InvariantCulture);
}
