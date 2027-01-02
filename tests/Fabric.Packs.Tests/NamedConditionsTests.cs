namespace Fabric.Packs.Tests;

/// <summary>
/// #1174: an <c>if</c> condition reads like a sentence. It has at most one <c>&amp;&amp;</c> or <c>||</c>, or is a call, a
/// property or a local with a name that says what holds. The base's architecture rule finds the C# ones that do not, and
/// everything the generator writes, and its own code, follows it.
/// </summary>
public sealed class NamedConditionsTests
{
    private const string Rule = "ConditionsAreShortOrNamed";

    private static readonly string[] SourceFolders = ["src", "tests"];

    [Fact]
    public void A_condition_with_more_than_one_and_or_or_is_found_by_file_line_and_text()
    {
        using var project = new GeneratedProject("lean-crud");

        var findings = GeneratedRules.Of(project, Rule)([("src/Probe.cs", Method("""
            if (order.PaidAt is null
                && order.DueAt < now && !order.IsCancelled)
            {
                Remind(order);
            }
            else if (order.IsPaid || (order.IsFree && order.IsSent))
            {
                Close(order);
            }

            if (orders.Any(other => other.IsPaid && other.IsSent && other.IsFree)) return;
            """))]);

        findings.Count.ShouldBe(3, string.Join(Environment.NewLine, findings));
        findings[0].ShouldStartWith("src/Probe.cs:3: this condition has 2 && or ||");
        findings[0].ShouldEndWith("if (order.PaidAt is null && order.DueAt < now && !order.IsCancelled)");
        findings[1].ShouldStartWith("src/Probe.cs:8: ");
        findings[2].ShouldStartWith("src/Probe.cs:13: ");
    }

    [Theory]
    [InlineData("if (order.NeedsReminder(now)) return;")]
    [InlineData("if (order.IsPaid && !order.IsSent) return;")]
    [InlineData("if (status is \"open\" or \"late\" or \"sent\") return;")]
    [InlineData("if (order is { IsPaid: true, IsSent: false, Lines.Count: > 0 }) return;")]
    [InlineData("var isSettled = order.IsPaid && order.IsSent && order.IsFree;\nif (isSettled) return;")]
    [InlineData("while (index < text.Length && text[index] != ':' && text[index] != ';') index++;")]
    public void A_short_or_named_condition_a_pattern_and_what_is_no_if_are_left_alone(string statements)
    {
        using var project = new GeneratedProject("lean-crud");

        GeneratedRules.Of(project, Rule)([("src/Probe.cs", Method(statements))]).ShouldBeEmpty();
    }

    /// <summary>
    /// The rule only reports until 0.18.0 (ADR-0021), so no generated project's own run would fail on a template that
    /// breaks it: this does.
    /// </summary>
    [Fact]
    public void Every_condition_the_generator_writes_is_short_or_named()
    {
        using var project = new GeneratedProject("lean-crud");
        var findings = GeneratedProjects.DistinctFiles
            .Where(written => written.File.Path.EndsWith(".cs", StringComparison.Ordinal))
            .GroupBy(written => written.Project, written => (written.File.Path, written.File.Content))
            .SelectMany(files => GeneratedRules.Of(project, Rule)([.. files]).Select(finding => $"{files.Key}: {finding}"))
            .ToList();

        findings.ShouldBeEmpty(string.Join(Environment.NewLine, findings));
    }

    /// <summary>What this class reads of the shared files, for the test that a second class's reading is recorded too.</summary>
    internal static void ReadTheGeneratedFiles() => GeneratedProjects.DistinctFiles.ShouldNotBeEmpty();

    /// <summary>The fixtures under <c>tests/fixtures</c> are packs and files of earlier releases, kept as they were.</summary>
    [Fact]
    public void Every_condition_of_the_generators_own_code_is_short_or_named()
    {
        using var project = new GeneratedProject("lean-crud");
        var sources = SourceFolders
            .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(Repository.Root, folder), "*.cs", SearchOption.AllDirectories))
            .Select(path => (Path: Path.GetRelativePath(Repository.Root, path).Replace('\\', '/'), Source: path))
            .Where(file => !file.Path.StartsWith("tests/fixtures/", StringComparison.Ordinal))
            .Where(file => !file.Path.Contains("/obj/", StringComparison.Ordinal))
            .Select(file => (file.Path, File.ReadAllText(file.Source)))
            .OrderBy(file => file.Path, StringComparer.Ordinal)
            .ToList();

        var findings = GeneratedRules.Of(project, Rule)(sources);

        sources.ShouldContain(file => file.Path == "src/Fabric.Core/Generation/Generator.cs");
        findings.ShouldBeEmpty(string.Join(Environment.NewLine, findings));
    }

    private static string Method(string statements) => $"void Probe()\n{{\n{statements}\n}}\n";
}
