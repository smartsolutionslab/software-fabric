using Fabric.Core.Generation;
using YamlDotNet.RepresentationModel;

namespace Fabric.Packs.Tests;

/// <summary>
/// A generated <c>.github/workflows/ci.yml</c>, read as YAML: its triggers, its jobs and their steps, and what GitHub
/// makes of a job's or a step's condition (<see cref="CiExpression"/>).
/// </summary>
internal sealed class CiWorkflow
{
    public const string File = ".github/workflows/ci.yml";

    private readonly YamlMappingNode root;

    public CiWorkflow(string yaml)
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(yaml));
        root = (YamlMappingNode)stream.Documents[0].RootNode;
    }

    public YamlMappingNode On => (YamlMappingNode)root.Children["on"];

    public IReadOnlyList<string> Jobs => [.. ((YamlMappingNode)root.Children["jobs"]).Children.Keys.Select(key => key.ToString())];

    /// <summary>The workflow a profile's packs generate, with these overrides.</summary>
    public static CiWorkflow Of(string profile, params string[] overrides)
    {
        using var standIns = new StandIns();
        // Recorded as a generated project's are: the class that reads this workflow uses the packs that made it (#987).
        var completed = standIns.Complete(Repository.Catalog, Repository.UnrecordedPacks, profile, overrides);
        var packs = new RecordedPacks(completed, PackUse.Log, enumerationIsUse: false);
        var generated = Generator.New(Repository.Catalog, packs, "shop", profile, overrides);
        generated.Errors.ShouldBeEmpty();
        return new CiWorkflow(generated.Files.Single(file => file.Path == File).Content);
    }

    public YamlMappingNode Job(string name)
    {
        var jobs = (YamlMappingNode)root.Children["jobs"];
        jobs.Children.TryGetValue(new YamlScalarNode(name), out var job).ShouldBeTrue($"the generated ci.yml has no job '{name}', only {string.Join(", ", Jobs)}");
        return (YamlMappingNode)job!;
    }

    public IReadOnlyList<YamlMappingNode> Steps(string job) => [.. ((YamlSequenceNode)Job(job).Children["steps"]).Children.Cast<YamlMappingNode>()];

    /// <summary>The jobs this one needs, written as one name or a list.</summary>
    public IReadOnlyList<string> Needs(string job) => Value(Job(job), "needs") switch
    {
        YamlSequenceNode many => [.. many.Children.Select(need => need.ToString())],
        YamlScalarNode { Value: { } one } => [one],
        _ => [],
    };

    public static YamlNode? Value(YamlNode node, string key) =>
        node is YamlMappingNode mapping && mapping.Children.TryGetValue(new YamlScalarNode(key), out var value) ? value : null;

    public static string? Scalar(YamlNode node, string key) => (Value(node, key) as YamlScalarNode)?.Value;

    /// <summary>What a failure message calls the step.</summary>
    public static string Name(YamlNode step) => Scalar(step, "name") ?? Scalar(step, "uses") ?? Scalar(step, "run") ?? step.ToString();

    /// <summary>
    /// Runs a step's script as the runner does, its <c>env:</c> read from the context: with <c>shell: bash</c> pipefail
    /// is on, without a shell it is <c>bash -e</c>.
    /// </summary>
    public static (int ExitCode, string Output) Run(
        YamlMappingNode step,
        string workingDirectory,
        IReadOnlyDictionary<string, string> context,
        IReadOnlyDictionary<string, string> environment)
    {
        var script = Scalar(step, "run").ShouldNotBeNull(Name(step));
        var variables = environment.ToDictionary();
        if (Value(step, "env") is YamlMappingNode env)
        {
            foreach (var (key, value) in env.Children)
            {
                variables[key.ToString()] = CiExpression.Expand(value.ToString(), context);
            }
        }

        string[] options = Scalar(step, "shell") == "bash" ? ["--noprofile", "--norc", "-eo", "pipefail"] : ["-e"];
        return Shell.Run(workingDirectory, variables, "bash", [.. options, "-c", script]);
    }
}
