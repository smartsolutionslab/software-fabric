namespace Fabric.Packs.Tests;

/// <summary>What a run of <c>test.sh</c> did.</summary>
/// <param name="Times">When each test project ran, in the order they started.</param>
/// <param name="Gate">The arguments of the coverage gate, or null when it did not run.</param>
internal sealed record TestScriptRun(int ExitCode, string Output, IReadOnlyList<(string Name, long Start, long End)> Times, string? Gate)
{
    /// <summary>The test projects that ran, in the order they started.</summary>
    public IReadOnlyList<string> Tested => [.. Times.Select(entry => entry.Name)];

    /// <summary>The most projects that ran at one moment.</summary>
    public int Most => Times.Max(entry => Times.Count(other => other.Start <= entry.Start && entry.Start < other.End));

    /// <summary>How many projects ran at any moment of this one's run, itself included.</summary>
    public int AtOnce(string name)
    {
        var (_, start, end) = Times.Single(entry => entry.Name == name);
        return Times.Count(other => other.Start < end && start < other.End);
    }
}
