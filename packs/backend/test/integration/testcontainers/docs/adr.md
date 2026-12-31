# Integration tests: the application on Testcontainers

**Status:** Accepted (generated)

## Decision

Integration tests start the application's resources (the database, the broker, the identity provider) in containers that [Testcontainers](https://dotnet.testcontainers.org/) runs, and the host in the test process with `WebApplicationFactory`, on a port of its own (Kestrel, so WebSockets and every other client work as against a deployed host). One fixture, `ContainerFixture`, starts them once per test run, empty, and gives the host the settings the AppHost would give it: the connection strings, the identity provider's authority, the model providers' parameters. The MigrationRunner runs to its end before the host starts, as under the AppHost. The tests talk to the host over HTTP like any client.

The AppHost stays the composition root: it is what runs the application, locally and in the end-to-end tests. The tests do not start it: each resource's pack brings its container for the tests beside its AppHost resource, and both start the same images.

The generated tests check what each choice promises at runtime: the host's `/health` is healthy, the OpenAPI document is served, anonymous calls are rejected and a token from the identity provider is accepted, each user resolves to their own tenant.

**Code coverage is measured by one instrumentation, not two.** Microsoft.Testing.Extensions.CodeCoverage rewrites the assemblies on disk before the run and, by default, also instruments them through a profiler while they run. With the host in the test process the two clash in some builds: the host does not start, with `InvalidProgramException: Common Language Runtime detected an invalid program`. Which builds are hit depends on the assembly's layout, so any commit can bring it or hide it. Where the host does start, the two together also report lines as covered that nothing ran, such as a migration's `Down`. `tests/coverage.settings.xml`, which `.github/scripts/test.sh` passes, therefore switches the profiler off. It is the half to give up: it has no library for arm64 Linux or arm64 macOS, where the one on disk alone measures.

Testcontainers is MIT-licensed; its packages are pinned in `Directory.Packages.props` (4.17.0).

## Consequences

- The tests need Docker, locally and in CI; the first run pulls the images, and Testcontainers' resource reaper (Ryuk) removes the containers if a run is killed.
- Build before testing (`dotnet build build.proj`): the fixture runs the built MigrationRunner (`dotnet run --no-build`) in the tests' configuration.
- Setup gives up after five minutes, or after the time span in `INTEGRATION_TESTS_STARTUP_TIMEOUT` (`00:01:30`), and kills what it started with `dotnet run` and every process under it: a MigrationRunner that stalls does not outlive the run.
- Code that runs only in a process of its own is not measured: the MigrationRunner, and in Infrastructure the migrations it runs. The coverage gate checks neither; a module's Domain and Application meet it through the module's own tests, which run in the test process.
- A resource the AppHost adds needs a container here too, or the host starts without it: the resource's pack contributes both. {{ if project["backend.auth"] != "none" }}{{ unstarted_people_resources_adr }}{{ else }}What the AppHost starts only for people (the Kafka and RabbitMQ consoles) is not started.{{ end }}
- The shared test doubles are a class library, `tests/Fakes/Fakes.csproj` (namespace `{{ namespace }}.Tests.Fakes`), that every test project using one references, so a fake written once reaches every module's tests. It references `src/BuildingBlocks`, ASP.NET Core and the test framework's types, never its runner, and its fakes may be internal to the projects under `tests/`; a fake that needs another project or package adds that reference to the library, and a fake that needs a module's types stays in that module's tests.
- A module's own behaviour is tested against the same fixture: add a test class taking `ContainerFixture` to `tests/Integration.Tests/`, tagged with the modules whose change can alter it (`{{ test_trait "Module" "Billing" }}`), with `All` or with `Platform`. A pull request that changes some modules only then runs those classes and the ones tagged `All`, instead of every class; what a tag leaves out by mistake is found on `main`, where everything runs.
