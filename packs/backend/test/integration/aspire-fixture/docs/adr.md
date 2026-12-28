# Integration tests: the Aspire application under test

**Status:** Accepted (generated)

## Decision

Integration tests start the real application — the AppHost with its containers and the host — through `Aspire.Hosting.Testing`, once per test run (`AspireFixture`), and talk to it over HTTP like any client. Containers start empty: the fixture drops data volumes, so a test never sees a developer's data and never depends on it. No project the AppHost starts, a one-shot MigrationRunner included, gets an OTLP endpoint (`OTEL_EXPORTER_OTLP_ENDPOINT`): the run has no dashboard to answer it, and a stopped host would retry its last export for about ten seconds.

The generated tests check what each choice promises at runtime: every resource becomes healthy, the host's `/health` is healthy, the OpenAPI document is served, {{ if project["backend.auth"] != "none" }}anonymous calls are rejected and a token from {{ local_provider }} is accepted, {{ end }}each user resolves to their own tenant.

## Consequences

- The tests need Docker, locally and in CI. The first run pulls the images.
- The shared test doubles are a class library, `tests/Fakes/Fakes.csproj` (namespace `{{ namespace }}.Tests.Fakes`), that every test project using one references, so a fake written once reaches every module's tests. It references `src/BuildingBlocks`, ASP.NET Core and the test framework's types, never its runner, and its fakes may be internal to the projects under `tests/`; a fake that needs another project or package adds that reference to the library, and a fake that needs a module's types stays in that module's tests.
- A module's own behaviour is tested against the same fixture: add a test class taking `AspireFixture` to `tests/Integration.Tests/`, tagged with the modules whose change can alter it (`{{ test_trait "Module" "Billing" }}`), with `All` or with `Platform`. A pull request that changes some modules only then runs those classes and the ones tagged `All`, instead of every class; what a tag leaves out by mistake is found on `main`, where everything runs.
- The setting `backend.test.integration.aspire-fixture.shards` (`settings` in `fabric.yaml`, 1 as generated) is the most CI jobs these tests are split over. CI reads it on every run, so editing the number is all it takes. At 1 `backend` runs every test itself, and `unit` and `integration` show as skipped. Above it, `unit` runs every other test project and `integration` the shards, each on a runner that builds and starts the application itself: as many as the selected classes' measured time (`tests/Integration.Tests/shard-weights.txt`) needs to keep each near 500 seconds, and when one is enough, as for a small change, `backend` runs everything as at 1. `backend`, the required check, waits for all of them, fails when one failed, was skipped or left no report, and runs the coverage gate over their reports together. More shards save time while the tests take much longer than building and starting; they cost runner minutes.
