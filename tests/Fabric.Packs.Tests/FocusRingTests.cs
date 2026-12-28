using System.Text.RegularExpressions;
using Fabric.Core.Generation;

namespace Fabric.Packs.Tests;

/// <summary>
/// #1085: a focus ring is what shows the focus, so it needs 3:1 against what is around it (WCAG 2.2, 1.4.11), in a refused
/// field too. By the owner's decision there the ring keeps its form at full opacity, a refused field's is the
/// destructive colour, and with shadcn/ui or shadcn-vue the generated <c>src/theme/contrast.test.ts</c> scans
/// <c>src/</c> for it. The other UI libraries have no theme to read, so their classes are checked here.
/// </summary>
public sealed partial class FocusRingTests
{
    private const string React = "saas-standard-react";
    private const string Vue = "saas-standard-vue";
    private const string RadixHeadless = "frontend.ui-library=radix-headless";
    private const string RekaUi = "frontend.ui-library=reka-ui";
    private const string FormKit = "frontend.forms=formkit";
    private const string TanStackForm = "frontend.forms=tanstack-form";
    private const string Tokens = "frontend.design-system=tokens";
    private const string Contrast = "src/theme/contrast.test.ts";

    private static readonly string[] AgentAndDashboards =
    [
        "backend.llm=openai",
        "backend.llm.agents=agent-framework",
        "frontend.agent-ui=ag-ui",
        "frontend.dashboards=user-editable,generative",
    ];

    [Theory]
    [InlineData(React)]
    [InlineData(React, TanStackForm)]
    [InlineData(React, RadixHeadless)]
    [InlineData(React, RadixHeadless, TanStackForm)]
    [InlineData(React, RadixHeadless, Tokens)]
    [InlineData(Vue)]
    [InlineData(Vue, TanStackForm)]
    [InlineData(Vue, FormKit)]
    [InlineData(Vue, RekaUi)]
    [InlineData(Vue, RekaUi, TanStackForm)]
    [InlineData(Vue, RekaUi, FormKit)]
    [InlineData(Vue, RekaUi, FormKit, Tokens)]
    public void Every_focus_and_refused_ring_is_drawn_at_full_opacity(string profile, params string[] overrides)
    {
        var rings = Rings(profile, overrides);

        rings.ShouldNotBeEmpty();
        rings.Where(ring => ring.Class.Contains('/', StringComparison.Ordinal)).ShouldBeEmpty();
    }

    /// <summary>Slate-500 has 4.76:1 on white and red-600 4.77:1; slate-400, at full opacity too, has 2.63:1.</summary>
    [Theory]
    [InlineData(React, RadixHeadless)]
    [InlineData(React, RadixHeadless, TanStackForm)]
    [InlineData(Vue, RekaUi)]
    [InlineData(Vue, RekaUi, TanStackForm)]
    [InlineData(Vue, RekaUi, FormKit)]
    public void Without_a_theme_a_ring_is_slate_500_or_a_refused_fields_red_600(string profile, params string[] overrides)
    {
        var colours = Rings(profile, overrides).Select(ring => ring.Class[(ring.Class.LastIndexOf(':') + 1)..]).Distinct();

        colours.ShouldBeSubsetOf(["ring-slate-500", "ring-red-600"]);
    }

    /// <summary>Without a colour Tailwind draws a ring in the text's: white around the default button, on a white page.</summary>
    [Theory]
    [InlineData("focus-visible:ring-slate-500")]
    [InlineData("focus-visible:ring-primary", Tokens)]
    public void Reka_uis_button_names_its_rings_colour(string ring, params string[] overrides)
    {
        var button = Files(Vue, [RekaUi, .. overrides])["web/app/src/components/ui/BaseButton.vue"];

        button.ShouldContain($"focus-visible:ring-2 {ring} ");
    }

    /// <summary>
    /// Tailwind writes the focus-visible: classes after the group's, so a refused field's own colours would lose to them
    /// unless they name the focus as well.
    /// </summary>
    [Theory]
    [InlineData("destructive")]
    [InlineData("red-600", RekaUi)]
    [InlineData("destructive", RekaUi, Tokens)]
    public void Formkits_refused_field_keeps_its_colour_with_the_focus(string colour, params string[] overrides)
    {
        var config = Files(Vue, [FormKit, .. overrides])["web/app/src/forms/formkit.config.ts"];

        config.ShouldContain($"group-data-[errors=true]:focus-visible:border-{colour} group-data-[errors=true]:focus-visible:ring-{colour}");
    }

    /// <summary>
    /// The generated test passes in every colour scheme, and fails on a see-through ring of the project's own, on a ring
    /// an element's opacity fades and on a base layer's faint outline, naming the file and the class. In the light theme a
    /// ring is faintest on a phone's sidebar (#1092), the more so the darker the sheet's overlay.
    /// </summary>
    [Theory]
    [InlineData(React, "web/app/src/modules/OwnField.tsx", "2.00:1", "1.40:1")]
    [InlineData(Vue, "web/app/src/modules/OwnField.vue", "1.89:1", "1.38:1")]
    public void The_contrast_test_passes_every_scheme_and_fails_a_faint_ring(string profile, string ownField, string halfRing, string fifthRefused)
    {
        using var project = new GeneratedProject(profile, AgentAndDashboards);
        project.AddModule("billing");
        var web = Path.Combine(project.ProjectDirectory, "web");
        var app = Path.Combine(web, "app");
        var (installExitCode, installOutput) = Shell.Run(web, "pnpm", "install");
        installExitCode.ShouldBe(0, $"pnpm install:\n{installOutput}");

        foreach (var scheme in new[] { "orange", "green", "blue" })
        {
            project.Write("web/app/src/index.css", Files(profile, [$"frontend.color-scheme={scheme}"])["web/app/src/index.css"]);
            var (exitCode, output) = RunContrastTest(app);
            exitCode.ShouldBe(0, $"the contrast test in the {scheme} scheme:\n{output}");
            output.ShouldContain("in the light theme every focus ring in src/ has a contrast of at least 3:1, a refused field's too");
            output.ShouldContain("in the dark theme every focus ring in src/ has a contrast of at least 3:1, a refused field's too");
        }

        project.Write(ownField, """
            focus-visible:ring-ring/50 aria-invalid:ring-destructive/20 dark:aria-invalid:ring-destructive/40
            focus-visible:ring-slate-400/50
            focus-visible:ring-[var(--ring)]/[0.5]
            opacity-70 focus:ring-2 focus:ring-sidebar-ring
            ring-muted focus-visible:ring-2
            focus-visible:ring-brand
            focus-visible:ring-blue-700 dark:focus-visible:ring-blue-300 focus-visible:ring-offset-2 ring-1 ring-foreground/10
            focus-visible:ring-2 focus-visible:ring-ring ring-1 ring-foreground/20
            """);
        var styles = File.ReadAllText(Path.Combine(app, "src", "index.css"));
        project.Write("web/app/src/index.css", styles.Replace("outline-ring;", "outline-ring/50;", StringComparison.Ordinal));

        var (failingExitCode, failingOutput) = RunContrastTest(app);

        failingExitCode.ShouldNotBe(0, failingOutput);
        var file = ownField["web/app/".Length..];
        foreach (var (ring, found) in new[]
        {
            ("focus-visible:ring-ring/50", $"has {halfRing} on sidebar-glass over the dimmed page"),
            ("aria-invalid:ring-destructive/20", $"has {fifthRefused} on sidebar-glass over the dimmed page"),
            ("dark:aria-invalid:ring-destructive/40", "has 1.81:1 on glass"),
            ("focus-visible:ring-slate-400/50", "has 1."),
            ("focus-visible:ring-[var(--ring)]/[0.5]", $"has {halfRing} on sidebar-glass over the dimmed page"),
            ("focus:ring-sidebar-ring", "has 2.47:1 on glass"),
            ("focus-visible:ring-brand", "names no colour of the theme or of Tailwind"),
        })
        {
            failingOutput.ShouldContain($"{file}: {ring} {found}", customMessage: failingOutput);
        }

        failingOutput.ShouldContain($"src/index.css: outline-ring/50 has {halfRing} on sidebar-glass over the dimmed page", customMessage: failingOutput);
        failingOutput.ShouldContain($"{file}: ring-muted has 1.", customMessage: failingOutput);
        failingOutput.ShouldNotContain("ring-blue-", customMessage: failingOutput);
        failingOutput.ShouldNotContain("ring-foreground", customMessage: failingOutput);
    }

    /// <summary>
    /// #1092: on a phone the sidebar's glass lies over a page the sheet's overlay dims, which the generated test measures
    /// as dark as the overlay draws it: shadcn-vue's is darker than shadcn/ui's.
    /// </summary>
    [Theory]
    [InlineData(React, "components/ui/sheet.tsx", "bg-black/50", "0.5")]
    [InlineData(Vue, "components/ui/sheet/SheetOverlay.vue", "bg-black/80", "0.8")]
    public void The_contrast_test_dims_the_page_behind_a_phones_sidebar_as_the_sheet_does(string profile, string sheet, string overlay, string dimming)
    {
        var files = Files(profile);

        files[$"web/app/src/{sheet}"].ShouldContain($"fixed inset-0 z-50 {overlay}", customMessage: sheet);
        files[$"web/app/{Contrast}"].ShouldContain($"const dimming = {dimming};");
    }

    private static (int ExitCode, string Output) RunContrastTest(string app)
    {
        var (exitCode, output) = Shell.Run(app, "pnpm", "vitest", "run", Contrast, "--reporter=verbose");
        return (exitCode, Escapes().Replace(output, string.Empty));
    }

    /// <summary>Each class of a generated source that colours a ring for the focus or for a refused field.</summary>
    private static List<(string File, string Class)> Rings(string profile, string[] overrides) =>
    [
        .. Files(profile, [.. AgentAndDashboards, .. overrides])
            .Where(file => file.Key.StartsWith("web/app/src/", StringComparison.Ordinal) && !file.Key.Contains(".test.", StringComparison.Ordinal))
            .SelectMany(file => Ring().Matches(file.Value).Select(match => (file.Key, match.Value))),
    ];

    private static Dictionary<string, string> Files(string profile, params string[] overrides)
    {
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", profile, overrides);
        generated.Errors.ShouldBeEmpty();
        return generated.Files.ToDictionary(file => file.Path, file => file.Content);
    }

    [GeneratedRegex("""(?:[^\s"'`]*(?:focus|invalid|error)[^\s"'`]*:ring-[a-z][^\s"'`]*|(?<=@apply [^;]*)outline-[a-z][^\s;]*)""")]
    private static partial Regex Ring();

    [GeneratedRegex(@"\x1B\[[0-9;]*m")]
    private static partial Regex Escapes();
}
