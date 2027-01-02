using System.Reflection;
using Fabric.Core.Generation;
using Fabric.Core.Packs;

namespace Fabric.Packs.Tests;

/// <summary>
/// #1174 in the web projects: ESLint's rule <c>conditions/short-or-named</c> names an <c>if</c> condition, a Vue script's
/// and a template's <c>v-if</c> too, that has more than one <c>&amp;&amp;</c> or <c>||</c>.
/// </summary>
public sealed class NamedConditionsLintTests
{
    private const string React = "saas-standard-react";
    private const string Vue = "saas-standard-vue";
    private const string Rule = "conditions/short-or-named";

    private const string Long = "first && second && third";
    private const string Short = "first && second";

    /// <summary>
    /// Every package that is linted has the rule. It warns in fabric 0.17, as ADR-0021 has the architecture rule only
    /// report, and fails from 0.18.0: this test fails in 0.18's development until the severity says so.
    /// </summary>
    [Theory]
    [InlineData(React, 1)]
    [InlineData(Vue, 1)]
    [InlineData("industrial-event-driven-mfe", 3)]
    [InlineData("industrial-event-driven-mfe", 3, "frontend.mfe-technique=native-federation")]
    [InlineData("industrial-event-driven-mfe", 3, "frontend.mfe-technique=web-components", "frontend.design-system=web-components")]
    public void Every_lint_configuration_has_the_rule_and_fails_on_it_from_0_18_0(string profile, int packages, params string[] overrides)
    {
        using var project = new GeneratedProject(profile, overrides);
        project.AddModule("billing");
        var version = typeof(Generator).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
        var severity = Releases.IsBefore(version, "0.18.0-dev") ? "warn" : "error";

        var configurations = Directory.GetFiles(project.ProjectDirectory, "eslint.config.js", SearchOption.AllDirectories);

        configurations.Length.ShouldBe(packages);
        configurations.ShouldAllBe(path => File.ReadAllText(path).Contains($"'{Rule}': '{severity}'", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(React)]
    [InlineData(Vue)]
    public void Lint_names_a_long_condition_and_leaves_a_short_one_and_a_coalescing_one_alone(string profile)
    {
        using var project = new GeneratedProject(profile);
        var web = Path.Combine(project.ProjectDirectory, "web");
        Install(web);

        WriteConditions(project, profile, Long);
        var (_, naming) = Shell.Run(web, "pnpm", "lint");

        string[] places = profile == React
            ? ["src/lib/probe.ts", "src/components/ProbeNote.tsx"]
            : ["src/lib/probe.ts", "src/components/ProbeNote.vue"];
        places.ShouldAllBe(place => naming.Contains(place, StringComparison.Ordinal), naming);
        naming.Split(Rule).Length.ShouldBe(profile == React ? 3 : 4, naming);

        WriteConditions(project, profile, Short);
        var (exitCode, silent) = Shell.Run(web, "pnpm", "lint");

        exitCode.ShouldBe(0, silent);
        silent.ShouldNotContain(Rule, Case.Sensitive, silent);
    }

    /// <summary>
    /// What the rule finds in a generated project passes its lint while it warns, so this runs it as an error over every
    /// script, component and configuration the generator writes for any profile and any combination of the matrix.
    /// </summary>
    [Fact]
    public void Every_web_condition_the_generator_writes_is_short_or_named()
    {
        using var project = new GeneratedProject(Vue);
        Install(Path.Combine(project.ProjectDirectory, "web"));
        string[] extensions = [".js", ".mjs", ".ts", ".tsx", ".vue"];
        var files = GeneratedProjects.DistinctFiles
            .Where(written => extensions.Contains(Path.GetExtension(written.File.Path)))
            .Index()
            .ToList();
        foreach (var (index, (name, file)) in files)
        {
            project.Write($"web/app/written/{index}-{name}/{file.Path}", file.Content);
        }

        project.Write("web/app/written/eslint.config.js", """
            import { createRequire } from 'node:module';
            import app from '../eslint.config.js';

            const requireOfTheApp = createRequire(import.meta.url);
            const requireOfItsConfig = createRequire(requireOfTheApp.resolve('@vue/eslint-config-typescript'));
            const typescript = requireOfItsConfig('typescript-eslint');
            const vueParser = requireOfItsConfig('vue-eslint-parser');
            const { plugins } = app.find((entry) => entry.plugins?.conditions);

            export default [
              {
                files: ['**/*.{js,mjs,ts,tsx,vue}'],
                languageOptions: { parser: vueParser, parserOptions: { parser: typescript.parser } },
                plugins,
                rules: { 'conditions/short-or-named': 'error' },
              },
            ];
            """);

        var (exitCode, output) = Shell.Run(
            Path.Combine(project.ProjectDirectory, "web", "app"),
            "pnpm",
            "exec",
            "eslint",
            "--no-inline-config",
            "--config",
            "written/eslint.config.js",
            "written");

        files.Count.ShouldBeGreaterThan(100);
        exitCode.ShouldBe(0, output);
    }

    private static void Install(string web)
    {
        var (exitCode, output) = Shell.Run(web, "pnpm", "install");
        exitCode.ShouldBe(0, $"pnpm install:\n{output}");
    }

    private static void WriteConditions(GeneratedProject project, string profile, string condition)
    {
        project.Write(
            "web/app/src/lib/probe.ts",
            $$"""
            export function probe(first: boolean, second: boolean, third: boolean, name?: string, other?: string) {
              if ({{condition}}) return third;
              if (name ?? other ?? third) return second;
              return first;
            }

            """);
        if (profile == React)
        {
            project.Write(
                "web/app/src/components/ProbeNote.tsx",
                $$"""
                export function ProbeNote({ first, second, third }: { first: boolean; second: boolean; third: boolean }) {
                  if ({{condition}}) return null;
                  return <p>{String(third)}</p>;
                }

                """);
        }
        else
        {
            project.Write(
                "web/app/src/components/ProbeNote.vue",
                $$"""
                <script setup lang="ts">
                const { first, second, third } = defineProps<{ first: boolean; second: boolean; third: boolean }>();
                if ({{condition}}) throw new Error(String(third));
                </script>

                <template>
                  <p v-if="{{condition}}">A note</p>
                </template>

                """);
        }
    }
}
