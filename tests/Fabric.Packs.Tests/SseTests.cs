using System.Net;
using Fabric.Core.Generation;

namespace Fabric.Packs.Tests;

/// <summary>
/// frontend.realtime.sse (M3-55): a server-sent-events stream at /server-events in the host, added through the host
/// slots, and the browser's own EventSource in the web app. Like signalr's hub, it requires sign-in unless backend.auth
/// is none, and with tenancy an event reaches the browsers of its tenant only. An EventSource cannot send a header, so
/// the browser's access token travels in the query, through the identity-provider vocabulary (docs/slots.md).
/// </summary>
[Collection(FixedPorts.Name)]
public sealed class SseTests
{
    private const string Profile = "saas-standard-react";
    private const string Sse = "frontend.realtime=sse";
    private const string DatabasePassword = "fabric-tests";

    private static readonly string[] WithoutAuthentication = [Sse, "backend.auth=none"];

    [Fact]
    public void Saas_standard_react_with_sse_generates_from_the_real_packs_alone()
    {
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", Profile, [Sse]);

        generated.Errors.ShouldBeEmpty();
    }

    [Fact]
    public void The_stream_requires_sign_in_and_the_client_sends_the_access_token_in_the_query()
    {
        var files = Files(Profile, Sse);

        files["src/Host/Program.cs"].ShouldContain("builder.Services.AddServerEvents();");
        files["src/Host/Program.cs"].ShouldContain("app.MapServerEvents();");
        files["src/Host/Wiring/ServerEventsEndpoints.cs"].ShouldContain("app.MapGet(\n                \"/server-events\",");
        files["src/Host/Wiring/ServerEventsEndpoints.cs"].ShouldContain(".RequireAuthorization()");
        files["src/Host/Wiring/ServerEventsEndpoints.cs"].ShouldContain("TypedResults.ServerSentEvents(");
        files["src/Host/Wiring/ServerEventsRegistration.cs"].ShouldContain("\"/server-events\"");
        files["web/app/src/realtime/connection.ts"].ShouldContain("new EventSource(");
        files["web/app/src/realtime/connection.ts"].ShouldContain("access_token=");
    }

    [Fact]
    public void Sse_brings_no_package_of_its_own()
    {
        var files = Files(Profile, Sse);

        files["web/app/package.json"].ShouldNotContain("signalr");
        files["Directory.Packages.props"].ShouldNotContain("SignalR");
        files["web/app/vite.config.ts"].ShouldNotContain("ws: true");
        files.Keys.ShouldNotContain("src/Host/Realtime/EventsHub.cs");
    }

    [Fact]
    public void Without_authentication_the_stream_is_anonymous_and_the_client_sends_no_token()
    {
        var files = Files("lean-crud", WithoutAuthentication);

        files["src/Host/Wiring/ServerEventsEndpoints.cs"].ShouldContain("app.MapGet(\"/server-events\"");
        files["src/Host/Wiring/ServerEventsEndpoints.cs"].ShouldNotContain("RequireAuthorization");
        files["src/Host/Wiring/ServerEventsRegistration.cs"].ShouldNotContain("JwtBearer");
        files["web/app/src/realtime/connection.ts"].ShouldNotContain("access_token");
        files["web/app/src/realtime/connection.ts"].ShouldNotContain("accessToken");
    }

    /// <summary>A browser's tenant comes from its user's token, so the catalog refuses tenancy without authentication (#464).</summary>
    [Fact]
    public void Sse_with_tenancy_and_no_authentication_is_refused_by_the_catalog()
    {
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", Profile, [Sse, "backend.auth=none"]);

        generated.Errors.ShouldBe(["backend.tenancy=column requires backend.auth != none, but backend.auth is none."]);
    }

    [Fact]
    public void Under_schema_per_tenant_a_stream_listens_for_its_users_tenant_as_under_a_tenant_column()
    {
        // The tenant still comes from the signed-in user's token; only where its rows live differs, which the streams never read.
        var column = Files(Profile, Sse);
        var schema = Files(Profile, Sse, "backend.tenancy=schema-per-tenant");

        schema["src/Host/Realtime/BrowserEventStreams.cs"].ShouldNotContain("#error");
        schema["src/Host/Realtime/BrowserEventStreams.cs"].ShouldContain("listeners.Keys.Where(listener => listener.TenantId == tenantId)");
        foreach (var path in (string[])["src/Host/Realtime/BrowserEventStreams.cs", "src/Host/Realtime/StreamBrowserEvents.cs", "src/BuildingBlocks/Realtime/IBrowserEvents.cs", "src/Host/Wiring/ServerEventsEndpoints.cs", "src/Host/Wiring/ServerEventsRegistration.cs", "tests/Integration.Tests/ServerEventsTests.cs"])
        {
            schema[path].ShouldBe(column[path], path);
        }
    }

    [Fact]
    public void Its_rules_and_adr_describe_the_stream_and_the_query_token()
    {
        var files = Files(Profile, Sse);

        files["AGENTS.md"].ShouldContain("## Realtime: server-sent events");
        files["AGENTS.md"].ShouldContain("IBrowserEvents");
        files["AGENTS.md"].ShouldContain("src/realtime/ServerEvents.tsx");
        var adr = files.Single(file => file.Key.StartsWith("docs/adr/", StringComparison.Ordinal) && file.Key.EndsWith("/frontend-realtime-sse.md", StringComparison.Ordinal)).Value;
        adr.ShouldContain("access_token");
        adr.ShouldContain("e2e/server-events.spec.ts");
    }

    [Fact]
    public async Task Without_authentication_an_anonymous_browser_opens_the_stream_and_the_project_builds_and_passes_its_checks()
    {
        using var project = new GeneratedProject("lean-crud", WithoutAuthentication);
        project.AddModule("billing");
        project.Build();

        var (architectureExitCode, architectureOutput) = project.Test("tests/Architecture.Tests/Architecture.Tests.csproj");
        architectureExitCode.ShouldBe(0, architectureOutput);
        architectureOutput.ShouldContain("failed: 0");

        using (var postgres = Container.Postgres(DatabasePassword))
        using (var host = project.StartHost(new Dictionary<string, string>
        {
            ["ConnectionStrings__database"] = $"Host=127.0.0.1;Port={postgres.Port};Database=postgres;Username=postgres;Password={DatabasePassword}",
        }))
        {
            // The stream answers at once, before any event, so a browser knows it is connected.
            var opened = host.OpenStreamAsync("/server-events");
            (await Task.WhenAny(opened, Task.Delay(TimeSpan.FromMinutes(1), TestContext.Current.CancellationToken))).ShouldBe(opened);
            using var stream = await opened;
            stream.StatusCode.ShouldBe(HttpStatusCode.OK);
            stream.Content.Headers.ContentType?.MediaType.ShouldBe("text/event-stream");
        }

        var web = Path.Combine(project.ProjectDirectory, "web");
        foreach (var step in new[] { "install", "build", "lint", "test" })
        {
            var (exitCode, output) = Shell.Run(web, "pnpm", step);
            exitCode.ShouldBe(0, $"pnpm {step}:\n{output}");
        }
    }

    /// <summary>
    /// Review finding on #311: a stream with events waiting kept yielding them after its token expired. The probe drives
    /// the host's streams directly, from the generated architecture tests, which reference the host.
    /// </summary>
    [Fact]
    public void A_stream_ends_once_cancelled_even_with_events_still_waiting()
    {
        using var project = new GeneratedProject("lean-crud", WithoutAuthentication);
        project.Write("tests/Architecture.Tests/StreamCancellationProbe.cs", """
            using Shop.Host.Realtime;

            namespace Shop.Architecture.Tests;

            public class StreamCancellationProbe
            {
                [Fact]
                public async Task A_cancelled_stream_yields_no_event_left_in_its_backlog()
                {
                    var streams = new BrowserEventStreams();
                    using var expiry = new CancellationTokenSource();
                    await using var listening = streams.ListenAsync(expiry.Token).GetAsyncEnumerator(TestContext.Current.CancellationToken);
                    var first = listening.MoveNextAsync();
                    streams.Send("TestEvent", new { Text = "before" });
                    (await first).ShouldBeTrue();

                    streams.Send("TestEvent", new { Text = "waiting" });
                    await expiry.CancelAsync();

                    (await listening.MoveNextAsync()).ShouldBeFalse();
                }
            }
            """);
        project.Build();

        var (exitCode, output) = project.Test("tests/Architecture.Tests/Architecture.Tests.csproj");

        exitCode.ShouldBe(0, output);
        output.ShouldContain("failed: 0");
    }

    private static Dictionary<string, string> Files(string profile, params string[] overrides)
    {
        var generated = Generator.New(Repository.Catalog, Repository.GeneratorPacks, "shop", profile, overrides);
        generated.Errors.ShouldBeEmpty();
        return generated.Files.ToDictionary(file => file.Path, file => file.Content);
    }
}
