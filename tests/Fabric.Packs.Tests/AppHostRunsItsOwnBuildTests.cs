using System.Text.RegularExpressions;
using Fabric.Core.Generation;
using Fabric.Core.Upgrade;
using YamlDotNet.RepresentationModel;

namespace Fabric.Packs.Tests;

/// <summary>
/// Aspire 17 adds every .NET project with <c>AddDotnetProject(name, path)</c> and builds them all in one coordinated
/// build at start (#895); <c>AddProject&lt;Projects.X&gt;</c> is obsolete, and #873's <c>AddBuiltProject</c>, which ran a
/// project from the AppHost's build, is gone with it. The generated CI's jobs end at a timeout of their own, not GitHub's
/// six hours (#872).
/// </summary>
public sealed partial class AppHostRunsItsOwnBuildTests
{
    private const string Monolith = "saas-standard-react";

    private const string Services = "saas-services-vue";

    private const string Rule = "tests/Architecture.Tests/Rules/TheAppHostRunsWhatItBuilt.cs";

    private const string RuleTemplate = "packs/base/core/templates/tests/TheAppHostRunsWhatItBuilt.cs.sbn";

    [Theory]
    [InlineData(Monolith)]
    [InlineData(Services)]
    public void No_AppHost_source_calls_AddProject_and_none_is_the_AddBuiltProject_helper(string profile)
    {
        var files = WithModules(profile, "billing", "shipping");

        var legacy = files
            .Where(file => file.Key.StartsWith("src/AppHost/", StringComparison.Ordinal) && file.Key.EndsWith(".cs", StringComparison.Ordinal))
            .Where(file => LegacyAdd().IsMatch(file.Value))
            .Select(file => file.Key)
            .ToList();
        legacy.ShouldBeEmpty();
        files.Keys.ShouldNotContain("src/AppHost/Wiring/BuiltProjects.cs");
        files["src/AppHost/AppHost.cs"].ShouldContain("AddDotnetProject(");
        files.Keys.ShouldContain(Rule);
    }

    /// <summary>
    /// The upgrade summary names a project's own AppHost and test code that uses the API Aspire 17 drops (#900); what
    /// the generator writes there must not be named, or every upgraded project would be told to change it. A project
    /// named "projects" has the root namespace Projects, which its namespace and using lines name.
    /// </summary>
    [Theory]
    [InlineData(Monolith, "shop")]
    [InlineData(Services, "shop")]
    [InlineData(Monolith, "projects")]
    [InlineData(Services, "projects")]
    public void The_upgrade_summary_names_no_AppHost_or_test_source_the_generator_writes(string profile, string name)
    {
        var named = NamedWithModules(name, profile, "billing", "shipping")
            .Where(file => (file.Key.StartsWith("src/AppHost/", StringComparison.Ordinal) || file.Key.StartsWith("tests/", StringComparison.Ordinal))
                && file.Key.EndsWith(".cs", StringComparison.Ordinal))
            .Select(file => (Path: file.Key, Usages: LegacyAspireCode.Usages(file.Value)))
            .Where(file => file.Usages.Count > 0)
            .Select(file => $"{file.Path}: {string.Join(", ", file.Usages)}")
            .ToList();

        named.ShouldBeEmpty(string.Join(Environment.NewLine, named));
    }

    [Fact]
    public void A_modular_monolith_AppHost_adds_the_host_with_AddDotnetProject()
    {
        var appHost = WithModules(Monolith, "billing")["src/AppHost/AppHost.cs"];

        appHost.ShouldContain("""var host = builder.AddDotnetProject("host", "../Host/Host.csproj")""");
    }

    [Fact]
    public void A_services_AppHost_adds_the_edge_and_every_service_with_AddDotnetProject()
    {
        var appHost = WithModules(Services, "billing")["src/AppHost/AppHost.cs"];

        appHost.ShouldContain("""builder.AddDotnetProject("host", "../Edge/Edge.csproj")""");
        appHost.ShouldContain("builder.AddDotnetProject(module, project)");
    }

    [Fact]
    public void No_pack_template_names_the_legacy_ProjectResource_or_calls_AddProject()
    {
        var named = Directory.EnumerateFiles(Path.Combine(Repository.Root, "packs"), "*.sbn", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(Repository.Root, path).Replace('\\', '/'))
            .Where(path => !path.EndsWith(".md.sbn", StringComparison.Ordinal) && path != RuleTemplate)
            .SelectMany(path => File.ReadAllLines(Path.Combine(Repository.Root, path))
                .Select((line, index) => (Path: path, Number: index + 1, Line: line)))
            .Where(entry => LegacyProjectResource().IsMatch(entry.Line) || LegacyAdd().IsMatch(entry.Line))
            .Select(entry => $"{entry.Path}:{entry.Number}: {entry.Line.Trim()}")
            .ToList();

        named.ShouldBeEmpty(string.Join(Environment.NewLine, named));
    }

    [Fact]
    public void The_integration_tests_check_that_the_app_model_holds_no_legacy_project_resource()
    {
        var tests = WithModules(Services)["tests/Integration.Tests/HostTests.cs"];

        tests.ShouldContain("public async Task Every_project_is_added_with_AddDotnetProject()");
        tests.ShouldContain(".GetProjectResources()");
        tests.ShouldNotContain("Every_project_starts_from_the_AppHosts_build");
        tests.ShouldNotContain("SuppressBuild");
    }

    [Fact]
    public void A_services_project_passes_the_rule_and_fails_it_naming_a_project_added_with_AddProject()
    {
        using var project = new GeneratedProject(Services);
        project.AddModule("billing");

        // Build first: Aspire 17 marks AddProject obsolete (CS0618), so the AppHost would not compile with the call in it.
        // The rule reads the sources when the architecture tests run (--no-build), which is the case it guards: an
        // AppHost source that calls AddProject.
        project.Build();
        project.Write("src/AppHost/Wiring/Extra.cs", """
            namespace Aspire.Hosting;

            public static class Extra
            {
                public static void AddExtra(this IDistributedApplicationBuilder builder) =>
                    builder.AddProject("extra", "../Extra/Extra.csproj");
            }

            """);

        var (exitCode, output) = project.Test("tests/Architecture.Tests/Architecture.Tests.csproj");

        exitCode.ShouldNotBe(0, output);
        output.ShouldContain("src/AppHost/Wiring/Extra.cs:6: adds a project with AddProject, which Aspire 17 makes obsolete; add it with AddDotnetProject(name, path).");
        output.ShouldNotContain("src/AppHost/AppHost.cs:");
    }

    [Theory]
    [InlineData(Monolith)]
    [InlineData(Services)]
    public void Every_job_of_the_generated_CI_has_a_timeout(string profile)
    {
        var ci = new YamlStream();
        ci.Load(new StringReader(WithModules(profile)[".github/workflows/ci.yml"]));
        var jobs = (YamlMappingNode)((YamlMappingNode)ci.Documents[0].RootNode).Children[new YamlScalarNode("jobs")];

        var timeouts = jobs.Children.ToDictionary(
            job => ((YamlScalarNode)job.Key).Value!,
            job => ((YamlMappingNode)job.Value).Children.TryGetValue(new YamlScalarNode("timeout-minutes"), out var minutes) ? ((YamlScalarNode)minutes).Value : null);

        timeouts.ShouldBe(new Dictionary<string, string?> { ["changes"] = "5", ["unit"] = "25", ["integration"] = "25", ["backend"] = "25", ["frontend"] = "10", ["e2e"] = "30" }, ignoreOrder: true);
    }

    [Fact]
    public void The_integration_fixture_reports_how_long_the_application_took_to_start_and_says_how_its_limit_was_chosen()
    {
        var fixture = WithModules(Services)["tests/Integration.Tests/AspireFixture.cs"];

        fixture.ShouldContain("profile-saas-services-vue");
        fixture.ShouldContain("Stopwatch.StartNew()");
        fixture.ShouldContain("The application started in ");
        fixture.ShouldNotContain("TimeSpan.FromMinutes(5)");
    }

    private static Dictionary<string, string> WithModules(string profile, params string[] modules) => NamedWithModules("shop", profile, modules);

    private static Dictionary<string, string> NamedWithModules(string name, string profile, params string[] modules)
    {
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, name, profile, []);
        generated.Errors.ShouldBeEmpty();
        var files = generated.Files.ToDictionary(file => file.Path, file => file.Content, StringComparer.Ordinal);
        foreach (var module in modules)
        {
            var record = FabricFile.Read(new StringReader(files[FabricFile.FileName]), FabricFile.FileName);
            var addition = Generator.AddModule(Repository.Catalog, Repository.GeneratorPacks, record, module, []);
            addition.Errors.ShouldBeEmpty();
            foreach (var file in addition.Created)
            {
                files.Add(file.Path, file.Content);
            }

            files[FabricFile.FileName] = addition.FabricYaml!;
        }

        return files;
    }

    /// <summary>A call of Aspire's legacy ways to add a .NET project: <c>AddProject</c>, by type or by path, and <c>AddCSharpApp</c>.</summary>
    [GeneratedRegex(@"\b(?:AddProject|AddCSharpApp|AddBuiltProject)\s*[<(]")]
    private static partial Regex LegacyAdd();

    /// <summary>The legacy <c>ProjectResource</c> type, named on its own rather than as <c>DotnetProjectResource</c>.</summary>
    [GeneratedRegex(@"(?<!\w)ProjectResource(?!\w)")]
    private static partial Regex LegacyProjectResource();
}
