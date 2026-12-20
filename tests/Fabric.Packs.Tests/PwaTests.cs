namespace Fabric.Packs.Tests;

/// <summary>
/// frontend.pwa.yes (#278): vite-plugin-pwa builds a service worker and a web app manifest, registered by a script it writes
/// into index.html; the worker keeps the app shell and never /api or the identity provider.
/// </summary>
public sealed class PwaTests
{
    private const string Pwa = "frontend.pwa=yes";

    [Theory]
    [InlineData("saas-standard-react")]
    [InlineData("saas-standard-vue")]
    public void The_build_emits_a_service_worker_and_a_manifest_that_index_html_registers(string profile)
    {
        using var project = new GeneratedProject(profile, Pwa);
        project.AddModule("billing");
        var web = Path.Combine(project.ProjectDirectory, "web");
        foreach (var step in new[] { "install", "build", "lint", "test" })
        {
            var (exitCode, output) = Shell.Run(web, "pnpm", step);
            exitCode.ShouldBe(0, $"pnpm {step}:\n{output}");
        }

        var (formatExitCode, format) = Shell.Run(Path.Combine(web, "app"), "pnpm", "format:check");
        formatExitCode.ShouldBe(0, $"pnpm format:check:\n{format}");

        var dist = Path.Combine(web, "app", "dist");
        File.Exists(Path.Combine(dist, "sw.js")).ShouldBeTrue("dist/sw.js");
        File.Exists(Path.Combine(dist, "manifest.webmanifest")).ShouldBeTrue("dist/manifest.webmanifest");
        var index = File.ReadAllText(Path.Combine(dist, "index.html"));
        index.ShouldContain("<link rel=\"manifest\" href=\"/manifest.webmanifest\">");
        index.ShouldContain("src=\"/registerSW.js\"");

        // Navigations to anything the dev proxy forwards (/api...) are the host's, never the shell's.
        File.ReadAllText(Path.Combine(dist, "sw.js")).ShouldContain("denylist:[/^\\/api/]");
    }

    /// <summary>
    /// The worker precaches a file of up to 5 MiB (#1009, owner decision): an app whose libraries make one chunk larger than
    /// Workbox's default 2 MiB still builds and keeps its whole shell offline, and a file past 5 MiB still fails the build.
    /// A large SVG in public/ stands in for the chunk: the precache takes every built SVG.
    /// </summary>
    [Theory]
    [InlineData("saas-standard-react")]
    [InlineData("saas-standard-vue")]
    public void The_build_precaches_a_file_of_up_to_five_mebibytes_and_fails_on_a_larger_one(string profile)
    {
        using var project = new GeneratedProject(profile, Pwa);
        var web = Path.Combine(project.ProjectDirectory, "web");
        var app = Path.Combine(web, "app");
        var (installExitCode, install) = Shell.Run(web, "pnpm", "install");
        installExitCode.ShouldBe(0, $"pnpm install:\n{install}");

        File.WriteAllText(Path.Combine(app, "public", "large.svg"), Svg(3 * 1024 * 1024));
        var (exitCode, output) = Shell.Run(app, "pnpm", "build");
        exitCode.ShouldBe(0, $"pnpm build with a 3 MiB file:\n{output}");
        File.ReadAllText(Path.Combine(app, "dist", "sw.js")).ShouldContain("large.svg");

        File.WriteAllText(Path.Combine(app, "public", "large.svg"), Svg(6 * 1024 * 1024));
        var (tooLargeExitCode, tooLarge) = Shell.Run(app, "pnpm", "build");
        tooLargeExitCode.ShouldNotBe(0, $"pnpm build with a 6 MiB file:\n{tooLarge}");
        tooLarge.ShouldContain("maximumFileSizeToCacheInBytes", customMessage: tooLarge);
    }

    /// <summary>
    /// The production build under vite preview, in Chromium: once the worker has the page, the shell reloads offline from
    /// its precache, and a navigation to anything the dev proxy forwards to the host (/api, /api/...) is never answered
    /// with the shell.
    /// </summary>
    private const string OfflineBuildCheck = """
        import { chromium } from '@playwright/test';
        import { preview } from 'vite';

        const server = await preview({ preview: { port: 0 }, logLevel: 'silent' });
        const url = server.resolvedUrls.local[0];
        const browser = await chromium.launch();
        try {
          const context = await browser.newContext();
          const page = await context.newPage();
          await page.goto(url);
          await page.waitForFunction(() => navigator.serviceWorker.controller !== null, null, { timeout: 15_000 });

          await context.setOffline(true);
          await page.reload();
          await page.getByRole('heading', { name: 'shop' }).waitFor({ timeout: 5_000 });
          console.log('shell offline: loaded');

          for (const path of ['/api', '/api?page=1', '/api/me']) {
            const outcome = await page.goto(new URL(path, url).href).then(
              () => 'answered with the shell',
              () => 'unreachable',
            );
            console.log(`${path} offline: ${outcome}`);
          }
        } finally {
          await browser.close();
          await server.close();
        }
        """;

    [Fact]
    public void The_built_shell_reloads_offline_and_a_navigation_to_api_is_never_answered_with_it()
    {
        using var project = new GeneratedProject("saas-standard-react", Pwa, "backend.auth=none", "backend.tenancy=none");
        var web = Path.Combine(project.ProjectDirectory, "web");
        foreach (var step in new[] { "install", "build" })
        {
            var (exitCode, output) = Shell.Run(web, "pnpm", step);
            exitCode.ShouldBe(0, $"pnpm {step}:\n{output}");
        }

        project.Write("web/app/offline-build.mjs", OfflineBuildCheck);
        var (checkExitCode, check) = Shell.Run(Path.Combine(web, "app"), "node", "offline-build.mjs");

        checkExitCode.ShouldBe(0, check);
        check.ShouldContain("shell offline: loaded");
        check.ShouldContain("/api offline: unreachable");
        check.ShouldContain("/api?page=1 offline: unreachable");
        check.ShouldContain("/api/me offline: unreachable");
    }

    /// <summary>
    /// #944: a page the worker never controls failed the offline test on the test's own 30 s timeout, which says nothing of
    /// the worker. The wait ends first, and what it last saw (controlled, registered, installing, waiting, active) is its
    /// failure, as it is when the reload once the worker is active is not the worker's.
    /// </summary>
    [Theory]
    [InlineData()]
    [InlineData("backend.auth=none", "backend.tenancy=none")]
    public void The_offline_test_waits_for_the_worker_less_than_its_own_timeout_and_its_failure_names_the_workers_state(params string[] overrides)
    {
        using var project = new GeneratedProject("saas-standard-react", [Pwa, .. overrides]);
        var spec = File.ReadAllText(Path.Combine(project.ProjectDirectory, "web", "app", "e2e", "offline.spec.ts"));

        spec.ShouldContain("await expect.poll(worker, { timeout: 20_000 }).toContain('\"active\":\"activated\"');");
        spec.ShouldContain("expect(await worker()).toContain('\"controlled\":true');");
        spec.ShouldContain("controlled: navigator.serviceWorker.controller !== null,");
        spec.ShouldContain("registered: registration !== undefined,");
        spec.ShouldContain("installing: registration?.installing?.state ?? null,");
        spec.ShouldContain("waiting: registration?.waiting?.state ?? null,");
        spec.ShouldContain("active: registration?.active?.state ?? null,");
        spec.ShouldNotContain("timeout: 30_000");
        File.ReadAllText(Path.Combine(project.ProjectDirectory, "web", "app", "playwright.config.ts")).ShouldNotContain("timeout");
    }

    /// <summary>
    /// The sign-in's way back to the app, in the order CI met (#944), put where the offline test signs in: the page that
    /// registered the worker leaves for the identity provider while the worker installs, and the page the provider sends
    /// back to is still loading when the worker activates. clients.claim() passes over a page that is still loading.
    /// The dev server holds the worker's precache request (<see cref="SignInRaceRun"/>), so the worker stays installing
    /// for as long as the race needs; every wait is for an event, none for a while.
    /// </summary>
    private const string SignInReturnsWhileTheWorkerInstalls = """
          const signInRace = (step: string) => fetch(new URL(`/__sign-in-race/${step}`, process.env.E2E_BASE_URL));
          const registration = () =>
            page.evaluate(async () => {
              const registration = await navigator.serviceWorker.getRegistration();
              return JSON.stringify({
                registered: registration !== undefined,
                installing: registration?.installing?.state ?? null,
                waiting: registration?.waiting?.state ?? null,
                active: registration?.active?.state ?? null,
              });
            });
          await page.goto('/');
          await signInRace('precache-requested');
          await expect.poll(registration).toContain('"installing":"installing"');
          await page.route('**/?code=stand-in', async (route) => {
            await signInRace('release-precache');
            const [serviceWorker] = context.serviceWorkers();
            await serviceWorker.evaluate(
              () =>
                new Promise<void>((resolve) => {
                  const { registration } = self as unknown as { registration: ServiceWorkerRegistration };
                  const activated = () => registration.active?.state === 'activated' && resolve();
                  [registration.installing, registration.waiting, registration.active].forEach((worker) =>
                    worker?.addEventListener('statechange', activated),
                  );
                  activated();
                }),
            );
            await route.continue();
          });
          await page.goto('/?code=stand-in');

        """;

    /// <summary>
    /// Runs the harness spec against the dev server, as the generated CI's e2e step runs the AppHost's. The server holds
    /// the worker's precache request, the one request for /index.html (a navigation asks for /), until the spec releases
    /// it, and tells the spec when it arrives.
    /// </summary>
    private const string SignInRaceRun = """
        import { spawn } from 'node:child_process';
        import { once } from 'node:events';
        import { createServer } from 'vite';

        let precacheRequested = () => {};
        const requested = new Promise((resolve) => (precacheRequested = resolve));
        let releasePrecache = () => {};
        const released = new Promise((resolve) => (releasePrecache = resolve));
        const holdThePrecache = {
          name: 'sign-in-race',
          configureServer(server) {
            server.middlewares.use(async (request, response, next) => {
              const path = new URL(request.url, 'http://localhost').pathname;
              if (path === '/__sign-in-race/precache-requested') {
                await requested;
                response.end();
              } else if (path === '/__sign-in-race/release-precache') {
                releasePrecache();
                response.end();
              } else {
                if (path === '/index.html') {
                  precacheRequested();
                  await released;
                }
                next();
              }
            });
          },
        };

        const server = await createServer({ plugins: [holdThePrecache], server: { port: 0, strictPort: true }, logLevel: 'silent' });
        await server.listen();
        // Not spawnSync: the dev server answers from this process's event loop.
        const run = spawn('pnpm', ['exec', 'playwright', 'test', 'e2e/sign-in-race.spec.ts', '--reporter=line'], {
          stdio: 'inherit',
          env: { ...process.env, E2E_BASE_URL: server.resolvedUrls.local[0] },
        });
        const [status] = await once(run, 'exit');
        await server.close();
        process.exit(status ?? 1);
        """;

    /// <summary>
    /// #944: the offline test's wait for the worker, run after a sign-in that came back while the worker installed. The
    /// worker activates, but the page it never claimed is controlled only by a navigation after that.
    /// </summary>
    [Fact]
    public void The_offline_tests_wait_ends_with_a_controlled_page_when_the_sign_in_comes_back_while_the_worker_installs()
    {
        using var project = new GeneratedProject("saas-standard-react", Pwa, "backend.auth=none", "backend.tenancy=none");
        var web = Path.Combine(project.ProjectDirectory, "web");
        var (installExitCode, install) = Shell.Run(web, "pnpm", "install");
        installExitCode.ShouldBe(0, install);

        // The offline test up to its first /api step, which needs the host, with the sign-in's return where it signs in.
        var spec = File.ReadAllText(Path.Combine(web, "app", "e2e", "offline.spec.ts"));
        const string firstVisit = "  await page.goto('/');\n";
        var signIn = spec.IndexOf(firstVisit, StringComparison.Ordinal);
        var api = spec.IndexOf("  // An /api answer", StringComparison.Ordinal);
        signIn.ShouldBeGreaterThan(0, spec);
        api.ShouldBeGreaterThan(signIn, spec);
        project.Write(
            "web/app/e2e/sign-in-race.spec.ts",
            $"{spec[..signIn]}{SignInReturnsWhileTheWorkerInstalls}{spec[(signIn + firstVisit.Length)..api].TrimEnd()}\n}});\n");
        project.Write("web/app/sign-in-race.mjs", SignInRaceRun);

        var (exitCode, output) = Shell.Run(Path.Combine(web, "app"), "node", "sign-in-race.mjs");

        exitCode.ShouldBe(0, output);
        output.ShouldContain("1 passed");
    }

    [Theory]
    [InlineData("saas-standard-react")]
    [InlineData("saas-standard-vue")]
    public void Without_the_option_no_service_worker_is_generated(string profile)
    {
        using var project = new GeneratedProject(profile);

        File.ReadAllText(Path.Combine(project.ProjectDirectory, "web", "app", "vite.config.ts")).ShouldNotContain("VitePWA");
        File.Exists(Path.Combine(project.ProjectDirectory, "web", "app", "e2e", "offline.spec.ts")).ShouldBeFalse();
    }

    /// <summary>An SVG of the given size, most of it a comment.</summary>
    private static string Svg(int size)
    {
        const string Open = "<svg xmlns=\"http://www.w3.org/2000/svg\"><!--";
        const string Close = "--></svg>\n";
        return Open + new string('x', size - Open.Length - Close.Length) + Close;
    }
}
