using System.Text.RegularExpressions;

namespace Fabric.Packs.Tests;

/// <summary>
/// An assertion reached through <c>?.</c> is skipped when the value before it is null, so the test passes without
/// checking anything (#918). The generated tests assert the value is not null first, the paged-list test fails on an
/// OpenAPI document without paths, and each assertion library's architecture rule
/// <c>NoAssertionIsReachedThroughANullConditional</c> names such an assertion in a test project: report-only for one
/// minor release (ADR-0021), then failing.
/// </summary>
[Collection(FixedPorts.Name)]
public sealed partial class NullConditionalAssertionTests
{
    private const string Rule = "NoAssertionIsReachedThroughANullConditional";

    private const string RuleFile = $"templates/{Rule}.cs.sbn";

    private const string ArchitectureTests = "tests/Architecture.Tests/Architecture.Tests.csproj";

    private const string Probe = "tests/Architecture.Tests/NullConditionalProbe.cs";

    private const string ShouldlyProbe = """
        namespace Shop.Architecture.Tests;

        public static class NullConditionalProbe
        {
            public static void Check(
                string? name,
                int[]? numbers)
            {
                name?.Length.ShouldBe(3);
                numbers?[0].ShouldBe(1);
                (name?.Length).ShouldBe(3);
                name.ShouldNotBeNull().Length.ShouldBe(3);
            }
        }

        """;

    private const string AwesomeAssertionsProbe = """
        namespace Shop.Architecture.Tests;

        public static class NullConditionalProbe
        {
            public static void Check(
                string? name,
                int[]? numbers)
            {
                name?.Length.Should().Be(3);
                numbers?[0].Should().Be(1);
                (name?.Length).Should().Be(3);
                name.Should().NotBeNull().And.Value().Length.Should().Be(3);
            }
        }

        """;

    private const string SkippedProbe = "tests/Architecture.Tests/SkippedAssertionProbe.cs";

    /// <summary>
    /// Assertions a <c>?.</c> or <c>?[</c> skips without being called on it: as an argument, an index, in an interpolated
    /// string, an initialiser or a collection expression of the skipped part, levels below the conditional. A line the rule
    /// must name ends in <c>// skipped</c>; no other line may be named.
    /// </summary>
    private const string ShouldlySkippedProbe = """
        namespace Shop.Architecture.Tests;

        public static class SkippedAssertionProbe
        {
            public static void Check(
                string? actual,
                Action<string>? consume,
                Dictionary<string, int>? counts,
                List<string>? names)
            {
                consume?.Invoke(actual.ShouldNotBeNull()); // skipped
                counts?[actual.ShouldNotBeNull()].ShouldBe(1); // skipped
                names?.Take(2).ToList().Add(actual.ShouldNotBeNull()); // skipped
                consume?.Invoke($"{actual.ShouldNotBeNull()}!"); // skipped
                names?.AddRange([actual.ShouldNotBeNull()]); // skipped
                consume?.Invoke(new UriBuilder { Host = actual.ShouldNotBeNull() }.Host); // skipped
                names?.Find(name => name.Length > 1)?.ToList().Add(actual.ShouldNotBeNull()[0]); // skipped
                consume?.Invoke(Should.Throw<InvalidOperationException>(Fail).Message); // skipped
                names!.ForEach(name => consume?.Invoke(name.ShouldNotBeNull())); // skipped
                consume?.Invoke((actual.ShouldNotBeNull())); // skipped
                consume?.Invoke(actual ?? "none");
                names?.ForEach(name => name.ShouldNotBeNull());
                names?.ForEach(Local);
                consume!.Invoke(actual.ShouldNotBeNull());
                Should.NotThrow(() => consume?.Invoke("a"));
                (names?.Count).ShouldBe(1);

                static void Local(string name) => name.ShouldNotBeNull();

                static void Fail() => throw new InvalidOperationException("probe");
            }
        }

        """;

    private const string AwesomeAssertionsSkippedProbe = """
        namespace Shop.Architecture.Tests;

        public static class SkippedAssertionProbe
        {
            public static void Check(
                string? actual,
                Action<string>? consume,
                Dictionary<string, int>? counts,
                List<string>? names)
            {
                consume?.Invoke(actual.Should().NotBeNull().And.Value()); // skipped
                counts?[actual.Should().NotBeNull().And.Value()].Should().Be(1); // skipped
                names?.Take(2).ToList().Add(actual.Should().NotBeNull().And.Value()); // skipped
                consume?.Invoke($"{actual.Should().NotBeNull().And.Value()}!"); // skipped
                names?.AddRange([actual.Should().NotBeNull().And.Value()]); // skipped
                consume?.Invoke(new UriBuilder { Host = actual.Should().NotBeNull().And.Value() }.Host); // skipped
                names?.Find(name => name.Length > 1)?.ToList().Add(actual.Should().NotBeNull().And.Value()[0]); // skipped
                consume?.Invoke(FluentActions.Invoking(Fail).Should().Throw<InvalidOperationException>().Value().Message); // skipped
                names!.ForEach(name => consume?.Invoke(name.Should().NotBeNull().And.Value())); // skipped
                consume?.Invoke((actual.Should().NotBeNull().And.Value())); // skipped
                consume?.Invoke(actual ?? "none");
                names?.ForEach(name => name.Should().NotBeNull());
                names?.ForEach(Local);
                consume!.Invoke(actual.Should().NotBeNull().And.Value());
                FluentActions.Invoking(() => consume?.Invoke("a")).Should().NotThrow();
                (names?.Count).Should().Be(1);

                static void Local(string name) => name.Should().NotBeNull();

                static void Fail() => throw new InvalidOperationException("probe");
            }
        }

        """;

    private const string PathsProbeTests = """
        using System.Text.Json.Nodes;

        namespace Shop.Integration.Tests;

        public class PathsProbeTests
        {
            [Fact]
            public void A_document_without_paths_is_refused()
            {
                ListEndpointsArePagedTests.Paths(JsonNode.Parse("{}")!);
            }

            [Fact]
            public void A_document_s_paths_are_what_is_checked()
            {
                ListEndpointsArePagedTests.Paths(JsonNode.Parse("{\"paths\":{\"/billing/invoices\":{}}}")!).Count.ShouldBe(1);
            }
        }

        """;

    [Theory]
    [InlineData("backend.test.integration=aspire-fixture", "backend.test.assertions=shouldly")]
    [InlineData("backend.test.integration=testcontainers", "backend.test.assertions=shouldly")]
    [InlineData("backend.test.integration=aspire-fixture", "backend.test.assertions=awesome-assertions")]
    [InlineData("backend.test.integration=testcontainers", "backend.test.assertions=awesome-assertions")]
    public void The_host_tests_assert_an_answer_is_not_null_before_they_read_it(
        string integration,
        string assertions)
    {
        using var project = new GeneratedProject("saas-standard-react", integration, assertions);

        var hostTests = File.ReadAllText(Path.Combine(project.ProjectDirectory, "tests", "Integration.Tests", "HostTests.cs"));

        if (assertions.EndsWith("=shouldly", StringComparison.Ordinal))
        {
            hostTests.ShouldContain("me.ShouldNotBeNull().Name.ShouldBe(\"developer\");", Case.Sensitive);
            hostTests.ShouldContain("firstTenant.ShouldNotBeNull().TenantId.ShouldBe(\"tenant-a\");", Case.Sensitive);
            hostTests.ShouldContain("secondTenant.ShouldNotBeNull().TenantId.ShouldBe(\"tenant-b\");", Case.Sensitive);
        }
        else
        {
            hostTests.ShouldContain("me.Should().BeOfType<Me>().Value().Name.Should().Be(\"developer\");", Case.Sensitive);
            hostTests.ShouldContain("firstTenant.Should().BeOfType<Tenant>().Value().TenantId.Should().Be(\"tenant-a\");", Case.Sensitive);
            hostTests.ShouldContain("secondTenant.Should().BeOfType<Tenant>().Value().TenantId.Should().Be(\"tenant-b\");", Case.Sensitive);
        }
    }

    /// <summary>
    /// Every generated test file, of the profiles with the most tests and both assertion libraries: no line asserts
    /// through <c>?.</c> or <c>?[</c>. The rule itself reads the syntax; this reads lines, without a build.
    /// </summary>
    [Theory]
    [InlineData("saas-standard-react", new[] { "backend.test.assertions=shouldly" })]
    [InlineData("saas-ai-react", new[] { "backend.test.assertions=shouldly", "backend.mcp=client,server", "frontend.agent-ui=ag-ui" })]
    [InlineData("saas-ai-react", new[] { "backend.test.assertions=awesome-assertions", "backend.mcp=client,server", "frontend.agent-ui=ag-ui" })]
    [InlineData("saas-ai-react", new[] { "backend.test.assertions=shouldly", "backend.test.integration=testcontainers", "backend.mcp=client" })]
    [InlineData("saas-services-vue", new[] { "backend.test.assertions=shouldly", "frontend.agent-ui=ag-ui", "backend.llm=azure-openai", "backend.llm.agents=agent-framework" })]
    [InlineData("industrial-event-driven-mfe", new[] { "backend.test.assertions=awesome-assertions" })]
    public void No_generated_test_asserts_through_a_null_conditional(
        string profile,
        string[] overrides)
    {
        using var project = new GeneratedProject(profile, overrides);
        project.AddModule("billing");

        var reached = Directory.EnumerateFiles(Path.Combine(project.ProjectDirectory, "tests"), "*.cs", SearchOption.AllDirectories)
            .SelectMany(path => File.ReadLines(path).Select((line, index) => (path, line, index)))
            .Where(entry => AssertionThroughANullConditional().IsMatch(entry.line))
            .Select(entry => $"{Path.GetRelativePath(project.ProjectDirectory, entry.path).Replace('\\', '/')}:{entry.index + 1}: {entry.line.Trim()}")
            .ToList();

        reached.ShouldBeEmpty(string.Join(Environment.NewLine, reached));
    }

    [Theory]
    [InlineData("backend.test.assertions.shouldly", "backend.test.assertions=shouldly", ShouldlyProbe, "ShouldBe")]
    [InlineData("backend.test.assertions.awesome-assertions", "backend.test.assertions=awesome-assertions", AwesomeAssertionsProbe, "Should")]
    public void The_rule_holds_for_a_generated_project_reports_a_probe_until_its_release_and_fails_on_it_from_then_on(
        string pack,
        string assertions,
        string probe,
        string assertion)
    {
        var gate = Repository.Packs.Packs[pack].Gates.SingleOrDefault(gate => gate.File == RuleFile);
        gate.ShouldNotBeNull($"{pack} has no architecture-test gate for {RuleFile}");
        var release = gate.EnforcedFrom.ShouldNotBeNull($"{Rule} is report-only for one minor release (ADR-0021)");
        using var project = new GeneratedProject("lean-crud", assertions);
        project.AddModule("billing");
        File.Exists(Path.Combine(project.ProjectDirectory, "tests", "Architecture.Tests", "Rules", $"{Rule}.cs")).ShouldBeTrue();
        project.Build();

        var (generatedExitCode, generated) = project.Test(ArchitectureTests);

        generatedExitCode.ShouldBe(0, generated);
        generated.ShouldContain("failed: 0", customMessage: generated);
        generated.ShouldNotContain("Report-only until", customMessage: generated);

        project.Write(Probe, probe);
        project.Build();

        var (reportedExitCode, reported) = project.Test(ArchitectureTests);

        reportedExitCode.ShouldBe(0, reported);
        reported.ShouldContain($"skipped Shop.Architecture.Tests.ArchitectureRulesTests.Rule_holds(rule: \"{Rule}\")", customMessage: reported);
        reported.ShouldContain($"Report-only until fabric {release}", customMessage: reported);
        reported.ShouldContain($"{Probe}:9: {assertion} is reached through ?.", Case.Sensitive, reported);
        reported.ShouldContain($"{Probe}:10: {assertion} is reached through ?.", Case.Sensitive, reported);
        reported.ShouldNotContain($"{Probe}:11:", Case.Sensitive, reported);
        reported.ShouldNotContain($"{Probe}:12:", Case.Sensitive, reported);

        RecordGenerator(project, $"generator: {release}");
        var (enforcedExitCode, enforced) = project.Test(ArchitectureTests);

        enforcedExitCode.ShouldNotBe(0, enforced);
        enforced.ShouldContain($"failed Shop.Architecture.Tests.ArchitectureRulesTests.Rule_holds(rule: \"{Rule}\")", customMessage: enforced);
        // The failure names the first finding with either library; AwesomeAssertions' BeEmpty quotes no more than that.
        enforced.ShouldContain($"{Probe}:9: {assertion} is reached through ?.", Case.Sensitive, enforced);
        enforced.ShouldContain("failed: 1", Case.Sensitive, enforced);
    }

    /// <summary>
    /// The review of #996: the rule read only what an assertion is called on, so an assertion evaluated as an argument of
    /// a call a <c>?.</c> skips went unnamed. Every line of the probe marked <c>// skipped</c> is named, and no other: not
    /// an assertion in a lambda or local function passed to the skipped call, which is deferred either way, nor one that
    /// stands outside the conditional.
    /// </summary>
    [Theory]
    [InlineData("backend.test.assertions=shouldly", ShouldlySkippedProbe)]
    [InlineData("backend.test.assertions=awesome-assertions", AwesomeAssertionsSkippedProbe)]
    public void The_rule_names_every_assertion_a_null_conditional_skips_and_no_other(
        string assertions,
        string probe)
    {
        using var project = new GeneratedProject("lean-crud", assertions);
        project.Write(SkippedProbe, probe);
        project.Build();

        var (exitCode, output) = project.Test(ArchitectureTests);

        exitCode.ShouldBe(0, output);
        output.ShouldContain($"skipped Shop.Architecture.Tests.ArchitectureRulesTests.Rule_holds(rule: \"{Rule}\")", customMessage: output);
        var lines = probe.Split('\n');
        var expected = Enumerable.Range(1, lines.Length)
            .Where(line => lines[line - 1].EndsWith("// skipped", StringComparison.Ordinal))
            .ToList();
        expected.Count.ShouldBe(10);
        var named = Enumerable.Range(1, lines.Length)
            .Where(line => output.Contains($"{SkippedProbe}:{line}: ", StringComparison.Ordinal))
            .ToList();
        named.ShouldBe(expected, output);
    }

    /// <summary>
    /// The paged-list test reads the paths it checks through <c>ListEndpointsArePagedTests.Paths</c>; a document without
    /// <c>paths</c> fails there instead of checking nothing. Runs the integration test project (Docker), without an
    /// identity provider.
    /// </summary>
    [Fact]
    public void The_paged_list_test_fails_on_an_openapi_document_without_paths()
    {
        using var project = new GeneratedProject("lean-crud", "backend.auth=none", "backend.tenancy=none");
        project.AddModule("billing");
        project.Write("tests/Integration.Tests/PathsProbeTests.cs", PathsProbeTests);
        project.Build();

        var (exitCode, output) = project.DotNetCommand(
            new Dictionary<string, string>(),
            "test",
            "--project",
            "tests/Integration.Tests/Integration.Tests.csproj",
            "-c",
            "Release",
            "--no-build",
            "--no-ansi",
            "--filter-class",
            "Shop.Integration.Tests.PathsProbeTests");

        exitCode.ShouldNotBe(0, output);
        output.ShouldContain("failed Shop.Integration.Tests.PathsProbeTests.A_document_without_paths_is_refused", customMessage: output);
        output.ShouldContain("The OpenAPI document has no paths", customMessage: output);
        output.ShouldContain("failed: 1", customMessage: output);
        output.ShouldContain("succeeded: 1", customMessage: output);
    }

    private static void RecordGenerator(
        GeneratedProject project,
        string line)
    {
        var path = Path.Combine(project.ProjectDirectory, "fabric.yaml");
        var lines = File.ReadAllLines(path);
        lines.Count(recorded => recorded.StartsWith("generator:", StringComparison.Ordinal)).ShouldBe(1);
        File.WriteAllLines(path, lines.Select(recorded => recorded.StartsWith("generator:", StringComparison.Ordinal) ? line : recorded));
    }

    [GeneratedRegex(@"(\?\.|\?\[)[^;]*\.Should")]
    private static partial Regex AssertionThroughANullConditional();
}
