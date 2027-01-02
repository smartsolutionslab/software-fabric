using System.Globalization;
using Fabric.Core.Generation;

namespace Fabric.Packs.Tests;

/// <summary>
/// #929: building blocks a generated project wrote by hand three to eight times each. The state packs with a server
/// cache settle a mutation to a value; TanStack Table's pack writes a list's pager of its own and, with React Router or
/// Vue Router, the list's page and page size in the address; shadcn and shadcn-vue write a failed load with a retry
/// and a hook that moves focus after a row or a dialog goes; react-hook-form and vee-validate write a form field around
/// the registry's textarea and native select. Their behaviour is tested in the generated project, with axe.
/// </summary>
public sealed class WebBuildingBlocksTests
{
    private const string React = "saas-standard-react";
    private const string Vue = "saas-standard-vue";
    private const string Lean = "lean-crud";

    private static readonly string[] ReactBlocks =
    [
        "web/app/src/lib/settle.ts",
        "web/app/src/lib/paging.ts",
        "web/app/src/components/ui/list-pager.tsx",
        "web/app/src/components/ui/load-failure.tsx",
        "web/app/src/lib/useFocusAfter.ts",
        "web/app/src/components/ui/form-field.tsx",
        "web/app/src/components/ui/textarea.tsx",
        "web/app/src/components/ui/native-select.tsx",
    ];

    private static readonly string[] VueBlocks =
    [
        "web/app/src/lib/settle.ts",
        "web/app/src/lib/paging.ts",
        "web/app/src/components/ui/ListPager.vue",
        "web/app/src/components/ui/load-failure/LoadFailure.vue",
        "web/app/src/lib/useFocusAfter.ts",
        "web/app/src/components/ui/form-field/FormField.vue",
        "web/app/src/components/ui/textarea/Textarea.vue",
        "web/app/src/components/ui/native-select/NativeSelect.vue",
    ];

    [Fact]
    public void React_with_shadcn_gets_every_building_block()
    {
        var files = Files(React);

        foreach (var path in ReactBlocks)
        {
            files.ShouldContainKey(path);
        }
    }

    [Fact]
    public void Vue_with_shadcn_vue_gets_every_building_block()
    {
        var files = Files(Vue);

        foreach (var path in VueBlocks)
        {
            files.ShouldContainKey(path);
        }
    }

    [Theory]
    [InlineData(React)]
    [InlineData(Vue)]
    [InlineData(Lean)]
    [InlineData(React, "frontend.state=zustand-tanstack-query", "frontend.api-client=orval")]
    public void Every_state_pack_with_a_server_cache_settles_a_mutation(string profile, params string[] overrides)
    {
        var files = Files(profile, overrides);

        files["web/app/src/lib/settle.ts"].ShouldContain("export async function settle");
    }

    /// <summary>
    /// With notify, the query client reports a failed refetch of a query that still shows data and a mutation without
    /// its own onError (owner, 2026-12-09, on #929); a project overrides that through the factory's parameters.
    /// </summary>
    [Theory]
    [InlineData(Lean, "web/app/src/providers/query.tsx")]
    [InlineData(Vue, "web/app/src/providers/query.ts")]
    [InlineData(React, "web/app/src/providers/query.tsx", "frontend.state=zustand-tanstack-query", "frontend.api-client=orval")]
    public void With_notify_the_query_client_reports_errors_through_hooks_the_factory_takes(string profile, string path, params string[] overrides)
    {
        var provider = Files(profile, overrides)[path];

        provider.ShouldContain("new QueryCache({ onError: onQueryError })");
        provider.ShouldContain("new MutationCache(");
        provider.ShouldContain("notify.failure(");
    }

    /// <summary>
    /// The query client sees a mutation's own onError only on its hook: TanStack Query keeps one given to mutate or
    /// mutateAsync out of the mutation's options, so the default would report that failure a second time. Lint refuses
    /// it, under the name the call is made with too, and for a hook called by another name or through a namespace
    /// (review of #954).
    /// </summary>
    [Theory]
    [InlineData(Lean)]
    [InlineData(Vue)]
    [InlineData(React, "frontend.state=zustand-tanstack-query", "frontend.api-client=orval")]
    [InlineData(Vue, "frontend.state=tanstack-query")]
    public void With_notify_lint_refuses_an_onError_given_to_mutate_or_mutateAsync(string profile, params string[] overrides)
    {
        using var project = new GeneratedProject(profile, overrides);
        var web = Path.Combine(project.ProjectDirectory, "web");
        var (installExitCode, install) = Shell.Run(web, "pnpm", "install");
        installExitCode.ShouldBe(0, install);
        var package = profile == Vue ? "@tanstack/vue-query" : "@tanstack/react-query";
        // Each line that ends in "refused" must fail lint, and no other: options lint cannot read are refused too, and a
        // save or mutate that is not a mutation's is not (review of #954).
        var probe = $$"""
            import { useMutation } from '{{package}}';
            import { useMutation as createMutation } from '{{package}}';
            import * as query from '{{package}}';
            import { usePostShopNotes } from '@/api/generated';
            import * as api from '@/api/generated';

            const queue = { mutate: (name: string, options: { onError: () => void }) => options.onError() };

            export function useSaveTwice(chosen: { onError?: () => void }) {
              const { mutate, mutateAsync: save } = useMutation({ mutationFn: async (name: string) => name });
              const onHook = useMutation({ mutationFn: async (name: string) => name, onError: () => undefined });
              const { mutate: send } = usePostShopNotes();
              const options = { onError: () => undefined };
              const quiet = { onSuccess: () => undefined };
              const named = query.useMutation({ mutationFn: async (name: string) => name });
              const indexed = query['useMutation']({ mutationFn: async (name: string) => name });
              const optional = query.useMutation?.({ mutationFn: async (name: string) => name });
              const aliased = createMutation({ mutationFn: async (name: string) => name });
              const { mutate: post } = api.usePostShopNotes();
              return (name: string) => {
                mutate(name, { onError: () => undefined }); // refused
                void save(name, { onError: () => undefined }); // refused
                onHook.mutate(name, { onError: () => undefined }); // refused
                send({ name }, { onError: () => undefined }); // refused
                onHook.mutate(name, options); // refused
                onHook.mutate(name, { ...options }); // refused
                onHook.mutate(name, chosen); // refused
                onHook.mutate(name);
                onHook.mutate(name, undefined);
                onHook.mutate(name, quiet);
                onHook.mutate(name, { ...quiet, onSettled: () => undefined });
                named.mutate(name, { onError: () => undefined }); // refused
                indexed.mutate(name, { onError: () => undefined }); // refused
                optional.mutate(name, { onError: () => undefined }); // refused
                aliased.mutate(name, { onError: () => undefined }); // refused
                post({ name }, { onError: () => undefined }); // refused
                named['mutate'](name, { onError: () => undefined }); // refused
                named.mutate?.(name, { onError: () => undefined }); // refused
                named.mutate(name, quiet);
              };
            }

            export function archive(name: string) {
              const save = (value: string, options: { onError: () => void }) => options.onError();
              save(name, { onError: () => undefined });
              queue.mutate(name, { onError: () => undefined });
            }
            """;
        project.Write("web/app/src/lib/useSaveTwice.ts", probe);
        var refused = probe.Split('\n')
            .Select((line, index) => (line, number: index + 1))
            .Where(line => line.line.TrimEnd().EndsWith("// refused", StringComparison.Ordinal))
            .Select(line => line.number);

        var (lintExitCode, lint) = Shell.Run(web, "pnpm", "lint");

        lintExitCode.ShouldNotBe(0, lint);
        LintedLines(lint, "query-errors/on-error-on-the-hook").ShouldBe(refused, lint);
        lint.ShouldContain("Give the mutation's onError to its hook");
    }

    /// <summary>
    /// A component's template calls the mutations its script declares, and lint judges those calls as it judges the
    /// script's: an onError given to mutate in a click handler is refused there too, for a hook reached through a
    /// namespace import as well (review of #954).
    /// </summary>
    [Theory]
    [InlineData(Vue)]
    [InlineData(Vue, "frontend.state=tanstack-query")]
    public void With_notify_lint_refuses_an_onError_given_to_mutate_in_a_template(string profile, params string[] overrides)
    {
        using var project = new GeneratedProject(profile, overrides);
        var web = Path.Combine(project.ProjectDirectory, "web");
        var (installExitCode, install) = Shell.Run(web, "pnpm", "install");
        installExitCode.ShouldBe(0, install);
        // Each line that ends in "refused" must fail lint, and no other: a v-for variable that shadows a mutation and a
        // function that is not a mutation's are not mutations.
        var probe = """
            <script setup lang="ts">
            import { useMutation } from '@tanstack/vue-query';
            import * as query from '@tanstack/vue-query';

            const save = useMutation({ mutationFn: async (name: string) => name });
            const { mutate } = useMutation({ mutationFn: async (name: string) => name });
            const options = { onError: () => undefined };
            const archive = (name: string, handlers: { onError: () => void }) => handlers.onError();
            const others = [{ mutate: archive }];
            const named = query.useMutation({ mutationFn: async (name: string) => name });
            </script>

            <template>
              <button type="button" @click="save.mutate('a', { onError: () => undefined })">One</button> <!-- refused -->
              <button type="button" @click="mutate('a', { onError: () => undefined })">Two</button> <!-- refused -->
              <button type="button" @click="save.mutate('a', options)">Three</button> <!-- refused -->
              <button type="button" @click="() => save.mutate('a', { ...options })">Four</button> <!-- refused -->
              <button type="button" @click="save.mutate('a', undefined)">Five</button>
              <button type="button" @click="named.mutate?.('a', { onError: () => undefined })">Eight</button> <!-- refused -->
              <button type="button" @click="named['mutate']('a', { onError: () => undefined })">Nine</button> <!-- refused -->
              <button type="button" @click="archive('a', { onError: () => undefined })">Six</button>
              <template v-for="save in others" :key="save.mutate">
                <button type="button" @click="save.mutate('a', { onError: () => undefined })">Seven</button>
              </template>
            </template>
            """;
        project.Write("web/app/src/lib/SaveTwice.vue", probe);
        var refused = probe.Split('\n')
            .Select((line, index) => (line, number: index + 1))
            .Where(line => line.line.TrimEnd().EndsWith("<!-- refused -->", StringComparison.Ordinal))
            .Select(line => line.number);

        var (lintExitCode, lint) = Shell.Run(web, "pnpm", "lint");

        lintExitCode.ShouldNotBe(0, lint);
        LintedLines(lint, "query-errors/on-error-on-the-hook").ShouldBe(refused, lint);
    }

    /// <summary>Out of scope: the other UI libraries, form libraries and routers do not get them.</summary>
    [Theory]
    [InlineData(React, "web/app/src/components/ui/load-failure.tsx", "frontend.ui-library=radix-headless")]
    [InlineData(React, "web/app/src/components/ui/list-pager.tsx", "frontend.ui-library=radix-headless")]
    [InlineData(React, "web/app/src/components/ui/form-field.tsx", "frontend.ui-library=radix-headless")]
    [InlineData(React, "web/app/src/lib/paging.ts", "frontend.routing=tanstack-router")]
    [InlineData(Vue, "web/app/src/components/ui/load-failure/LoadFailure.vue", "frontend.ui-library=reka-ui")]
    [InlineData(Vue, "web/app/src/components/ui/ListPager.vue", "frontend.ui-library=reka-ui")]
    [InlineData(Vue, "web/app/src/components/ui/form-field/FormField.vue", "frontend.ui-library=reka-ui")]
    public void Other_choices_do_not_get_the_block(string profile, string path, params string[] overrides)
    {
        Files(profile, overrides).ShouldNotContainKey(path);
    }

    [Theory]
    [InlineData(React)]
    [InlineData(Vue)]
    public void The_agent_guide_names_every_building_block(string profile)
    {
        var guide = Files(profile)["AGENTS.md"];

        foreach (var name in new[] { "settle(", "usePageAddress", "ListPager", "LoadFailure", "useFocusAfter", "FormField", "Textarea", "NativeSelect" })
        {
            guide.ShouldContain(name);
        }
    }

    /// <summary>The web app builds, lints and formats, and the building blocks' own tests and axe checks pass.</summary>
    [Theory]
    [InlineData(React)]
    [InlineData(Vue)]
    public void The_building_blocks_build_and_their_tests_pass(string profile)
    {
        var vue = profile == Vue;
        using var project = new GeneratedProject(profile);
        var plain = DataTableDetailsTests.BuildAndTest(project);

        string[] passed = vue
            ?
            [
                "src/lib/settle.test.ts > a mutation that fails settles to its error instead of throwing",
                "src/providers/query-errors.test.ts > a refetch that fails while the query still shows data is reported with notify.failure",
                "src/providers/query-errors.test.ts > a mutation without its own onError that fails is reported with notify.failure",
                "src/providers/query-errors.test.ts > a 401 the sign-in client took over is not reported, for a refetch and for a mutation",
                "src/providers/query-errors.test.ts > a 401 no sign-in client took over is reported like any other failure",
                "src/lib/paging.test.ts > choosing a page puts it in the address and keeps the rest of the address",
                "src/lib/paging.test.ts > choosing a page size starts again from the first page",
                "src/components/ui/ListPager.test.ts > a list longer than a page says which page it shows and asks for the page before and after",
                "src/components/ui/ListPager.test.ts > a page past the end of the list still offers the way back to its last page",
                "src/components/ui/ListPager.axe.test.ts > the pager has no accessibility violations axe can find on a page in between in the dark theme",
                "src/components/ui/load-failure/LoadFailure.test.ts > a failed load says so as an alert and asks the query again on Try again",
                "src/components/ui/load-failure/LoadFailure.axe.test.ts > the load failure has no accessibility violations axe can find when a load failed in the dark theme",
                "src/lib/useFocusAfter.test.ts > after a row is removed focus moves to the row that took its place",
                "src/lib/useFocusAfter.test.ts > after a dialog closes focus returns to the button that opened it",
                "src/lib/useFocusAfter.test.ts > once its component has gone it leaves focus where it is",
                "src/components/ui/form-field/FormField.test.ts > a field with an error is invalid, announces the error and is described by it",
                "src/components/ui/form-field/FormField.test.ts > with vee-validate a field shows the schema's message",
                "src/components/ui/form-field/FormField.axe.test.ts > the form fields have no accessibility violations axe can find with an error in the dark theme",
            ]
            :
            [
                "src/lib/settle.test.ts > a mutation that fails settles to its error instead of throwing",
                "src/lib/paging.test.tsx > choosing a page puts it in the address and keeps the rest of the address",
                "src/lib/paging.test.tsx > choosing a page size starts again from the first page",
                "src/lib/paging.test.tsx > choosing a page is a view transition where the browser has the API",
                "src/lib/paging.test.tsx > choosing a page size is a view transition where the browser has the API",
                "src/components/ui/list-pager.test.tsx > a list longer than a page says which page it shows and asks for the page before and after",
                "src/components/ui/list-pager.test.tsx > a page past the end of the list still offers the way back to its last page",
                "src/components/ui/list-pager.axe.test.tsx > the pager has no accessibility violations axe can find on a page in between in the dark theme",
                "src/components/ui/load-failure.test.tsx > a failed load says so as an alert and asks the query again on Try again",
                "src/components/ui/load-failure.axe.test.tsx > the load failure has no accessibility violations axe can find when a load failed in the dark theme",
                "src/lib/useFocusAfter.test.tsx > after a row is removed focus moves to the row that took its place",
                "src/lib/useFocusAfter.test.tsx > after a dialog closes focus returns to the button that opened it",
                "src/lib/useFocusAfter.test.tsx > once its component has gone it leaves focus where it is",
                "src/components/ui/form-field.test.tsx > a field with an error is invalid, announces the error and is described by it",
                "src/components/ui/form-field.test.tsx > with react-hook-form a registered field shows the schema's message and takes focus",
                "src/components/ui/form-field.axe.test.tsx > the form fields have no accessibility violations axe can find with an error in the dark theme",
            ];
        foreach (var name in passed)
        {
            plain.ShouldContain($"✓ {name}");
        }
    }

    /// <summary>The line numbers ESLint reports a rule on, in the order it reports them.</summary>
    private static IEnumerable<int> LintedLines(string lint, string rule) =>
        lint.Split('\n')
            .Where(line => line.TrimEnd().EndsWith(rule, StringComparison.Ordinal))
            .Select(line => int.Parse(line.TrimStart().Split(':')[0], CultureInfo.InvariantCulture));

    private static Dictionary<string, string> Files(string profile, params string[] overrides)
    {
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", profile, overrides);
        generated.Errors.ShouldBeEmpty();
        return generated.Files.ToDictionary(file => file.Path, file => file.Content);
    }
}
