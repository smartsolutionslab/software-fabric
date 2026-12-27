namespace Fabric.Packs.Tests;

/// <summary>What <c>.github/scripts/affected.sh</c> did: its exit code and the two streams, kept apart.</summary>
internal sealed record ScopeRun(int ExitCode, string Output, string Error)
{
    /// <summary>The value of a key, failing when the script did not print it exactly once.</summary>
    public string this[string key] =>
        Output.Split('\n').Where(line => line.StartsWith($"{key}=", StringComparison.Ordinal)).ShouldHaveSingleItem(ToString())[(key.Length + 1)..];

    public override string ToString() => $"exit {ExitCode}\n--- stdout\n{Output}--- stderr\n{Error}";
}
