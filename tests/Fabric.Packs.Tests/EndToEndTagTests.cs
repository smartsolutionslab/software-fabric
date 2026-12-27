using System.Text.Json;

namespace Fabric.Packs.Tests;

/// <summary>
/// The tags of the generated end-to-end tests (#983): every one names the module it exercises or the app, a Vitest test
/// fails one that does not, and CI's e2e job runs those a change reaches. Playwright lists the tests here instead of
/// running them, which needs no browser and no application.
/// </summary>
public sealed class EndToEndTagTests
{
    private const string Script = ".github/scripts/e2e.sh";

    /// <summary>In place of e2e.sh, whose application this test does not start: lists what it would run.</summary>
    private const string ListInstead = "set -e\ncd \"$(dirname \"$0\")/../../web/app\"\npnpm --silent e2e --list --reporter=json \"$@\"\n";

    [Theory]
    [InlineData("saas-standard-vue")]
    [InlineData("saas-standard-react")]
    [InlineData("saas-services-vue")]
    public void Every_test_is_tagged_the_check_fails_one_that_is_not_and_CI_runs_what_a_change_reaches(string profile)
    {
        using var project = new GeneratedProject(profile);
        project.AddModule("billing");
        project.AddModule("order-management");
        var web = Path.Combine(project.ProjectDirectory, "web");
        var app = Path.Combine(web, "app");
        var (installExitCode, install) = Shell.Run(web, "pnpm", "install");
        installExitCode.ShouldBe(0, install);
        File.ReadAllText(Path.Combine(project.ProjectDirectory, Script)).ShouldContain("pnpm e2e \"$@\"");
        project.Write(Script, ListInstead);

        // What a full run, a change to a page, to the shell and to one spec run.
        var all = EndToEnd(project, "full", "[\"Billing\",\"OrderManagement\"]", "[]");
        var module = EndToEnd(project, "partial", "[\"OrderManagement\"]", "[]");
        var shell = EndToEnd(project, "partial", "[]", JsonSerializer.Serialize(Specs(app)));
        var spec = EndToEnd(project, "partial", "[\"Billing\"]", "[\"web/app/e2e/sign-in.spec.ts\"]");
        var reader = EndToEnd(project, "partial", "[]", "[]");
        var none = EndToEnd(project, "partial", "[\"Archive\"]", "[]");

        all.ShouldContain(test => test.File == "sign-in.spec.ts" && test.Tags == "app");
        all.ShouldContain(test => test.File == "billing-samples.spec.ts" && test.Tags == "billing");
        all.ShouldAllBe(test => test.Tags == "app" || test.Tags == "billing" || test.Tags == "order-management");
        module.ShouldBe(all.Where(test => test.Tags == "order-management"));
        module.ShouldNotBeEmpty();
        shell.ShouldBe(all);
        reader.ShouldBe(all);
        spec.ShouldBe(all.Where(test => test.Tags == "billing" || test.File == "sign-in.spec.ts"));
        none.ShouldBeEmpty();

        // The check: the project as generated, then a test without a tag and one with a tag no module has.
        var (cleanExitCode, clean) = Shell.Run(app, "pnpm", "test", "src/e2e.test.ts");
        cleanExitCode.ShouldBe(0, clean);
        project.Write("web/app/e2e/untagged.spec.ts", Spec("a test without a tag", ""));
        project.Write("web/app/e2e/misspelt.spec.ts", Spec("a test of no module", "{ tag: ['@app', '@biling'] }, "));

        var (exitCode, output) = Shell.Run(app, "pnpm", "test", "src/e2e.test.ts");

        exitCode.ShouldNotBe(0, output);
        output.ShouldContain("untagged.spec.ts: a test without a tag: no tag");
        output.ShouldContain("misspelt.spec.ts: a test of no module: @biling is no module");
    }

    [Theory]
    [InlineData("e2e.sh.sbn")]
    [InlineData("e2e.test.ts.sbn")]
    [InlineData("ci-e2e-steps.sbn")]
    public void Both_frameworks_run_and_check_the_end_to_end_tests_alike(string template)
    {
        var vue = Path.Combine(Repository.Packs.Packs["frontend.framework.vue"].Directory, "templates", template);
        var react = Path.Combine(Repository.Packs.Packs["frontend.framework.react"].Directory, "templates", template);

        File.ReadAllText(vue).ShouldBe(File.ReadAllText(react), $"{template} differs between the frameworks");
    }

    private static string Spec(string title, string details) =>
        $"import {{ expect, test }} from '@playwright/test';\n\ntest('{title}', {details}() => {{\n  expect(1).toBe(1);\n}});\n";

    /// <summary>The specs as affected.sh lists them for a change every page sees.</summary>
    private static string[] Specs(string app) =>
    [
        .. Directory.EnumerateFiles(Path.Combine(app, "e2e"), "*.spec.ts", SearchOption.AllDirectories)
            .Select(path => $"web/app/{Path.GetRelativePath(app, path)}")
            .Order(StringComparer.Ordinal),
    ];

    /// <summary>Runs the e2e job's test step for a change, and answers with the tests Playwright would run.</summary>
    private static List<(string File, string Title, string Tags)> EndToEnd(
        GeneratedProject project,
        string scope,
        string modules,
        string specs)
    {
        var ci = new CiWorkflow(File.ReadAllText(Path.Combine(project.ProjectDirectory, CiWorkflow.File)));
        var context = new Dictionary<string, string>
        {
            ["needs.changes.outputs.scope"] = scope,
            ["needs.changes.outputs.modules"] = modules,
            ["needs.changes.outputs.e2e-specs"] = specs,
        };
        var step = ci.Steps("e2e")
            .Where(step => CiWorkflow.Scalar(step, "run")?.Contains(Script, StringComparison.Ordinal) == true)
            .ShouldHaveSingleItem();
        var (exitCode, list) = CiWorkflow.Run(step, project.ProjectDirectory, context, new Dictionary<string, string>());
        exitCode.ShouldBe(0, list);
        using var document = JsonDocument.Parse(list[list.IndexOf('{', StringComparison.Ordinal)..(list.LastIndexOf('}') + 1)]);
        return [.. document.RootElement.GetProperty("suites").EnumerateArray().SelectMany(Tests).Order()];
    }

    private static IEnumerable<(string File, string Title, string Tags)> Tests(JsonElement suite)
    {
        foreach (var spec in suite.GetProperty("specs").EnumerateArray())
        {
            var tags = string.Join(',', spec.GetProperty("tags").EnumerateArray().Select(tag => tag.GetString()));
            yield return (spec.GetProperty("file").GetString()!, spec.GetProperty("title").GetString()!, tags);
        }

        if (suite.TryGetProperty("suites", out var suites))
        {
            foreach (var test in suites.EnumerateArray().SelectMany(Tests))
            {
                yield return test;
            }
        }
    }
}
