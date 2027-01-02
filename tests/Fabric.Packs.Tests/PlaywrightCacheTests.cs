using YamlDotNet.RepresentationModel;

namespace Fabric.Packs.Tests;

/// <summary>
/// The generated e2e job keeps Playwright's Chromium and the .deb files of its system libraries in the Actions cache
/// (#1145): a download that stalls costs the run minutes, so a hit leaves apt the package lists and what Ubuntu updated since.
/// </summary>
public sealed class PlaywrightCacheTests : IDisposable
{
    private const string Install = "pnpm exec playwright install --with-deps chromium";
    private const string Browser = "~/.cache/ms-playwright";
    private const string Packages = "~/.cache/playwright-debs";
    private const string Archives = "/var/cache/apt/archives";

    private readonly string work = Directory.CreateTempSubdirectory("fabric-playwright-").FullName;

    public static TheoryData<string> Profiles { get; } = ["saas-standard-react", "saas-standard-vue"];

    [Theory]
    [MemberData(nameof(Profiles))]
    public void The_cache_key_is_the_runner_image_and_the_Playwright_version_the_project_installed(string profile)
    {
        var steps = CiWorkflow.Of(profile).Steps("e2e");
        var cache = Cache(steps);
        InstallPlaywright("9.8.7");

        var (exitCode, output, outputs) = RunVersionStep(steps);

        exitCode.ShouldBe(0, output);
        var key = CiWorkflow.Scalar(CiWorkflow.Value(cache, "with")!, "key").ShouldNotBeNull();
        CiExpression.Expand(key, outputs).ShouldBe("playwright-chromium-ubuntu24-20261220.1.0-9.8.7");
    }

    [Theory]
    [MemberData(nameof(Profiles))]
    public void Without_an_installed_Playwright_the_job_fails_before_it_asks_the_cache(string profile)
    {
        var (exitCode, output, outputs) = RunVersionStep(CiWorkflow.Of(profile).Steps("e2e"));

        exitCode.ShouldNotBe(0, output);
        output.ShouldContain("@playwright/test");
        outputs.ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(Profiles))]
    public void A_cold_cache_is_filled_after_the_installation_and_a_hit_hands_apt_its_packages_before_it(string profile)
    {
        var steps = CiWorkflow.Of(profile).Steps("e2e");
        var cache = Cache(steps);
        var paths = CiWorkflow.Scalar(CiWorkflow.Value(cache, "with")!, "path").ShouldNotBeNull();
        paths.Split('\n', StringSplitOptions.RemoveEmptyEntries).ShouldBe([Browser, Packages]);

        var cold = ScriptsAfter(cache, steps, hit: "");
        var hit = ScriptsAfter(cache, steps, hit: "true");

        cold.Count.ShouldBe(2, string.Join("\n---\n", cold));
        cold[0].ShouldBe(Install);
        cold[1].ShouldContain($"find {Archives} ");
        cold[1].ShouldContain($"cp -t {Packages} ");
        hit.Count.ShouldBe(2, string.Join("\n---\n", hit));
        hit[0].ShouldContain($"find {Packages} ");
        hit[0].ShouldContain($"sudo cp -t {Archives} ");
        hit[1].ShouldBe(Install);
    }

    public void Dispose() => Directory.Delete(work, recursive: true);

    private static YamlMappingNode Cache(IReadOnlyList<YamlMappingNode> steps) =>
        steps.Where(step => CiWorkflow.Scalar(step, "uses")?.StartsWith("actions/cache@", StringComparison.Ordinal) == true)
            .ShouldHaveSingleItem("the e2e job has no step that keeps Playwright's browser in the cache");

    /// <summary>The scripts that run between the cache step and the tests, when the cache step says this of a hit.</summary>
    private static List<string> ScriptsAfter(YamlMappingNode cache, IReadOnlyList<YamlMappingNode> steps, string hit)
    {
        var id = CiWorkflow.Scalar(cache, "id").ShouldNotBeNull();
        var context = new Dictionary<string, string> { [$"steps.{id}.outputs.cache-hit"] = hit };
        return
        [
            .. steps.SkipWhile(step => step != cache).Skip(1)
                .TakeWhile(step => CiWorkflow.Scalar(step, "name") != "End-to-end tests")
                .Where(step => CiExpression.Runs(CiWorkflow.Scalar(step, "if"), context, succeeded: true, cancelled: false))
                .Select(step => CiWorkflow.Scalar(step, "run").ShouldNotBeNull(CiWorkflow.Name(step)).Trim()),
        ];
    }

    private void InstallPlaywright(string version)
    {
        var package = Directory.CreateDirectory(Path.Combine(work, "web", "app", "node_modules", "@playwright", "test")).FullName;
        File.WriteAllText(Path.Combine(package, "package.json"), $$"""{ "name": "@playwright/test", "version": "{{version}}" }""");
    }

    /// <summary>Runs the step that works out the key, on a runner of a known image, and answers with its outputs.</summary>
    private (int ExitCode, string Output, Dictionary<string, string> Outputs) RunVersionStep(IReadOnlyList<YamlMappingNode> steps)
    {
        var step = steps.TakeWhile(step => step != Cache(steps)).Last();
        var id = CiWorkflow.Scalar(step, "id").ShouldNotBeNull(CiWorkflow.Name(step));
        var directory = Directory.CreateDirectory(Path.Combine(work, CiWorkflow.Scalar(step, "working-directory").ShouldNotBeNull())).FullName;
        var file = Path.Combine(work, "output");
        File.WriteAllText(file, "");
        var runner = new Dictionary<string, string>
        {
            ["GITHUB_OUTPUT"] = file,
            ["ImageOS"] = "ubuntu24",
            ["ImageVersion"] = "20261220.1.0",
        };
        var (exitCode, output) = CiWorkflow.Run(step, directory, new Dictionary<string, string>(), runner);
        var outputs = File.ReadAllLines(file).Select(line => line.Split('=', 2)).ToDictionary(line => $"steps.{id}.outputs.{line[0]}", line => line[1]);
        return (exitCode, output, outputs);
    }
}
