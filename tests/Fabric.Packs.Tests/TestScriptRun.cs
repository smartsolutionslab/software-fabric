namespace Fabric.Packs.Tests;

/// <summary>What a run of <c>test.sh</c> did.</summary>
/// <param name="Times">When each test project ran, in the order they started.</param>
/// <param name="Arguments">What <c>dotnet</c> was given for each test project.</param>
/// <param name="Gate">The arguments of the coverage gate, or null when it did not run.</param>
internal sealed record TestScriptRun(
    int ExitCode,
    string Output,
    IReadOnlyList<(string Name, long Start, long End)> Times,
    IReadOnlyDictionary<string, IReadOnlyList<string>> Arguments,
    string? Gate)
{
    /// <summary>The test projects that ran, in the order they started.</summary>
    public IReadOnlyList<string> Tested => [.. Times.Select(entry => entry.Name)];

    /// <summary>The traits the integration tests' run was limited to, in order; none when it ran every class.</summary>
    public IReadOnlyList<string> Traits =>
    [
        .. Arguments["Integration.Tests"].Zip(Arguments["Integration.Tests"].Skip(1))
            .Where(pair => pair.First == "--filter-trait")
            .Select(pair => pair.Second)
            .Order(StringComparer.Ordinal),
    ];

    /// <summary>The most projects that ran at one moment.</summary>
    public int Most => Times.Max(entry => Times.Count(other => other.Start <= entry.Start && entry.Start < other.End));

    /// <summary>How many projects ran at any moment of this one's run, itself included.</summary>
    public int AtOnce(string name)
    {
        var (_, start, end) = Times.Single(entry => entry.Name == name);
        return Times.Count(other => other.Start < end && start < other.End);
    }
}
