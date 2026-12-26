## Integration tests: Testcontainers

- `tests/Integration.Tests` starts the application's resources in containers with Testcontainers and the host in process (Docker required); build first with `dotnet build build.proj`. Take `ContainerFixture` in a test class's constructor; it is started once per run.
- Call the host with `containers.CreateHostClient()`, or `await containers.CreateHostClientAsync("developer")` for a signed-in user (`developer` is tenant-a, `developer-b` tenant-b).
- A new resource in the AppHost needs its container in the fixture as well, with the settings the AppHost gives the host; never point a test at a developer's running containers.
- An integration test proves behaviour end to end; prefer it for anything that crosses the database, the broker or authentication.
- A test that stands in for an outside HTTP service starts `LoopbackHttpServer` (`tests/Fakes`, the fakes' library every module's tests reference): `await using var server = await LoopbackHttpServer.StartAsync(context => ..., cancellationToken);` and points the code under test at `server.Address`. It binds its own port, so never probe for a free port and bind it after, and never write an `HttpListener` or a `TcpListener` server of your own. A handler that throws fails the test when the server is disposed; a test that expects it takes it with `TakeFailures()`.
- A fake of the project's own goes in `tests/Fakes` too, in the namespace `{{ namespace }}.Tests.Fakes`; a test project using a fake references `tests/Fakes/Fakes.csproj`, never compiles its files.
