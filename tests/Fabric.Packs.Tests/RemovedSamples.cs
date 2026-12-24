namespace Fabric.Packs.Tests;

/// <summary>A <c>fabric.yaml</c> that records samples a module removed (ADR-0029), written as text.</summary>
internal static class RemovedSamples
{
    public static string Recorded(string fabricYaml, string module, params string[] samples)
    {
        var heading = $"\n  {module}:\n";
        var start = fabricYaml.IndexOf(heading, StringComparison.Ordinal);
        start.ShouldBeGreaterThan(0, fabricYaml);
        return fabricYaml.Insert(start + heading.Length, $"    removed-samples: [{string.Join(", ", samples)}]\n");
    }
}
