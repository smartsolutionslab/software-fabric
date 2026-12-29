using System.Text.RegularExpressions;

namespace Fabric.Packs.Tests;

/// <summary>
/// The tags of the generated integration tests (#984): every class names the modules whose change can alter it, any
/// module's or the platform, an architecture rule names one that does not, and <c>test.sh --modules</c> runs those a
/// change reaches, with every test framework. Classes of this test's own are run here in place of the generated ones, which
/// need Docker.
/// </summary>
public sealed partial class IntegrationTestTagTests
{
    private const string Folder = "tests/Integration.Tests";
    private const string Rule = "IntegrationTestsDeclareTheirModules";
    private const string ArchitectureTests = "tests/Architecture.Tests/Architecture.Tests.csproj";

    /// <summary>In place of <c>dotnet</c>: only the integration tests run, with what test.sh gives them, and each test is named.</summary>
    private const string IntegrationTestsOnly = """
        #!/usr/bin/env bash
        case "$*" in
          "test --project tests/Integration.Tests/"*) exec "$DOTNET" "$@" --no-ansi --output Detailed ;;
        esac
        """;

    /// <summary>What each class a project has once declares, by its name.</summary>
    private static readonly Dictionary<string, string[]> Expected = new()
    {
        ["HostTests"] = ["Module=All"],
        ["OpenApiDocumentTests"] = ["Module=All"],
        ["ListEndpointsArePagedTests"] = ["Module=All"],
        ["McpEndpointTests"] = ["Module=All"],
        ["DashboardsTests"] = ["Module=All"],
        ["GenerativeDashboardsTests"] = ["Module=All"],
        ["AgentUiTests"] = ["Module=Assistant"],
        ["DirectoryTests"] = ["Scope=Platform"],
        ["BrowserIssuerTests"] = ["Scope=Platform"],
        ["GrpcEndpointTests"] = ["Scope=Platform"],
        ["EmailTests"] = ["Scope=Platform"],
        ["BlobStoreTests"] = ["Scope=Platform"],
    };

    public static TheoryData<string, string[]> Generations => new()
    {
        { "saas-ai-react", ["backend.authorization=roles,claims", "backend.mcp=client,server", "frontend.realtime=signalr", "backend.email=smtp", "backend.blob-storage=azure-blob"] },
        { "saas-ai-react", ["backend.test.integration=testcontainers", "backend.test.framework=nunit", "frontend.realtime=sse"] },
        { "saas-standard-react", ["backend.auth=entra-id", "frontend.auth-client=msal", "backend.api-protocols=rest,grpc", "backend.test.framework=tunit"] },
        { "saas-standard-vue", ["backend.test.integration=testcontainers", "backend.test.framework=tunit"] },
        { "saas-services-vue", ["frontend.realtime=signalr"] },
        { "lean-crud", ["frontend.realtime=sse", "backend.auth=none", "backend.tenancy=none"] },
    };

    [Theory]
    [MemberData(nameof(Generations))]
    public void Every_generated_class_declares_whose_change_can_alter_it(string profile, string[] overrides)
    {
        using var project = new GeneratedProject(profile, overrides);
        project.AddModule("billing");
        // With services the event stream carries every service's events, in one host only the host's own.
        var events = profile == "saas-services-vue" ? "Module=All" : "Scope=Platform";

        var classes = Directory.EnumerateFiles(Path.Combine(project.ProjectDirectory, Folder), "*Tests.cs")
            .ToDictionary(path => Path.GetFileNameWithoutExtension(path), path => Tags(File.ReadAllText(path)));

        classes.ShouldContainKey("HostTests");
        classes.ShouldContainKey("BillingSamplesTests");
        foreach (var (name, tags) in classes)
        {
            var ofModule = ModuleClass().Match(name);
            string[] expected = name == "ServerEventsTests" ? [events]
                : ofModule.Success ? [$"Module={ofModule.Groups[1].Value}"]
                : Expected.GetValueOrDefault(name) ?? [];
            tags.ShouldBe(expected, $"{profile}: {name}");
        }
    }

    /// <summary>What no generation above reaches: every template a pack writes there tags each class in it.</summary>
    [Fact]
    public void Every_template_of_a_class_in_the_integration_tests_tags_it()
    {
        var templates = Repository.Packs.Packs.Values
            .SelectMany(pack => pack.Files
                .Where(file => file.Target.StartsWith(Folder, StringComparison.Ordinal) && file.Target.EndsWith("Tests.cs", StringComparison.Ordinal))
                .Select(file => Path.Combine(pack.Directory, file.Template)))
            .ToList();
        var ofProfiles = Directory.EnumerateFiles(Path.Combine(Repository.Root, "build", "profile-ci"), "*Tests.cs", SearchOption.AllDirectories)
            .Where(path => path.Contains("Integration.Tests", StringComparison.Ordinal));

        templates.Count.ShouldBeGreaterThan(10);
        foreach (var path in templates.Concat(ofProfiles))
        {
            var source = File.ReadAllText(path);
            Tagged().Count(source).ShouldBe(TestClass().Count(source), $"{path}: every class needs its tag right above it");
        }
    }

    [Theory]
    [InlineData("xunit", "aspire-fixture", "Trait")]
    [InlineData("nunit", "aspire-fixture", "Property")]
    [InlineData("tunit", "aspire-fixture", "Property")]
    [InlineData("xunit", "testcontainers", "Trait")]
    public void One_module_runs_its_classes_and_those_of_every_module_and_the_rule_names_a_class_without_a_tag(
        string framework,
        string integration,
        string trait)
    {
        using var project = new GeneratedProject("lean-crud", $"backend.test.framework={framework}", $"backend.test.integration={integration}");
        project.AddModule("billing");
        project.AddModule("shipping");
        var attribute = framework == "xunit" ? "Fact" : "Test";
        var generated = Directory.EnumerateFiles(Path.Combine(project.ProjectDirectory, Folder), "*.cs")
            .ToDictionary(path => path, File.ReadAllText);
        foreach (var path in generated.Keys)
        {
            File.Delete(path);
        }

        var probes = new (string Name, string Tags)[]
        {
            ("Billing", $"[{trait}(\"Module\", \"Billing\")]\n"),
            ("Shipping", $"[{trait}(\"Module\", \"Shipping\")]\n"),
            ("Both", $"[{trait}(\"Module\", \"Billing\")]\n[{trait}(\"Module\", \"Shipping\")]\n"),
            ("Every", $"[{trait}(\"Module\", \"All\")]\n"),
            ("Shared", $"[{trait}(\"Scope\", \"Platform\")]\n"),
        };
        foreach (var (name, tags) in probes)
        {
            project.Write($"{Folder}/{name}ProbeTests.cs", Probe(name, tags, attribute));
        }

        project.Build();

        Ran(project, "--modules", "Billing").ShouldBe(["Billing", "Both", "Every"]);
        Ran(project, "--modules", "Billing,Shipping").ShouldBe(["Billing", "Both", "Every", "Shipping"]);
        Ran(project, "--source", $"{Folder}/SharedProbeTests.cs").ShouldBe(["Shared"]);
        Ran(project).ShouldBe(["Billing", "Both", "Every", "Shared", "Shipping"]);

        // The rule reads the sources: the generated classes with tagged probes, then with three it has to name.
        foreach (var (path, source) in generated)
        {
            File.WriteAllText(path, source);
        }

        var (cleanExitCode, clean) = project.Test(ArchitectureTests);
        cleanExitCode.ShouldBe(0, clean);
        clean.ShouldNotContain($"{Folder}/");
        project.Write($"{Folder}/UntaggedTests.cs", Probe("Untagged", "", attribute));
        project.Write($"{Folder}/MisspeltTests.cs", Probe("Misspelt", $"[{trait}(\"Module\", \"Biling\")]\n", attribute));
        project.Write($"{Folder}/DerivedTests.cs", $"namespace Shop.Integration.Tests;\n\npublic class DerivedTests : UntaggedProbeTests;\n");
        project.Write($"{Folder}/Helper.cs", "namespace Shop.Integration.Tests;\n\npublic class Helper;\n");

        RecordGenerator(project, "0.14.0");
        var (reportedExitCode, reported) = project.Test(ArchitectureTests);
        RecordGenerator(project, "0.15.0");
        var (enforcedExitCode, enforced) = project.Test(ArchitectureTests);

        reportedExitCode.ShouldBe(0, reported);
        reported.ShouldContain("Report-only until fabric 0.15.0");
        enforcedExitCode.ShouldNotBe(0, enforced);
        enforced.ShouldContain("failed: 1");
        foreach (var output in new[] { reported, enforced })
        {
            output.ShouldContain($"{Folder}/UntaggedTests.cs:3: UntaggedProbeTests: no tag");
            output.ShouldContain($"{Folder}/DerivedTests.cs:3: DerivedTests: no tag");
            output.ShouldContain($"{Folder}/MisspeltTests.cs:4: MisspeltProbeTests: Module=Biling is no module");
            output.ShouldNotContain("Helper.cs");
            output.ShouldNotContain("BillingProbeTests");
        }
    }

    private static string Probe(string name, string tags, string attribute) =>
        $"namespace Shop.Integration.Tests;\n\n{tags}public class {name}ProbeTests\n{{\n    [{attribute}]\n    public void {name}_probe_ran() => 1.ShouldBe(1);\n}}\n";

    /// <summary>The names of the probes test.sh ran, sorted.</summary>
    private static IReadOnlyList<string> Ran(GeneratedProject project, params string[] arguments)
    {
        var bin = Directory.CreateTempSubdirectory("fabric-integration-tags-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(bin, "dotnet"), IntegrationTestsOnly + "\n");
            Shell.Run(bin, "chmod", "+x", "dotnet").ExitCode.ShouldBe(0);
            var environment = new Dictionary<string, string>
            {
                ["PATH"] = $"{bin}:{Environment.GetEnvironmentVariable("PATH")}",
                ["DOTNET"] = Shell.Run(bin, "bash", "-c", "command -v dotnet").Output.Trim(),
            };

            var (exitCode, output) = Shell.Run(project.ProjectDirectory, environment, "bash", [".github/scripts/test.sh", .. arguments]);

            exitCode.ShouldBe(0, output);
            return [.. ProbeName().Matches(output).Select(match => match.Groups[1].Value).Distinct().Order(StringComparer.Ordinal)];
        }
        finally
        {
            Directory.Delete(bin, recursive: true);
        }
    }

    private static string[] Tags(string source) =>
        [.. Tag().Matches(source).Select(match => $"{match.Groups[1].Value}={match.Groups[2].Value}")];

    private static void RecordGenerator(GeneratedProject project, string version)
    {
        var record = Path.Combine(project.ProjectDirectory, "fabric.yaml");
        File.WriteAllLines(record, File.ReadAllLines(record).Select(line =>
            line.StartsWith("generator: ", StringComparison.Ordinal) ? $"generator: {version}" : line));
    }

    [GeneratedRegex("""(?m)^\[(?:Trait|Property)\("(Module|Scope)", "(\w+)"\)\]$""")]
    private static partial Regex Tag();

    /// <summary>A class every module has one of, named after the module.</summary>
    [GeneratedRegex("^(.+)(?:Samples|Role|Claim)Tests$")]
    private static partial Regex ModuleClass();

    [GeneratedRegex(@"(\w+)_probe_ran")]
    private static partial Regex ProbeName();

    [GeneratedRegex(@"(?m)^public (?:sealed )?class .*Tests\b")]
    private static partial Regex TestClass();

    [GeneratedRegex("""(?m)^(?:\{\{ .*test_trait .*\}\}|\[Trait\(.*\)\])\n(?:\{\{~ integration_fixture_attributes ~\}\}\n)?public (?:sealed )?class .*Tests\b""")]
    private static partial Regex Tagged();
}
