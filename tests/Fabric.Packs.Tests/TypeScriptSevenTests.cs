using System.Text.Json;
using System.Text.RegularExpressions;
using Fabric.Core.Generation;
using YamlDotNet.RepresentationModel;

namespace Fabric.Packs.Tests;

/// <summary>
/// Generated web projects check their types with TypeScript 7 (#597): <c>@typescript/native</c> is TypeScript 7 and
/// gives <c>tsc</c>, <c>typescript</c> stays TypeScript 6 for the tools that need its API. With Vue, TypeScript 7 reads
/// the single-file components through <c>@vue/content-mapper</c>, an alpha, so CI checks them with vue-tsc too.
/// </summary>
public sealed partial class TypeScriptSevenTests
{
    private const string Native = "npm:typescript@7.1.2";

    private const string Six = "npm:@typescript/typescript6@6.0.2";

    private const string ControlStep = "vue-tsc finds nothing the build's type check missed";

    private const string React = "saas-standard-react";

    private const string Vue = "saas-standard-vue";

    private const string Remotes = "frontend.architecture=micro-frontends";

    /// <summary>Every kind of package that checks types: the app, each technique's remotes, each design system's ui.</summary>
    public static TheoryData<string, string[], string[]> Workspaces => new()
    {
        { React, [], ["app"] },
        { Vue, [], ["app"] },
        { React, ["frontend.design-system=tokens-and-components"], ["app", "packages/ui"] },
        { React, ["frontend.design-system=web-components"], ["app", "packages/ui"] },
        { Vue, ["frontend.design-system=web-components"], ["app", "packages/ui"] },
        { React, [Remotes, "frontend.design-system=tokens", "frontend.mfe-technique=module-federation"], ["app", "modules/billing"] },
        { React, [Remotes, "frontend.design-system=tokens", "frontend.mfe-technique=native-federation"], ["app", "modules/billing"] },
        { Vue, [Remotes, "frontend.design-system=tokens", "frontend.mfe-technique=native-federation"], ["app", "modules/billing"] },
        { React, [Remotes, "frontend.design-system=tokens", "frontend.mfe-technique=web-components"], ["app", "modules/billing"] },
        { Vue, [Remotes, "frontend.design-system=tokens", "frontend.mfe-technique=web-components"], ["app", "modules/billing"] },
    };

    public static TheoryData<string> WorkspaceTools => [.. Repository.Catalog.Dimensions["frontend.workspace"].Options.Keys];

    [Theory]
    [MemberData(nameof(Workspaces))]
    public void Every_package_checks_its_types_with_typescript_7_and_gives_its_tools_typescript_6(
        string profile,
        string[] choices,
        string[] packages)
    {
        using var project = new GeneratedProject(profile, choices);
        project.AddModule("billing");

        TypeCheckedPackages(project).ShouldBe(packages, ignoreOrder: true);
        foreach (var package in packages)
        {
            var manifest = Manifest(project, package);
            var versions = manifest.GetProperty("devDependencies");
            versions.GetProperty("@typescript/native").GetString().ShouldBe(Native, package);
            versions.GetProperty("typescript").GetString().ShouldBe(Six, package);

            var build = manifest.GetProperty("scripts").GetProperty("build").GetString().ShouldNotBeNull();
            build.ShouldNotContain("vue-tsc", Case.Sensitive, $"{package}: vue-tsc is CI's control, no part of the build");
            var declarations = PathOf(project, $"web/{package}/check-declarations.mjs");
            if (File.Exists(declarations))
            {
                File.ReadAllText(declarations).ShouldContain("@typescript/native/package.json", Case.Sensitive, package);
            }

            if (HasComponents(project, package))
            {
                build.ShouldContain("tsc -b --runExternalCode &&", Case.Sensitive, package);
                versions.GetProperty("@vue/content-mapper").GetString().ShouldBe("4.0.0-alpha.20", "an alpha is pinned exactly");
                manifest.GetProperty("scripts").GetProperty("typecheck:vue-tsc").GetString().ShouldNotBeNull()
                    .ShouldEndWith("vue-tsc --noEmit", Case.Sensitive, package);
            }
            else
            {
                build.ShouldNotContain("runExternalCode", Case.Sensitive, $"{package} has no single-file components");
                versions.TryGetProperty("vue-tsc", out _).ShouldBeFalse(package);
            }
        }
    }

    /// <summary>TypeScript 7 runs the code of the content mappers a tsconfig names: the one pinned package, no plugins.</summary>
    [Theory]
    [MemberData(nameof(Workspaces))]
    public void The_only_code_a_type_check_runs_is_the_pinned_content_mapper(
        string profile,
        string[] choices,
        string[] packages)
    {
        using var project = new GeneratedProject(profile, choices);
        project.AddModule("billing");

        foreach (var package in packages)
        {
            var configuration = JsonElement.Parse(File.ReadAllText(PathOf(project, $"web/{package}/tsconfig.json")));
            if (!HasComponents(project, package))
            {
                configuration.TryGetProperty("contentMappers", out _).ShouldBeFalse(package);
                continue;
            }

            configuration.TryGetProperty("extends", out _).ShouldBeFalse($"{package}: an extended tsconfig could name others");
            var mapper = configuration.GetProperty("contentMappers").EnumerateArray().ShouldHaveSingleItem(package);
            mapper.GetProperty("package").GetString().ShouldBe("@vue/content-mapper");
            mapper.TryGetProperty("options", out _).ShouldBeFalse($"{package}: options could name plugins, code of their own");
        }
    }

    [Fact]
    public void A_react_projects_tsc_is_typescript_7_and_a_planted_type_error_fails_its_build()
    {
        using var project = new GeneratedProject(React);
        Install(project);

        VersionOf(project, "app", "tsc").ShouldStartWith("Version 7.");
        ShouldFailTheBuild(project, "app", "src/planted.ts", "export const count: number = 'one';\n", "TS2322");
        ShouldFailTheBuild(project, "app", "src/Planted.tsx", "export const Planted = () => <p title={1}>one</p>;\n", "TS2322");
        ShouldFailTheBuild(project, "app", "src/planted.d.ts", "export type Planted = Missing;\n", "TS2304");
    }

    [Fact]
    public void A_vue_projects_tsc_is_typescript_7_and_a_planted_type_error_fails_its_build_wherever_it_is()
    {
        using var project = new GeneratedProject(Vue);
        Install(project);
        project.Write("web/app/src/AskedPage.vue", """
            <script setup lang="ts" generic="T extends { id: string }">
            defineProps<{ items: T[]; heading: string }>();
            defineSlots<{ row(props: { item: T }): unknown }>();
            </script>

            <template>
              <h1>{{ heading }}</h1>
              <p v-for="item in items" :key="item.id"><slot name="row" :item="item" /></p>
            </template>

            """);

        VersionOf(project, "app", "tsc").ShouldStartWith("Version 7.");
        ShouldFailTheBuild(project, "app", "src/planted.ts", "export const count: number = 'one';\n", "TS2322");
        ShouldFailTheBuild(project, "app", "src/planted.d.ts", "export type Planted = Missing;\n", "TS2304");
        ShouldFailTheBuild(project, "app", "src/PlantedPage.vue", Component("const count: number = 'one';", "{{ count }}"), "TS2322");
        ShouldFailTheBuild(project, "app", "src/PlantedPage.vue", Component("const count = 1;", "{{ count.missing }}"), "TS2339");
        ShouldFailTheBuild(project, "app", "src/PlantedPage.vue", Asking(":heading=\"1\"", "item.id"), "TS2322");
        ShouldFailTheBuild(project, "app", "src/PlantedPage.vue", Asking("", "item.id"), "TS2345");
        ShouldFailTheBuild(project, "app", "src/PlantedPage.vue", Asking("heading=\"Rows\"", "item.missing"), "TS2339");
        // vue-tsc lets this one pass: only TypeScript 7's build names a component the template does not import.
        ShouldFailTheBuild(project, "app", "src/PlantedPage.vue", Component("const count = 1;", "{{ count }}<NotImported />"), "TS2339");
        ShouldFailTheBuild(
            project,
            "app",
            "src/planted.ts",
            "import AskedPage from './AskedPage.vue';\n\nexport const page: string = AskedPage;\n",
            "TS2322");
    }

    /// <summary>TypeScript 7 fails a tag a template does not know, so Vue is told the design system's elements.</summary>
    [Fact]
    public void A_vue_screen_and_a_remotes_render_the_design_systems_elements_with_their_properties_checked()
    {
        using var project = new GeneratedProject(
            Vue,
            Remotes,
            "frontend.design-system=web-components",
            "frontend.mfe-technique=web-components");
        project.AddModule("billing");
        Install(project);

        foreach (var package in new[] { "app", "modules/billing" })
        {
            var screen = $"web/{package}/src/BadgePage.vue";
            project.Write(screen, Component("const count = 1;", "<ds-badge tone=\"primary\">{{ count }}</ds-badge>"));
            var (exitCode, output) = Shell.Run(PathOf(project, $"web/{package}"), "pnpm", "build");
            exitCode.ShouldBe(0, output);
            File.Delete(PathOf(project, screen));

            var wrong = Component("const count = 1;", "<ds-badge tone=\"loud\">{{ count }}</ds-badge>");
            ShouldFailTheBuild(project, package, "src/BadgePage.vue", wrong, "TS2322");
        }
    }

    /// <summary>TypeScript 7 checks what a v-model writes back, which vue-tsc does not: FormKit may give undefined.</summary>
    [Fact]
    public void The_dashboards_screens_with_formkit_pass_the_stricter_check_of_what_a_v_model_writes_back()
    {
        using var project = new GeneratedProject(Vue, "frontend.dashboards=user-editable", "frontend.forms=formkit");
        Install(project);

        var (exitCode, output) = Shell.Run(PathOf(project, "web/app"), "pnpm", "build");

        exitCode.ShouldBe(0, output);
        output.ShouldContain("tsc -b --runExternalCode");
        File.Exists(PathOf(project, "web/app/src/dashboards/DashboardCanvas.vue")).ShouldBeTrue();
    }

    /// <summary>
    /// The control runs what CI's own step runs, in every package with components, whichever tool runs the workspace: a
    /// second run after a green one still finds a new error, as the step goes past Nx's and Turborepo's caches.
    /// </summary>
    [Theory]
    [MemberData(nameof(WorkspaceTools))]
    public void The_generated_ci_checks_the_vue_app_and_every_remote_with_vue_tsc_on_typescript_6(string tool)
    {
        using var project = new GeneratedProject(
            Vue,
            Remotes,
            "frontend.design-system=web-components",
            "frontend.mfe-technique=web-components",
            $"frontend.workspace={tool}");
        project.AddModule("billing");
        Install(project);
        var (buildExitCode, build) = Shell.Run(PathOf(project, "web"), "pnpm", "--recursive", "--filter", "@shop/tokens", "build");
        buildExitCode.ShouldBe(0, build);
        VersionOf(project, "app", "vue-tsc").ShouldStartWith("Version 6.");

        var (exitCode, output) = RunControl(project);
        exitCode.ShouldBe(0, output);

        foreach (var package in new[] { "app", "modules/billing" })
        {
            var planted = $"web/{package}/src/PlantedPage.vue";
            project.Write(planted, Component("const count = 1;", "{{ count.missing }}"));
            (exitCode, output) = RunControl(project);
            exitCode.ShouldNotBe(0, output);
            output.ShouldContain("src/PlantedPage.vue");
            output.ShouldContain("TS2339");
            File.Delete(PathOf(project, planted));
        }
    }

    [Theory]
    [MemberData(nameof(WorkspaceTools))]
    public void The_control_is_a_step_of_a_vue_projects_frontend_job_after_the_build_and_of_no_react_projects(string tool)
    {
        var vue = FrontendSteps(Workflow(Vue, $"frontend.workspace={tool}"));

        var control = vue.FindIndex(step => step.Name == ControlStep);
        control.ShouldBeGreaterThan(vue.FindIndex(step => step.Run == "pnpm build"));
        vue[control].Run.ShouldBe("pnpm --recursive run typecheck:vue-tsc");
        vue[control].Directory.ShouldBe("web");
        vue[control].Keys.ShouldBe(["name", "run", "working-directory"], ignoreOrder: true, "no if and no continue-on-error");

        FrontendSteps(Workflow(React, $"frontend.workspace={tool}")).ShouldNotContain(step => step.Run.Contains("vue-tsc"));
    }

    /// <summary>Profile CI runs what the generated CI runs, the control included.</summary>
    [Fact]
    public void Profile_ci_runs_the_control_where_the_web_app_has_it()
    {
        var script = File.ReadAllText(Path.Combine(Repository.Root, "build", "profile-ci.sh"));

        script.ShouldContain("pnpm --recursive run typecheck:vue-tsc");
    }

    private static void ShouldFailTheBuild(
        GeneratedProject project,
        string package,
        string file,
        string content,
        string error)
    {
        project.Write($"web/{package}/{file}", content);
        var (exitCode, output) = Shell.Run(PathOf(project, $"web/{package}"), "pnpm", "build");
        File.Delete(PathOf(project, $"web/{package}/{file}"));

        exitCode.ShouldNotBe(0, $"{file}:\n{content}\n{output}");
        output.ShouldContain($"{file}(", Case.Sensitive, content);
        output.ShouldContain(error, Case.Sensitive, content);
    }

    private static string Component(string script, string template) =>
        $"""
        <script setup lang="ts">
        {script}
        </script>

        <template>
          <p>{template}</p>
        </template>

        """;

    private static string Asking(string heading, string row) =>
        $$$"""
        <script setup lang="ts">
        import AskedPage from './AskedPage.vue';

        const items = [{ id: 'a' }];
        </script>

        <template>
          <AskedPage :items="items" {{{heading}}}
            ><template #row="{ item }">{{ {{{row}}} }}</template></AskedPage
          >
        </template>

        """;

    private static (int ExitCode, string Output) RunControl(GeneratedProject project)
    {
        var step = FrontendSteps(File.ReadAllText(PathOf(project, ".github/workflows/ci.yml")))
            .Single(candidate => candidate.Name == ControlStep);
        return Shell.Run(PathOf(project, step.Directory), "bash", "-e", "-c", step.Run);
    }

    private static List<(string Name, string Run, string Directory, string[] Keys)> FrontendSteps(string workflow)
    {
        var stream = new YamlStream();
        stream.Load(new StringReader(workflow));
        var steps = (YamlSequenceNode)stream.Documents[0].RootNode["jobs"]["frontend"]["steps"];
        return
        [
            .. steps.Children.Cast<YamlMappingNode>().Select(step => (
                Scalar(step, "name"),
                Scalar(step, "run"),
                Scalar(step, "working-directory"),
                step.Children.Keys.Select(key => key.ToString()).ToArray())),
        ];
    }

    private static string Scalar(YamlMappingNode node, string key) =>
        node.Children.TryGetValue(new YamlScalarNode(key), out var value) ? value.ToString() : "";

    private static string Workflow(string profile, params string[] choices)
    {
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", profile, choices);
        generated.Errors.ShouldBeEmpty();
        return generated.Files.Single(file => file.Path == ".github/workflows/ci.yml").Content;
    }

    /// <summary>The workspace's packages whose build runs a TypeScript compiler, by their directory under web.</summary>
    private static List<string> TypeCheckedPackages(GeneratedProject project) =>
        [
            .. Directory.EnumerateFiles(PathOf(project, "web"), "package.json", SearchOption.AllDirectories)
                .Select(file => Path.GetRelativePath(PathOf(project, "web"), Path.GetDirectoryName(file)!).Replace('\\', '/'))
                .Where(package => package != ".")
                .Where(package => Manifest(project, package).GetProperty("scripts").TryGetProperty("build", out var build)
                    && Compiler().IsMatch(build.GetString()!)),
        ];

    private static JsonElement Manifest(GeneratedProject project, string package) =>
        JsonElement.Parse(File.ReadAllText(PathOf(project, $"web/{package}/package.json")));

    private static bool HasComponents(GeneratedProject project, string package) =>
        Directory.EnumerateFiles(PathOf(project, $"web/{package}"), "*.vue", SearchOption.AllDirectories).Any();

    private static string PathOf(GeneratedProject project, string relativePath) =>
        Path.Combine(project.ProjectDirectory, relativePath);

    private static void Install(GeneratedProject project)
    {
        var (exitCode, output) = Shell.Run(PathOf(project, "web"), "pnpm", "install");
        exitCode.ShouldBe(0, $"pnpm install:\n{output}");
    }

    private static string VersionOf(GeneratedProject project, string package, string compiler)
    {
        var (exitCode, output) = Shell.Run(PathOf(project, $"web/{package}"), "pnpm", "exec", compiler, "--version");
        exitCode.ShouldBe(0, output);
        return output;
    }

    [GeneratedRegex(@"\btsc\b")]
    private static partial Regex Compiler();
}
