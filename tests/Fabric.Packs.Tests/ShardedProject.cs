namespace Fabric.Packs.Tests;

/// <summary>A <see cref="RestoredProject"/> whose integration tests may run in three shards (#985).</summary>
public sealed class ShardedProject : IDisposable
{
    private const string Setting = "backend.test.integration.aspire-fixture.shards";

    private readonly RestoredProject project = new([$"{Setting}=3"]);

    public void Dispose() => project.Dispose();

    /// <summary>Gives the classes these measured seconds, one class per line.</summary>
    internal void Weigh(string weights) =>
        File.WriteAllText(Path.Combine(project.Root, "tests", "Integration.Tests", "shard-weights.txt"), weights);

    internal TestScriptRun Test(params string[] arguments) => project.Test(arguments);

    /// <summary>Runs <paramref name="run"/> with another value of the setting in fabric.yaml.</summary>
    internal T WithSetting<T>(string value, Func<T> run)
    {
        var path = Path.Combine(project.Root, "fabric.yaml");
        var recorded = File.ReadAllText(path);
        try
        {
            File.WriteAllText(path, recorded.Replace($"{Setting}: 3", $"{Setting}: {value}", StringComparison.Ordinal));
            return run();
        }
        finally
        {
            File.WriteAllText(path, recorded);
        }
    }

    /// <summary>What the changes job's step <c>integration</c> makes of the scope affected.sh printed.</summary>
    internal (string Selection, string Shards) Plan(string scope, string backend, string modules, string classes, string docTests)
    {
        var affected = new Dictionary<string, string>
        {
            ["scope"] = scope,
            ["backend"] = backend,
            ["modules"] = modules,
            ["integration-classes"] = classes,
            ["doc-tests"] = docTests,
        };
        var planned = project.Plan(affected);
        return (planned["test-selection"], planned["integration-shards"]);
    }

    /// <summary>Runs the script of the job's one step that runs test.sh.</summary>
    internal TestScriptRun Job(string job, (string Selection, string Shards) plan, string shard = "", string shards = "")
    {
        var context = new Dictionary<string, string>
        {
            ["needs.changes.outputs.backend"] = "true",
            ["needs.changes.outputs.integration-shards"] = plan.Shards,
        };
        var step = project.Workflow.Steps(job)
            .Where(step => CiWorkflow.Scalar(step, "run")?.Contains(".github/scripts/test.sh", StringComparison.Ordinal) == true)
            .Where(step => CiExpression.Runs(CiWorkflow.Scalar(step, "if"), context, succeeded: true, cancelled: false))
            .ShouldHaveSingleItem();
        return project.Step(step, new Dictionary<string, string>
        {
            ["needs.changes.outputs.test-selection"] = plan.Selection,
            ["needs.changes.outputs.integration-shards"] = plan.Shards,
            ["matrix.shard"] = shard,
            ["strategy.job-total"] = shards,
        });
    }
}
