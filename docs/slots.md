# The slot set (M1)

What a generated project looks like, which pack owns which file, and the
slots through which packs reach into files they do not own. Written for
the 37 packs of `saas-standard-react` plus the base; later profiles add
slots in their own change (ADR-0002).

**Status: accepted at the M0 gate (2026-10-30).** Generator changes 1–3
below are built (M1-01). Building the base (M1-02) added four slots and
two conventions, marked *added in M1-02* below.

## Layout of a generated project

```
fabric.yaml                     generator
README.md  CLAUDE.md            base
AGENTS.md                       base; every pack's agents-md via agents.sections
.claude/agents/<role>.md        base; every pack's brief for that role via agents.brief.<role>
docs/adr/fabric/<dimension>-<option>.md
                                generator; one per pack, unnumbered (ADR-0018)
docs/adr/NNNN-<title>.md        the project's own ADRs; the generator writes none
global.json  .editorconfig  Directory.Build.props  Directory.Packages.props  build.proj
Solution.slnx                   base
.config/dotnet-tools.json       base; tools by slot (dotnet-ef from ef-core)
build/guards/BannedSymbols.txt  backend.guards.ensure-that
build/time/BannedSymbols.txt    base (DateTime.Now and friends; the time comes from TimeProvider)
build/ids/BannedSymbols.txt     base (Guid.NewGuid in src/ and tests/; every Guid is Guid.CreateVersion7())
src/
  AppHost/                      base (Aspire composition root)
  ServiceDefaults/              base
  BuildingBlocks/               base; packs add their own files under it
  Contracts/                    base
  Kernel/                       base (project; Page, PageSize, PagedResult, Sorting); guards, result and absence packs add Ensure, Result, ApiError, Option
  DataClassification/           base (project, wherever Kernel is referenced; DataTaxonomy.PersonalData and [PersonalData], erased from every log by ServiceDefaults, #923)
  Host/                         backend.topology.modular-monolith; with services, no project: the code every service host compiles
  Services/<Module>/Host/       backend.topology.services (per module; ADR-0017)
  Edge/                         backend.topology.services (the YARP edge in front of the services; ADR-0017)
  MigrationRunner/              backend.data-access.ef-core (applies every module's migrations, then exits)
  Modules/
    Directory.Build.props       base; per-layer package references by slot
    <Module>/<Module>.Domain|Application|Infrastructure|Api/
                                base owns the csproj files, <Module>Module.cs and, with an
                                identity provider, <Module>Caller.cs (ADR-0030)
                                (per module); module.style / module.cqrs / ... own the code
tests/
  Directory.Build.props         base; test packages and usings by slot
  Architecture.Tests/           base; packs add gate tests as their own files
  Integration.Tests/            backend.test.integration (aspire-fixture or testcontainers); the REST pack adds ListEndpointsArePagedTests
  TestRun/                      backend.test.framework.nunit: the run fixtures; tunit: ITestLifetime, OwnTestsOnlyAttribute; compiled into every test project
  Kernel/Paging.Tests/          base; the guards, absence and result packs add their own Kernel test projects
  Modules/<Module>.Tests/       base (per module)
web/
  package.json  pnpm-workspace.yaml   frontend.workspace.pnpm-workspaces
  app/                          frontend.framework.react
  modules/<module>/             frontend.mfe-technique.module-federation or .native-federation (per module: the module's remote; micro-frontends only)
.github/workflows/ci.yml        base; steps by slot
.github/scripts/affected.sh     base; what a change affects, read by ci.yml's changes job
.github/dependabot.yml          base; an entry per package ecosystem by slot, held NuGet versions ignored by slot, held npm ones by npm_held_updates
```

## Modules register by convention, never by list

`fabric add-module` only creates files (ADR-0001), so nothing may need a
line per module in a shared file. (A module of a style or event store new to
the project is merged in instead, as `fabric change` merges a choice:
ADR-0005, amended for #848. That merge brings the new packs, never a line
for the module.) The one file it extends is the frontend's
copy of the OpenAPI document, with the new module's paths and schemas
(ADR-0005, amended for #609). Proposed in ADR-0005:

- **Build:** `build.proj` (Microsoft.Build.Traversal) and the Host pick up
  module projects with globs — `src/Modules/*/*.Api/*.Api.csproj` — not a
  list.
- **Runtime:** each module has one `<Module>Module.cs` implementing
  `IModule` from BuildingBlocks; the Host discovers modules by assembly
  scan and calls their registration.
- **Packages per layer:** `src/Modules/Directory.Build.props` adds
  package references by project-name suffix (`.Domain`, `.Infrastructure`,
  …), so a pack reaches every module's layer through one project-level
  slot.
- **Per-module code stays generic:** a pack that needs something in every
  module (a DbContext, a tenant filter, handler discovery) puts a generic
  implementation in BuildingBlocks and lets the per-module file inherit
  from it. **No per-module slots** — the generator does not need them.
- **Frontend modules** are found with `import.meta.glob('./modules/*/routes.tsx')`.
- **Solution file:** `Solution.slnx` lists the projects at generation time;
  `add-module` prints the `dotnet sln add` line instead of editing it.
  `build.proj` is what CI builds, so a stale `.slnx` never breaks a build.

## Architecture rules are framework-free (added in M1-02)

A gate of kind `architecture-test` is a class implementing
`IArchitectureRule` (base, `tests/Architecture.Tests`), placed in
`tests/Architecture.Tests/Rules/` as the pack's own file. Rules depend on
no test framework; the chosen test-framework pack contributes the one
test that runs every rule. A pack's gate therefore works with xUnit,
NUnit and TUnit alike.

Tests a test-framework pack generates assert through slots the
assertion pack fills (added in M1-04), so they read like every other
test in the project without the two packs knowing each other.

## Module paths use the namespace (added in M1-02)

Per-module targets use `{{ module.namespace }}`: module `order-handling`
lives in `src/Modules/OrderHandling/OrderHandling.Domain/`, its
assemblies are `<Namespace>.Modules.OrderHandling.<Layer>`, and the host
loads `<Namespace>.Modules.*.Api.dll`.

## Wiring code lives in extension methods (added in M1-03)

A contribution to `host.services`, `host.middleware` or a module layer's
chain (`modules.application`, `modules.infrastructure`, `modules.api`) is a
call to an extension method the pack owns,
declared in `Microsoft.Extensions.DependencyInjection` (services) or
`Microsoft.AspNetCore.Builder` (app). Shared files then need no `using`
per choice, and the code behind the call is in a file the pack owns.

That file's target is a `Wiring/` folder inside the project that holds the
extension (`src/BuildingBlocks/Api/Wiring/EndpointDiscovery.cs`,
`src/Host/Wiring/Authentication.cs`; added in #39). Generated projects
enforce namespaces that match the folder (IDE0130) everywhere except
`src/**/Wiring/*.cs`, so wiring code is the only code in a `Microsoft.*`
namespace, and a pack that puts one anywhere else fails the build.

## Slots

Cardinality `0+` unless stated. "Separator" is what joins contributions
(new, see Generator changes); default is a newline. A contribution that
renders empty or whitespace-only is dropped before the join, so it adds no
separator (added in #221).

A contribution to a slot no selected pack declares is an error, unless
it carries `optional: true` (added for #134): then it is dropped when the
slot is undeclared and renders as usual when it is declared. That lets a
pack fill a slot of a choice it can be combined with but does not need
(docs/packs.md, ADR-0002).

### Agent setup and docs

| Slot | File | Separator | Filled by (saas-standard-react) |
|---|---|---|---|
| `agents.sections` | `AGENTS.md` | blank line | **generator**: every selected pack's `agents-md`, in selection order |
| `agents.brief.<role>` | `.claude/agents/<role>.md` | blank line | **generator**: every pack's brief for that role |
| `readme.sections` | `README.md` | blank line | packs that change how to run the project (aspire, pnpm, keycloak) |

### .NET build

| Slot | File | Filled by |
|---|---|---|
| `templates.functions` *(added with the kernel options)* | — (Scriban code, prefixed to every template) | the base (`pnpm_version`: the pnpm every web workspace pins in `packageManager` and this repository's workflows set up; at least 10.16 for `minimumReleaseAge`; raised there only, #877; `node_version`: the Node.js major every generated workflow sets up and the README names, this repository's workflows too, #1144; `npm_held_updates`: the `ignore` list of the npm entry in `dependabot.yml`, #597); backend.guards.* (`not_null`, `not_blank`); the test-framework and assertion packs (the test vocabulary below, M3-11); the integration pack (the integration-fixture vocabulary below, M3-12); the identity-provider and auth-client packs (the identity-provider vocabulary below, M3-13); the tenant-column pack (`cross_tenant_reads` and `cross_tenant_role`: staff read across tenants, #610; `shared_records`: staff write records shared by all tenants, #623; `writes_for_tenants`: staff write into one named tenant, #629; others call them only with `backend.tenancy=column`); the colour-scheme packs (the colour-scheme vocabulary below, #694); the font packs (the font vocabulary below, #699) |
| `dotnet.build-items` *(added with the kernel options)* | `Directory.Build.props` | ensure-that (ban list), typed-outcomes (`using static Outcome`) |
| `dotnet.tools` *(added with migrations)* | `.config/dotnet-tools.json` | ef-core (`dotnet-ef`) |
| `dotnet.package-versions` | `Directory.Packages.props` | every pack that brings a NuGet package |
| `dotnet.build-properties` | `Directory.Build.props` | packs adding analyzers or properties (result, red-first) |
| `solution.projects` *(added in M1-02)* | `Solution.slnx` | packs owning a project: modular-monolith (Host), aspire-fixture or testcontainers (Integration.Tests; Fakes, the library of the shared test doubles under `tests/Fakes`, #926; and Fakes.Tests for `tests/Fakes/LoopbackHttpServer.cs`, #928), reads dapper (Reads.Tests), ensure-that, option, the result styles and module.ddd-depth.strict (their tests under `tests/Kernel/`), email smtp (Email.Tests), signalr and sse (Realtime.Tests, with authentication, #1086), keycloak, generic-oidc and entra-id (Identity.Tests, #928), postgres (AdvisoryLocks.Tests, #928); the base lists its own, Settings.Tests among them (#928) |
| `modules.packages.domain` | `src/Modules/Directory.Build.props` | — (Domain stays dependency-free) |
| `modules.packages.application` | 〃 | wolverine, mediator, agent-framework (`Microsoft.Agents.AI`: an agent lives in Application, ADR-0011), reads dapper (`Dapper`: query handlers live in Application) |
| `modules.packages.infrastructure` | 〃 | ef-core, postgres, wolverine |
| `modules.packages.api` | 〃 | minimal-apis; api-protocols grpc (`Grpc.AspNetCore`, and the `Protobuf` item that compiles the Api project's `Protos/**/*.proto`, added for #250) |
| `buildingblocks.packages` | `src/BuildingBlocks/BuildingBlocks.csproj` | ef-core, wolverine, result, blob-storage azure-blob (`Azure.Storage.Blobs`, `Azure.Identity`, and `InternalsVisibleTo` for the blob store tests), email smtp (`MailKit`) |
| `tests.build-properties` *(added in M1-02)* | `tests/Directory.Build.props` | xunit (`OutputType Exe` for xUnit v3); nunit (`OutputType Exe` and `EnableNUnitRunner`); tunit (`OutputType Exe`, and `TUnitImplicitUsings` false) |
| `tests.packages` | `tests/Directory.Build.props`, also read by the fakes' library `tests/Fakes/Fakes.csproj` (#926) | xunit, nunit or tunit (their runner, `xunit.v3`, `NUnit3TestAdapter` or `TUnit.Engine`, in test projects only: `tests/Fakes` is no test project, #926; the project named `Fakes` takes `xunit.v3` or `TUnit.Engine` without its build assets, for the framework's types without its runner), shouldly or awesome-assertions, nsubstitute or moq, aspire-fixture; nunit and tunit also compile `tests/TestRun/*.cs` into every test project; awesome-assertions compiles `tests/Assertions/*.cs` into every project under `tests/` but `Fakes`, so a fake does not use them (#926); mediator wolverine (`WolverineFx.RuntimeCompilation`: a test that starts Wolverine compiles its handlers' code, #362) |
| `tests.usings` | `tests/Directory.Build.props` | xunit, nunit or tunit (test projects and the project named `Fakes`: a program under `tests/` keeps `System.ComponentModel`'s `[Description]`, and a fake uses the framework's types, #926), shouldly or awesome-assertions, nsubstitute or moq |
| `tests.architecture.generated-folders` *(added with #925)* | `tests/Architecture.Tests/GeneratedCode.cs` | wolverine (`"/Internal/Generated/",`, the handler code `codegen.sh` writes): folders whose C# a tool writes, which the style rules leave alone as they leave EF Core's `/Migrations/` |
| `tests.architecture.references` *(added with #50)* | `tests/Architecture.Tests/Architecture.Tests.csproj` | keycloak, generic-oidc, entra-id, none (`Microsoft.AspNetCore.Mvc.Testing`, for the endpoint rules `EveryEndpointDeclaresItsAuthorization` and `NoAuthentication`); backend.topology (the hosts those rules start: `src/Host`, or with services every `src/Services/*/Host`, #704); the bus library wolverine (`WolverineFx.RuntimeCompilation`, which `ConsumersAreLoggedOnce` starts Wolverine with; the mediator wolverine already gives it to every test project) |
| `tests.architecture.host-settings` *(added with #926)* | `tests/Architecture.Tests/MappedHosts.cs` | postgres, sqlserver (`ConnectionStrings:database`); rabbitmq, azure-service-bus, kafka (`ConnectionStrings:messaging`, with services also the queue, subscription or consumer group); keycloak, generic-oidc, entra-id (the authority, `unstarted_host_settings`): what a host a rule builds needs present but never reaches, set once in `MappedHosts.Configure` instead of in each rule |
| `tests.module-host-services` *(added for #77, declared by the test-framework pack)* | `tests/Modules/<Module>.Tests/<Module>ModuleTests.cs`, before the module's services; `services` in scope | the base, with a model provider (the tests' stand-in `IChatClient`, which the host otherwise provides); agent-framework (`IDispatcher`, which a handler running an agent takes, and `IAgentMcpTools` with the MCP client); contract-interface (`IDispatcher`, which a module's API takes, and a throwing stand-in for every other module's API); email smtp (`FakeEmailSender` as `IEmailSender`, which the host otherwise provides); bus.library wolverine (Wolverine, registered and never started: its outbox is a constructor dependency of every unit of work, ADR-0028) |
| `integration-tests.parameters` *(added for #77, declared by aspire-fixture; contributed with `optional: true` since #260)* | `tests/Integration.Tests/AspireFixture.cs`, before the application is built; `builder` in scope | a model provider with a key (a key-shaped value no provider accepts, for its secret parameter); agent-ui ag-ui (`model-stand-in` true: the host's stand-in model answers the agents) |
| `integration-tests.database` *(added for #260, declared by testcontainers; contributions `optional: true`)* | `tests/Integration.Tests/ContainerFixture.cs` and the database fixture alone (rag's `ApplicationDatabase.cs`), first in the setup; `settings`, `cancellationToken`, `StartAsync(container, …)` and `RunProjectAsync("src/<Project>", …)` in scope | postgres (its container, the pgvector image with rag, with the core `ContainerBuilder`, and `ConnectionStrings:database`), ef-core (runs the MigrationRunner, order 20), tenancy column with `writes_for_tenants` (`Tenancy:Tenants`, order 15) |
| `integration-tests.resources` *(added for #260, declared by testcontainers; contributions `optional: true`)* | `tests/Integration.Tests/ContainerFixture.cs`, after the database, before the host starts; also `Resources` and `RepositoryDirectory()` | rabbitmq, kafka (the broker and `ConnectionStrings:messaging`), azure-service-bus (the emulator with its SQL Server, `ConnectionStrings:messaging` and `ConnectionStrings:messaging-management`), kurrentdb (the AppHost's image and `ConnectionStrings:eventstore`), keycloak (the realm from `src/AppHost/realms`, its endpoint `keycloak`/`http`, `Authentication:Authority`), the model providers and embeddings (what the AppHost passes as parameters: key-shaped values, the default models, an Ollama endpoint nothing listens on), agent-ui ag-ui (`Agents:ModelStandIn`), blob-storage azure-blob (Azurite, `ConnectionStrings:blobs` and the `storage`/`blob` endpoint) |
| `integration-tests.references` *(declared by aspire-fixture and testcontainers; contributions `optional: true`)* | `tests/Integration.Tests/Integration.Tests.csproj` | rag (the fakes' library `../Fakes/Fakes.csproj`, whose `FakeEmbeddingGenerator` and `FakeChatClient` the fake embeddings server answers with, #926; with aspire-fixture also `src/BuildingBlocks`), email smtp and blob-storage azure-blob (`src/BuildingBlocks`, with aspire-fixture): a project a fake is in is referenced, never a file under `tests/Fakes` compiled |
| `integration-tests.packages` *(added for #260, declared by testcontainers; contributions `optional: true`)* | `tests/Integration.Tests/Integration.Tests.csproj` | rabbitmq, kafka, azure-service-bus, keycloak (their Testcontainers modules, whose versions testcontainers declares) |

#### The test vocabulary *(M3-11)*

A pack's generated tests never name the test framework or the assertion
library: they call `templates.functions` that every pack of those two
dimensions defines, so another option plugs in by defining the same
functions instead of editing every pack's tests (owner decision D6).
Arguments are C# code as Scriban strings, best as backtick verbatim
strings (no escapes, may span lines); each function returns C# code
without a trailing `;`. `TestVocabularyTests` fails when a pack of either
dimension defines more or fewer functions, when a pack's template names
xUnit or Shouldly directly, or when a template refuses another option
with `#error`. The framework and assertion packs' own files may use their
library directly.

| Function | Returns (xUnit v3 / Shouldly) |
|---|---|
| `test_attribute` | `[Fact]` |
| `test_cases_attribute` | `[Theory]` |
| `test_case_attribute arguments` | `[InlineData(arguments)]` |
| `test_cancellation_token` | `TestContext.Current.CancellationToken` |
| `write_test_output text` | `TestContext.Current.TestOutputHelper?.WriteLine(text)` |
| `test_run_fixture type` | `[assembly: AssemblyFixture(typeof(type))]`: `type` starts once per test run, and test classes take it as a constructor parameter (*M3-12*) |
| `test_lifetime` | `IAsyncLifetime`, the interface of a class whose `test_setup` and `test_teardown` run around its tests, or once around the run for a fixture (*M3-12*) |
| `test_setup`, `test_teardown` | `public async ValueTask InitializeAsync()`, `public async ValueTask DisposeAsync()`; another framework may return several lines (an attribute above the method), which a template indents as Scriban does (*M3-12*) |
| `test_takes_run_fixture type` | nothing: the attributes, each ending its own line, of a test class whose constructor takes the run fixture `type`; xUnit injects it by itself, a framework that does not (NUnit, TUnit) names it on the class. A template writes it on its own line right above the class, as `{{~ … ~}}`, so that an empty result leaves no blank line (*#256*) |
| `test_trait name value` | `[Trait("name", "value")]`: what an integration test class declares about itself, on its own line above the class: `Module` and a module, or `All`, or `Scope` and `Platform`. Plain names, not C# strings. A template that writes a class into `tests/Integration.Tests` calls it, and `test.sh` filters by it (*#984*) |
| `actual \| should_be expected [message]` | `actual.ShouldBe(expected)`; also `should_be_ignoring_order` (sequences), `should_contain`, `should_not_contain`, `should_start_with`, `should_be_greater_than`, `should_all_be` (a predicate), `should_be_subset_of`, `should_be_same_as` |
| `actual \| should_be_true [message]` | `actual.ShouldBeTrue()`; also `should_be_false`, `should_be_null`, `should_not_be_null`, `should_be_empty`, `should_not_be_empty`, `should_be_in_order` |
| `actual \| should_be_in_range from to` | `actual.ShouldBeInRange(from, to)` |
| `actual \| should_have_single_item` | the single item |
| `actual \| should_be_of_type type`, `should_be_assignable_to type` | the value as `type` |
| `actual \| should_not_be_null_as type` | `actual.ShouldNotBeNull()`: the value of the nullable `actual`, asserted not null, to read a member from (`(should_not_be_null_as "me" "Me") + ".Name"`); `type` is its type, for a library whose assertion forgets it. A template never asserts through `?.`, which skips the assertion when the value is null (*#918*) |
| `should_throw type action`, `should_throw_async type action` | the exception (awaitable for the async one) |
| `should_not_throw action` | `Should.NotThrow(action)` |

NUnit (`backend.test.framework.nunit`, *#256*) returns `[Test]` for both
test attributes (a table's method may carry `[Test]` beside its cases),
`[TestCase(arguments)]`, `TestContext.CurrentContext.CancellationToken`,
`TestContext.Out.WriteLine(text)`; a run fixture is
`[assembly: <namespace>.RunFixture(typeof(type))]`, and
`test_takes_run_fixture type` is `[RunFixture(typeof(type))]` on its own
line; `test_lifetime` is `ITestLifetime` (an `IAsyncDisposable`),
`test_setup` `[SetUp]` above `public async ValueTask InitializeAsync()`,
`test_teardown` `public async ValueTask DisposeAsync()`, which NUnit calls
when it disposes each test's instance; `test_trait` is
`[Property("name", "value")]`, as TUnit's is.

TUnit (`backend.test.framework.tunit`, *#257*) returns `[Test]` for both
test attributes, `[Arguments(arguments)]`,
`TestContext.Current!.Execution.CancellationToken`,
`TestContext.Current?.Output.WriteLine(text)`. TUnit shares a run fixture
through the classes that take it, not the assembly:
`test_takes_run_fixture type` is
`[ClassDataSource<type>(Shared = SharedType.PerTestSession)]` on its own
line, and `test_run_fixture type` is a comment saying so. `test_lifetime`
is `ITestLifetime` (TUnit's `IAsyncInitializer` and `IAsyncDisposable`),
`test_setup` `public async Task InitializeAsync()`, which TUnit runs
before each test and once for a shared fixture, `test_teardown`
`public async ValueTask DisposeAsync()`.

Scriban indents every later line of a multi-line result by the
indentation of the line the call starts, when nothing but whitespace
precedes it there: write a multi-line argument's later lines that much
less indented than they should come out.

AwesomeAssertions (`backend.test.assertions.awesome-assertions`, *#258*)
returns `actual.Should().Be(expected)` and so on, a message as
`because: message`, `BeEquivalentTo` for `should_be_ignoring_order`,
`OnlyContain` for `should_all_be`, `BeInAscendingOrder` for
`should_be_in_order`, and `FluentActions.Invoking(action)` (or `Awaiting`,
which takes a lambda or a task) for the three `should_*throw*`. Its file
`tests/Assertions/AssertionExtensions.cs` adds what the vocabulary asks of
every value: `Be` on a sequence (AwesomeAssertions' `Equal`, the items in
order), and `.Value()`, the value an assertion returns (the single item, the
value as a type, the exception), as a method, because AwesomeAssertions'
`Which` is a property and does not stand as a statement.

Every assertion renders after its `actual`, so `actual` may continue the
line above (`` `.Message` ``) as in a fluent chain. A template writes
`{{ `total` | should_be `42` }};` for `total.ShouldBe(42);`. The fixtures
themselves are the integration pack's vocabulary, below; only their
lifetimes are this one's.

#### The integration-fixture vocabulary *(M3-12)*

A pack's generated tests never name the integration fixture either: how
a test reaches the running application, calls the host as an anonymous or
signed-in caller, or reaches the application's database alone comes from
`templates.functions` that every pack of `backend.test.integration`
defines, so Testcontainers (#260) plugs in by defining the same functions
instead of editing every pack's tests. The integration pack's fixture
starts through the test framework's `test_run_fixture` and `test_lifetime`,
so it does not refuse another framework. `IntegrationVocabularyTests` fails
when the pack defines more or fewer functions, when a class taking a fixture
is not preceded by that fixture's attributes, when a template outside the
pack's own files (its fixture, `HostTests.cs`, `Integration.Tests.csproj`)
names the Aspire fixture, or when a template refuses another integration
option or test framework with `#error`. The MCP client's tests read the
AppHost's model and start nothing; Aspire is the composition root whatever
the integration option, so they are not the fixture's.

| Function | Returns (aspire-fixture) |
|---|---|
| `integration_fixture` | `AspireFixture aspire`: the constructor parameter of a test class against the running application |
| `host_client` | `aspire.CreateHostClient()`: an `HttpClient` calling the host anonymously |
| `signed_in_host_client user` | `aspire.CreateHostClientAsync(user)`: awaitable, a client calling the host as the identity provider's local user `user` (a C# string) |
| `running_application` | `aspire.App`: the running Aspire application, which the identity provider's test-user functions take (*M3-13*) |
| `integration_fixture_attributes` | `test_takes_run_fixture "AspireFixture"`: written right above every class taking `integration_fixture` (*#256*) |
| `database_fixture` | `ApplicationDatabase database`: the constructor parameter of a test class against the application's database alone, migrated, with nothing else running |
| `database_fixture_attributes` | `test_takes_run_fixture "ApplicationDatabase"`: written right above every class taking `database_fixture` (*#256*) |
| `database_connection_string` | `database.ConnectionString` |
| `database_fixture_file namespace` | the C# file declaring that database fixture in `namespace` (rag's `tests/Rag.Tests/ApplicationDatabase.cs`) |
| `database_fixture_package_references`, `database_fixture_project_references` | the `PackageReference` and `ProjectReference` items a test project needs for the database fixture |

| Function | Returns (testcontainers, *#260*) |
|---|---|
| `integration_fixture` | `ContainerFixture containers`: the AppHost's resources in containers that Testcontainers runs, the host in the test process on Kestrel |
| `host_client`, `signed_in_host_client user` | `containers.CreateHostClient()`, `containers.CreateHostClientAsync(user)` |
| `running_application` | `containers.Resources`: the started resources' endpoints by the AppHost's names (`GetEndpoint("keycloak", "http")`), which the identity provider's test-user functions take; Keycloak's `short_lived_test_user_token_members` and `_namespaces` branch on the integration option for the master realm's administrator |
| `integration_fixture_attributes`, `database_fixture_attributes` | `test_takes_run_fixture "ContainerFixture"`, `test_takes_run_fixture "ApplicationDatabase"` |
| `database_fixture`, `database_connection_string` | `ApplicationDatabase database`, `database.ConnectionString` |
| `database_fixture_file namespace` | the database's container and the MigrationRunner, from `integration-tests.database` alone |
| `database_fixture_package_references`, `database_fixture_project_references` | `Testcontainers`; nothing |

Every integration pack names its database fixture `ApplicationDatabase`, so
that rag's file `tests/Rag.Tests/ApplicationDatabase.cs` (SA1649: the file
is named after its type) holds whichever one is chosen (*#260*: the file was
`AspireDatabase.cs` before).

#### The identity-provider vocabulary *(M3-13)*

A pack never names the identity provider either: where its roles sit in
the token, which tenant its user belongs to, how a test user signs in, its
login page and the shape of its ID token come from `templates.functions` of
the `backend.auth` pack, and
how the browser holds its access token from those of the
`frontend.auth-client` pack, so generic-oidc (#251), entra-id (#252) and
msal (#266) plug in by defining the same functions instead of editing
roles, claims, column tenancy, signalr, sse, ag-ui, the micro-frontends, the
MCP server and the base's policy rule. `backend.auth` `none` defines none of
them: a template calls them only when `backend.auth` is not `none`, and a
provider pack that lacks one fails generation naming it. `IdentityVocabularyTests` fails when a
provider or auth-client pack defines more or fewer functions, when a
template refuses another provider or auth client with `#error` or
`throw new Error(...)`, or when a project rendered with stand-in
vocabularies names Keycloak (`keycloak`, `/realms/`, `realm_access`,
`admin-cli`, its login form, its tenant group paths `/tenants/`) or oidc-client-ts's token storage outside their
own files, the composition root and the host's shared files. Prose that
differs per provider (its local users, its roles, how a claim reaches the
token, the browser's client) comes from the vocabulary too:
`SharedIdentityTests` generates generic-oidc and entra-id projects with the
provider's own text stood in and fails for any line, comments, ADRs and agent
rules included, that names Keycloak or a realm outside the AppHost and the
provider's own files (*#322*). A
multi-line result called after other text on its line is indented by the
caller: `{{ accept_query_token ... | string.replace "\n" "\n        " }}`.

An identity provider pack also brings, as its own files and slot
contributions: the host's authentication (`host.services`,
`host.middleware`), the
architecture tests' host references (`tests.architecture.references`), the
mapping of its token's roles to `ClaimTypes.Role` when
`backend.authorization` has `roles`, and the local test users the tests
sign in as, passwords equal to their names: `developer` (and `developer-b`
with tenancy), plus `visitor`, `clerk` and `analyst` as the roles and
claims ADRs describe. The base maps `GET /me`, answering `CurrentUser`
with the claim `user_name_claim` names, whenever `backend.auth` is not
`none` (the frontend's OpenAPI copy starts with it); a provider carries no
copy of it (*#322*). The base also gives every module `<Module>Caller(Guid
Person)` then, over the `SubjectId()` in `BuildingBlocks.Identity` every
provider brings (ADR-0030, *#930*).

| Function | Returns (keycloak) |
|---|---|
| `role_mapping_source` | `src/Host/KeycloakRoleClaims.cs`: the source that puts the token's roles into `ClaimTypes.Role`, which `OnlyModulePoliciesCheckRoles` exempts |
| `unstarted_host_settings` | `builder.UseSetting("Authentication:Authority", ...)`: what a host started with `WebApplicationFactory` and no provider reachable needs (`builder` an `IWebHostBuilder`) |
| `unstarted_host_environment` | `export Authentication__Authority=...`: the same settings as shell variables, for a host run from the command line with no provider reachable (`.github/scripts/codegen.sh`) |
| `test_user_token app user` | statements, run in an async method, that leave in `token` the access token (`token.AccessToken`) of the local user `user` (a C# string); `app` is the running Aspire application (`running_application`, or the fixture's `App`) |
| `test_user_token_types` | the private types those statements need, members of the same class |
| `short_lived_test_user_token app user lifespan` | the same with a token that expires after `lifespan` seconds (a C# `int`), other users' tokens untouched; `cancellationToken` in scope |
| `short_lived_test_user_token_members app`, `short_lived_test_user_token_types` | the private methods and types those statements need |
| `short_lived_test_user_token_namespaces` | the namespaces they need, separated by spaces, for the caller's sorted `using`s |
| `accept_query_token services path` | an expression on `services` that makes the host accept a browser's token from the `access_token` query parameter on `path` (a C# string) only, where a WebSocket or EventSource cannot send a header |
| `accept_query_token_namespaces` | the namespaces that expression needs, separated by spaces |
| `browser_sign_in page user` | Playwright statements that sign the local user `user` (a TS string) in on the provider's login page |
| `browser_authority` | the provider's local authority URL (`http://localhost:8080/realms/<name>`), the browser's fallback when `VITE_OIDC_AUTHORITY` is unset |
| `developer_id_token_claims` | the standard claims of the local user `developer`'s ID token, besides its roles and department, as TS object entries (`email_verified: true`), one per item, for the axe check's signed-in developer (*#907*) |
| `id_token_roles roles` | the ID token property holding the roles `roles` (TS array items), for test tokens |
| `id_token_has_role profile role` | TS statements returning whether the ID token claims `profile` hold `role` |
| `id_token_roles_claim` | prose naming the ID token claim that holds the roles: `realm_access.roles` (*#251*) |
| `id_token_users_comment` | the comment, TS `//` lines, above the permission tests' sample ID tokens, saying what the provider issues its local users |
| `role_mapping_adr` | Markdown for the roles ADR: how the provider's roles become `ClaimTypes.Role` (`**Keycloak's roles become role claims.** …`) |
| `role_mapping_provider` | the provider's name in prose: `Keycloak` |
| `tenant_claim_adr` | Markdown for the column tenancy ADR: what in the token names the tenant (`membership of exactly one group under /tenants/ …`) |
| `tenant_claim user` | statements, the body of a method returning `string?`, that return the tenant the claims principal `user` (a C# expression, `ClaimsPrincipal?`, which the statements continue with `.`) belongs to, or `null` when its token names none or several: the one group under `/tenants/` in `groups` (*#251*) |
| `tenant_claim_members` | the private members those statements need, in the same class (`TenantGroupPrefix`); the class's `IHttpContextAccessor accessor` is in scope (*#252*) |
| `tenant_claim_description` | prose for the class's summary: `the user's one group under /tenants/` |
| `user_name_claim` | the access token claim `GET /me` answers as the user's name: `preferred_username` (*#322*) |
| `browser_client_settings` | the browser OIDC client's settings for its client ID and scope, TS object-literal lines each ending in `,`: `client_id: '<name>-web',`, the realm's own client, and no scope (*#322*) |
| `browser_client_env` | the `ImportMetaEnv` members those settings read, one per line, or nothing: nothing (*#322*) |
| `local_provider` | prose naming the local provider: `the realm` (*#322*, as are the functions below) |
| `local_user` | prose for one of its local users: `a realm user` |
| `local_users` | prose for its local users as a whole: `the realm's local users` |
| `local_users_source` | Markdown naming the file that defines them: `` `src/AppHost/realms/realm.json` `` |
| `local_users_setup` | prose naming that local setup: `the realm import` |
| `identity_resource` | the local provider's resource name in the AppHost and the Testcontainers fixture: `keycloak` |
| `short_lived_test_user_token_summary` | the `///` lines summarising `ShortLivedCallerAsync`: how the provider gives one test a token that expires after `ShortLifespan` seconds |
| `unstarted_people_resources_adr` | Markdown for the Testcontainers ADR: what the AppHost starts only for people, which the fixture does not start (Mailpit for Keycloak's email) |
| `browser_client_adr` | Markdown ending the browser-sign-in ADR's sentence on its client: `the client id is the realm's <project>-web client.` |
| `id_token_claims_adr roles claims` | Markdown: the sentence saying who puts the roles (`roles`, a boolean) and `department` (`claims`) into the ID token |
| `id_token_claim_rule` | Markdown ending the agent rule "A role or claim the frontend should see must be in the ID token:": its mapper needs `id.token.claim` |
| `role_kind` | prose for the kind of role the policies check: `realm role` |
| `add_role_rule` | Markdown, the agent rule's sentence on adding a role: into `realm.json`'s `roles.realm` and the users' `realmRoles` |
| `roles_production_adr` | Markdown, the roles ADR's consequence on production's roles |
| `token_issuer` | prose naming who issues the tokens the policies read: `Keycloak` |
| `claim_attribute_owner` | prose naming who keeps the attribute behind a claim, and who may edit it: `the realm's user profile` |
| `claim_mapping_adr` | Markdown for the claims ADR: which claims the provider maps, how to add one, and what is development only |
| `claim_change_adr` | Markdown, the claims ADR's consequence of a new claim |
| `add_claim_rule` | Markdown, the agent rule on adding a claim |
| `edge_client_resources` | C# statements in the AppHost's resources, after the provider's: with services, the edge's own client-credentials client (`<name>-edge`), its secret the parameter `edge-client-secret` (*#769*) |
| `edge_client_wiring` | chained calls on the edge, each starting on a new line, giving it `EdgeClient:TokenEndpoint`, `EdgeClient:ClientId`, `EdgeClient:ClientSecret` (and `EdgeClient:Scope` where the provider needs one) |

Generic OIDC (`backend.auth.generic-oidc`, *#251*) reads standard claims
under the provider's own names (`MapInboundClaims = false`): its
`role_mapping_source` is `src/Host/OidcRoleClaims.cs` (the top-level
`roles` claim into `ClaimTypes.Role`), `unstarted_host_settings` (and
`unstarted_host_environment`) sets `Authentication:Authority` and
`Authentication:Audience`, `test_user_token`
reads the token endpoint from the local provider's discovery document,
`id_token_roles roles` is `roles: [roles]`, `id_token_roles_claim` is
`roles`, `role_mapping_provider` is `generic OIDC`, and `tenant_claim user`
returns the one value of the token's `tenant` claim. Its
`browser_client_settings` read the client ID and scope from
`VITE_OIDC_CLIENT_ID` and `VITE_OIDC_SCOPE`, falling back on `<name>-web`
and `openid`, and `browser_client_env` declares both: production's provider
registers its own web client (*#322*). Its prose functions describe
production's provider as any OpenID Connect provider and the local one as
the local provider, whose realm import holds the users, roles and claim
mappers (*#322*). Its local provider is
Keycloak, named `identity` in the AppHost and configured to issue those
claims; the short-lived token, the login page and the authority are that
local Keycloak's, as for the keycloak pack.

Microsoft Entra ID (`backend.auth.entra-id`, *#252*) reads Entra ID's
claims under their own names (`MapInboundClaims = false`) and accepts only
the directories `AzureAd:Tenants` lists: its `role_mapping_source` is
`src/Host/EntraRoleClaims.cs` (the app roles in `roles` into
`ClaimTypes.Role`), `unstarted_host_settings` (and `unstarted_host_environment`)
sets `AzureAd:Instance`,
`AzureAd:Audience` and one directory under `AzureAd:Tenants`,
`test_user_token` reads the token endpoint from the stand-in's discovery
document (`/organizations/v2.0/.well-known/openid-configuration`),
`short_lived_test_user_token` asks the stand-in's password grant for a
`lifetime` (its own parameter, not Entra ID's) through a
`ShortLivedTokenAsync` member, `browser_sign_in` fills the stand-in's form
(`Username`, `Password`, `Sign in`), `browser_authority` is
`http://localhost:8080/organizations/v2.0`, `id_token_roles roles` is
`roles: [roles]`, `role_mapping_provider` is `Microsoft Entra ID`,
`browser_client_settings` and `browser_client_env` are generic OIDC's (a
real Entra ID needs the registration's client ID and a scope of the API), its
prose functions describe app roles, optional claims of the app registration
and the stand-in's users (*#322*), and
`tenant_claim user` maps the token's one `tid` to the tenant through
`AzureAd:Tenants:<tenant> = <directory id>`, read from the request's
`IConfiguration`. Its local provider is `src/IdentityStandIn`, an
in-process issuer named `identity` in the AppHost while it runs, never when it
publishes (Testcontainers runs the built project in a container); its users and the directories of
`tenant-a` and `tenant-b` are in its `appsettings.json`. With
`frontend.auth-client` `msal` (*#266*) its `browser_authority` is
`https://localhost:8443/organizations/v2.0`: msal-common accepts an https
authority only, so the stand-in also serves https with the ASP.NET Core
development certificate, and the host accepts the issuers at that address
too (`AzureAd:BrowserInstance`).

| Function | Returns (oidc-client-ts) |
|---|---|
| `browser_access_token_import` | the TS import that `browser_access_token` needs |
| `browser_access_token` | `accessToken()`: the signed-in user's access token, or `undefined` |
| `stored_access_token page` | awaitable, in Playwright: the access token the app in `page` signed in with |
| `store_access_token_import`, `store_access_token token` | in a unit test, the import and the statement that store `token` (a TS string) as the signed-in user's access token, where `browser_access_token` finds it |

msal (*#266*) defines the same functions over its own copy of the token:
`createMsal()` keeps every token MSAL acquires in session storage under
`app.access-token` (`src/auth/accessToken.ts`), where `accessToken()` and
`stored_access_token` read it, and `store_access_token token` is
`rememberAccessToken({ accessToken: token, expiresOn: ... })`.

The integration-fixture vocabulary gains `running_application`
(`aspire.App`), the running application the provider's test users sign in
against; Testcontainers' (*#260*) is `containers.Resources`, whose
`GetEndpoint` the same functions call. The Mailpit gate Keycloak keeps in the
Aspire fixture's `HostTests.cs` is Keycloak's to move (Testcontainers starts
no Mailpit). The column tenancy pack reads the tenant through `tenant_claim`
(*#251*); with tenancy, the local users' tenants (`developer-b` in
`tenant-b`, every other user in `tenant-a`) are part of the provider's
test-user contract.

**One package, one owner.** A `PackageVersion` is declared by exactly
one pack; others only reference it. Two packs declaring the same version
is a defect in the second pack. `Aspire.Hosting.Testing` is aspire-fixture's; in a
project with another integration option the MCP client, whose tests read the
AppHost's model with it, declares it instead (*#260*).

### Composition root and host

| Slot | File | Cardinality | Filled by |
|---|---|---|---|
| `apphost.packages` | `src/AppHost/AppHost.csproj` | 0+ | postgres, rabbitmq, azure-service-bus, react, blob-storage azure-blob (`Aspire.Hosting.Azure.Storage`) |
| `apphost.project-references` *(added in M1-02)* | `src/AppHost/AppHost.csproj` | 0+ | backend.topology (the host project; with services, the edge and every service host by glob), entra-id (the stand-in), ef-core (the MigrationRunner); every one for the build only (`ReferenceOutputAssembly="false"`): building the AppHost compiles them, and Aspire adds each by path (#895) |
| `apphost.resources` | `src/AppHost/Program.cs` | 0+ | postgres, rabbitmq, azure-service-bus (the emulator, and its management address as `messagingManagement`, null outside run mode), keycloak, react (Vite app), micro-frontends (a Vite app per directory of `web/modules`, `builder.AddRemotes()`), agent-ui ag-ui (the `model-stand-in` parameter, false unless a test sets it), tenancy column with `writes_for_tenants` (`string[] tenants`, #629); the base's Mailpit with keycloak or email smtp (order 21: `mailpit`, declared before the run-mode block and null outside it, ADR-0019 R2 and R3); email smtp (order 22: the parameters `smtp-user-name` and `smtp-password`, null in run mode); blob-storage azure-blob (`storage`, Azurite with a data volume; in a modular monolith its `blobs`) |
| `apphost.host` | `src/AppHost/Program.cs` | **exactly-one** | backend.topology (adds the host project with `AddDotnetProject(name, path)`, an `IResourceBuilder<DotnetProjectResource>` the wiring chains on, #895; with services, the edge `src/Edge`, #705) |
| `apphost.host-wiring` | `src/AppHost/Program.cs`; with services, on every service host in the AppHost's loop over `src/Services/*/Host/Host.csproj` (#704) | 0+ | postgres, rabbitmq, keycloak (`.WithReference(...).WaitFor(...)`), azure-service-bus (also `ConnectionStrings__messaging-management`, in run mode only), agent-ui ag-ui (`model-stand-in` as `Agents__ModelStandIn`), tenancy column with `writes_for_tenants` (`.WithTenants(tenants)`, #629), email smtp (`.WithEmail(mailpit, smtpUserName, smtpPassword)`: Mailpit's `ConnectionStrings__mail`, the sender and leave to send unencrypted in run mode, the SMTP sign-in when publishing), blob-storage azure-blob (`.WithReference(blobs)`, with services `.WithReference(blobs, "blobs")`) |
| `apphost.service-resources` *(added for #706)* | `src/AppHost/Program.cs`, at the top of the AppHost's loop over the service hosts, once per service before it is added; `string module` and `string project` in scope, and what it declares is in scope for `apphost.host-wiring` (with services; rendered nowhere in a modular monolith) | 0+ | postgres, sqlserver (`var database = <server>.AddDatabase($"{module}-database", module)`: the service's own database, ADR-0017 D2), ef-core (`var migrations`: the service's own `MigrationRunner` run, `<module>-migrations`, with `Migrations__Module`), blob-storage azure-blob (`var blobs = storage.AddBlobContainer($"{module}-blobs", module);`) |
| `apphost.edge-wiring` *(added for #705)* | `src/AppHost/Program.cs`, on the edge only (with services; rendered nowhere in a modular monolith) | 0+ | keycloak, generic-oidc, entra-id (the identity provider's address and `Authentication__Authority`: the edge validates the token for `/me`) |
| `apphost.web` *(added in M1-07)* | `src/AppHost/Program.cs` | at-most-one | react (`AddViteApp("web", "../../web/app").WithPnpm()`) |
| `apphost.web-wiring` *(added in M1-07)* | `src/AppHost/Program.cs` | 0+ | keycloak, the host (`.WithReference(...)`), micro-frontends (`.WithRemotes(remotes)`: each remote's address) |
| `service-defaults.activity-sources` *(added for #205; separator `,` and a new line, #923)* | `src/ServiceDefaults/Wiring/Extensions.cs`, the arguments of one more `.AddSource(...)` on the tracer, one per line, rendered only with a contribution | 0+ | C# string expressions naming a library's `ActivitySource`, whose spans exist only while something listens: agent-ui ag-ui (`"Experimental.AGUI.Server"`, the AG-UI run spans that carry a mid-stream failure); mediator hand-rolled and wolverine (`"<namespace>.UseCases"`, the Activity every command, query and consumer run starts, #923) |
| `host.packages` | `src/Host/Host.csproj`; with services, every service host's `src/Services/<Module>/Host/Host.csproj`, as every `host.*` slot renders into every service host (ADR-0017) | 0+ | keycloak, wolverine, ef-core, agent-ui ag-ui (`AGUI.Server`, `AGUI.Formatting`: only the host speaks AG-UI) |
| `host.services` | `src/Host/Program.cs` | 0+ | keycloak, wolverine (with `modules` in scope), result (problem details, the guard exception handler), module.ddd-depth.strict (the value objects' JSON converter, ADR-0030), tenancy, ef-core (the unique-constraint exception handler), agent-ui ag-ui (the agents by name, and in Development the stand-in model; after the provider's client, order 40), blob-storage azure-blob (`AddModuleBlobStores`), email smtp (`AddEmail`) |
| `host.middleware` | `src/Host/Program.cs` | 0+ | result (`UseExceptionHandler`, then `UseBadRequestResponses`, first), keycloak, tenancy |
| `host.endpoints` *(added in M1-06)* | `src/Host/Program.cs` | 0+ | the base with an identity provider (`/me`; with services on the edge instead), tenancy (`/me/tenant`), agent-ui ag-ui (`POST /agents/{name}`) |
| `host.run` *(added for #925, declared by both topologies)* | the end of `src/Host/Program.cs` (with services, every service host's), in place of `app.Run();`; `app` and `args` in scope | at-most-one | bus.library wolverine (Wolverine's `codegen` command beside `app.Run();`) |
| `edge.packages`, `edge.services`, `edge.middleware`, `edge.endpoints` *(added for #705, declared by backend.topology services; contributions `optional: true`)* | `src/Edge/Edge.csproj` and `src/Edge/Program.cs`, the edge alone (ADR-0017); the edge renders none of `host.packages`, since it compiles only `src/Host/Shared` (#925), but renders `host.log-levels` | 0+ | keycloak, generic-oidc, entra-id (`edge.services`, `edge.middleware`: the token check for the edge's own endpoints), rest (`AddOpenApi`, `MapOpenApi`: the edge's document, to which it adds every service's paths), the base with an identity provider (`edge.endpoints`: `/me`) |
| `edge.run` *(added for #925, declared by backend.topology services; contributions `optional: true`)* | the end of `src/Edge/Program.cs`, in place of `app.Run();` | at-most-one | bus.library wolverine (with a realtime option: Wolverine's `codegen` command beside `app.Run();`) |
| `host.log-levels` | `src/Host/appsettings.json`, under `Logging:LogLevel` | 0+ | ef-core (SQL commands at `Warning`) |
| `host.kestrel-endpoints` *(added for #250; separator `,` + newline)* | `src/Host/appsettings.json`, under `Kestrel:Endpoints` beside the host's own `http` (`http://localhost:5080`, launchSettings' URL); rendered only with a contribution | 0+ | api-protocols grpc (`grpc`, HTTP/2 only on `http://localhost:5081`: Kestrel speaks HTTP/2 without TLS only on an endpoint that speaks nothing else). Aspire turns every Kestrel endpoint into an endpoint of the host resource, by its name |
| `messaging.wolverine-options` *(added for #249; declared by bus.library wolverine)* | `src/Host/Wiring/Messaging.cs`, inside `AddWolverine` after the consumers' discovery; `WolverineOptions options` and `modules` in scope; rendered only with a contribution | 0+ | mediator wolverine (`options.DiscoverRequestHandlers()`: command and query handlers become Wolverine handlers, and a handler's `IDispatcher` comes from the message's scope; in `src/BuildingBlocks` since #362, so tests starting Wolverine use it too; `.ResolveModuleServicesFromScope(modules)` since #644: every module's own services, its unit of work and aggregate store among them, come from the message's scope too); mediator hand-rolled, optional since #822 (`options.ResolveDispatcherFromScope().ResolveModuleServicesFromScope(modules)`: a consumer's `IDispatcher` and every module's own services come from the message's scope; dropped without a broker, where no pack declares the slot) |
| `modules.application` *(added for #922, ADR-0023; separator newline)* | each module's `<Module>ApplicationModule.cs`, links of the chain in `Add<Module>Application()`, `Layer` (the layer class's type) in scope | 0+ | mediator hand-rolled and wolverine (`.AddModuleHandlers(Layer)`), module.style ddd (`.AddModuleDomainEventReactions(Layer)`), agent-ui ag-ui (`.AddModuleAgentConversations(Layer)`: the module's `IAgentConversation<TSelf>` queries by their agents' names) |
| `modules.infrastructure` *(links of a chain since #922, ADR-0023)* | each module's `<Module>InfrastructureModule.cs`, links of the chain in `Add<Module>Infrastructure(configuration)`, `Layer` and `configuration` in scope | 0+ | ef-core (`.AddModuleDbContextOf(Layer, configuration)`, `.AddModuleAdapters(Layer)`), bus library wolverine and transport none (`.AddModuleUnitOfWork(Layer)`), event-store marten and kurrentdb (`.AddModuleEventStore(Layer, configuration)`), reads dapper (`.AddReadConnection(configuration)`) |
| `modules.api` *(added for #922, ADR-0023)* | each module's `<Module>ApiModule.cs`, links of the chain in `Add<Module>Api()`, before the base's own `.AddModulePolicies(Layer)` with authorization choices, `Layer` in scope | 0+ | contract-interface (`.AddModuleApis(Layer)`: the module's implementations of a module API, `I<Module>Api` in Contracts) |
| `modules.endpoints` *(added in M1-02)* | `src/BuildingBlocks/Modules/ModuleEndpoints.cs` | 0+ | minimal-apis (maps `IEndpoint`s), keycloak, generic-oidc and entra-id (`group.RequireAuthorization().RequireAPerson()`: a signed-in caller whose token names a person, #928; an application's own token only where the endpoint is marked `.AllowApplications()`, #1061) |
| `persistence.options` *(added in M1-03)* | `PersistenceRegistration.cs` and each module's design-time factory (owned and declared by ef-core); `options`, `connectionString` and `schema` in scope | **exactly-one** | postgres (`options.UseNpgsql(connectionString, ...)` with the history table in `schema`) |
| `persistence.host-options` *(added for #925, declared by ef-core)* | `PersistenceRegistration.cs` only, in place of `persistence.options` where the application runs; dotnet ef's design-time factory keeps `persistence.options` | at-most-one | postgres (`options.UseNpgsql(DatabaseDataSource.For(connectionString), ...)`, the host's one data source) |
| `persistence.model-conventions` | `src/BuildingBlocks/Persistence/ModuleDbContext.cs` (owned and declared by ef-core) | 0+ | tenancy column |
| `persistence.context-members` *(added in M1-05)* | `src/BuildingBlocks/Persistence/ModuleDbContext.cs` | 0+ | tenancy column (`CurrentTenantId`) |
| `persistence.interceptors` *(added in #33; separator `,` + newline)* | `src/BuildingBlocks/Persistence/ModuleDbContext.cs` (`OnConfiguring`, rendered only with a contribution); `Dependencies` in scope | 0+ | ddd (`Dependencies.DomainEvents`: dispatches domain events after the save, or after the commit of a transaction), tenancy column (with cross-tenant reads) |
| `persistence.dependencies` *(added for #936, ADR-0028; separator `,` + newline)* | `src/BuildingBlocks/Persistence/ModuleDbContextDependencies.cs`, the record's positional parameters (`<fully qualified type> <Name>`), which every module's DbContext takes by constructor and the other persistence slots read as `Dependencies.<Name>` | 0+ | tenancy column (`ITenantContext Tenants`), tenancy schema-per-tenant (`Tenants` and `IConfiguration Configuration`), ddd (`DomainEventDispatch DomainEvents`) |
| `persistence.dependency-services` *(added for #936, ADR-0028)* | `PersistenceRegistration.cs`, in `AddModuleDbContext`; `services` and `configuration` in scope; registers what the pack's dependencies need wherever a context is registered, with `TryAdd` | 0+ | tenancy column and schema-per-tenant (`AddTenancy()`; the latter the configuration too), ddd (logging and the dispatch) |
| `persistence.design-time-dependencies` *(added for #936, ADR-0028; separator `,` + newline)* | `ModuleDbContextDependencies.ForDesignTime()`, named arguments `<Name>: <expression>`: the stand-ins of a context `dotnet ef` builds without the application | 0+ | tenancy column and schema-per-tenant (a tenant source without a request; an empty configuration), ddd (`DomainEventDispatch.ForDesignTime()`) |
| `persistence.save-changes` *(added in M1-05)* | `src/BuildingBlocks/Persistence/ModuleDbContext.cs` | 0+ | tenancy column (stamps new rows) |
| `persistence.schema` *(added in #253)* | `src/BuildingBlocks/Persistence/ModuleDbContext.cs` (`CurrentSchema`, evaluated at the instance's first use, not at its construction; with a contribution, a model per schema and, outside the module's schema, its migrations and their history moved there); `schema` and `dependencies` in scope | **at-most-one** | tenancy schema-per-tenant (`<module>_<tenant>` for a listed tenant) |
| `migration-runner.preflight` *(added in #253; declared by ef-core)* | `src/MigrationRunner/Program.cs`, before any module's EF Core migrations; `IHost host` and `List<Type> contexts` in scope, `await` allowed | 0+ | tenancy schema-per-tenant (checks every module before any migrates); empty, the runner is unchanged |
| `read-connection.data-source` *(added for #247, declared by backend.data-access.reads dapper; contributions `optional: true`)* | `src/BuildingBlocks/Persistence/Wiring/ReadConnectionRegistration.cs`: one C# expression creating the `System.Data.Common.DbDataSource` that `IReadConnection` opens query handlers' connections from; `string connectionString` (Aspire's `database`) in scope | **exactly-one** | postgres (`Npgsql.NpgsqlDataSource.Create(connectionString)`), sqlserver (`Microsoft.Data.SqlClient.SqlClientFactory.Instance.CreateDataSource(connectionString)`): the drivers their EF Core providers already bring |
| `database.data-source` *(added for #925, declared by database postgres)* | `src/BuildingBlocks/Persistence/DatabaseDataSource.cs`: statements on `NpgsqlDataSourceBuilder builder`, the process's one data source per connection string, before it is built | 0+ | llm.extras rag (`builder.UseVector();`) |
| `migration-runner.steps` *(added in #29; declared by ef-core)* | `src/MigrationRunner/Program.cs`, after every module's EF Core migrations; `IHost host` in scope, `await` allowed | 0+ | an event store's schema (Marten, #28); empty, the runner is unchanged. With services a run is one module's (`Migrations:Module`, #706): `contexts` holds its DbContext alone and `Assembly infrastructure` is its Infrastructure assembly |
| `use-cases.exception-statuses` *(added for #923; a role slot of `backend.mediator`, declared by hand-rolled and wolverine)* | `src/BuildingBlocks/Messaging/UseCaseLog.cs`, arms of the switch of `StatusOf(Exception exception)`, each indented eight spaces and ending in a comma: an exception a host exception handler answers with a status, mapped to it, so a use case that throws it logs at that status's level | 0+ | result (`GuardException => 400` with ensure-that guards, `BadHttpRequestException` its own status), ef-core (`UniqueConstraintResponses.IsUniqueViolation` → 409), marten and kurrentdb (`DuplicateStreamResponses.IsDuplicateStream` → 409), postgres (`PostgresErrors.IsConcurrencyConflict` → 409) |
| `use-cases.exception-status-probes` *(added for #923; a role slot of `backend.mediator`, declared by hand-rolled and wolverine)* | `tests/Architecture.Tests/Rules/UseCasesAreLoggedOnce.cs`, elements of the `(string Case, Exception Exception, LogLevel Level)[]` of mapped exceptions, each indented twelve spaces and ending in a comma: per arm of `use-cases.exception-statuses`, an exception it maps, built without a database, and the level its status logs at; the rule fails unless the entry has that level, the type as its error code and no exception attached | 0+ | result (`GuardException` → Information with ensure-that guards, `BadHttpRequestException` 429 → Warning), ef-core (a `DbUpdateException` over a unique-violation `PostgresException` → Information, PostgreSQL only: SQL Server's `SqlException` has no public constructor), marten (`ExistingStreamIdCollisionException`) and kurrentdb (`WrongExpectedVersionException` expecting no stream), both → Information, postgres (a serialization-failure `PostgresException` → Information) |
| `use-cases.exception-status-probe-parts` *(added for #923; a role slot of `backend.mediator`, declared by hand-rolled and wolverine)* | `tests/Architecture.Tests/Rules/UseCasesAreLoggedOnce.cs`, statements before the collection expression of `use-cases.exception-status-probes`, each indented eight spaces: a local a probe builds before its case, so no long or nested creation is an argument (`ArgumentsHoldNoLongOrNestedCreation`); a pack declares only the locals its own probes use | 0+ | ef-core (`uniqueViolation`, the `PostgresException` its `DbUpdateException` probe wraps, PostgreSQL only) |
| `event-store.json-converters` *(added for #121; a role slot of `module.event-store` since #254, declared by marten and kurrentdb)* | `src/BuildingBlocks/EventStore/ModuleEventStore.cs` (the System.Text.Json options of every module's Marten store, or of the events KurrentDB keeps; `JsonSerializerOptions json` in scope; rendered only with a contribution) | 0+ | module.ddd-depth.strict, `optional: true` (writes value objects as their backing values) |

### Frontend

| Slot | File | Separator | Filled by |
|---|---|---|---|
| `web.workspace-packages` *(added in M1-07; a role slot of `frontend.workspace` since #283, declared by pnpm-workspaces, nx and turborepo)* | `web/pnpm-workspace.yaml` | newline | spa (`  - app`), micro-frontends (`app`, `modules/*`), design-system tokens-and-components (`packages/tokens`, `packages/ui`), design-system tokens (`packages/tokens`), design-system web-components (`packages/tokens`, `packages/ui`) |
| `web.pnpm-overrides` *(added for #569; a role slot of `frontend.workspace`, declared by pnpm-workspaces, nx and turborepo)* | `web/package.json` (`pnpm.overrides`: pnpm reads overrides only from the workspace root; rendered only with a contribution). An entry is a package name and the version every dependency in the workspace gets, indented six spaces: `      "swagger-parser": "12.1.0"` | `,` + newline | rtk-query-codegen (`@apidevtools/swagger-parser`) |
| `web.dependencies` | `web/app/package.json` | `,` + newline | react, redux, rtk, router, rhf, zod, tailwind, shadcn, tanstack-table, echarts, oidc, agent-ui ag-ui (`@ag-ui/client`), openapi-fetch, font inter and geist (their Fontsource packages) |
| `web.dev-dependencies` | 〃 | `,` + newline | vitest, testing-library, playwright, axe, rtk codegen, pwa yes (`vite-plugin-pwa`), openapi-fetch (`openapi-typescript`) |
| `web.scripts` | 〃 | `,` + newline | rtk-query-codegen, orval, openapi-fetch (`codegen`) |
| `web.prepare` *(added in M1-07b)* | 〃 (`dev`, `build`, `test`) | ` && ` | rtk-query-codegen, orval, openapi-fetch (`pnpm codegen`), design-system tokens-and-components, tokens and web-components (build the tokens) |
| `web.env` *(added in M1-07b)* | `web/app/src/vite-env.d.ts` | newline | oidc-client-ts (`VITE_OIDC_AUTHORITY`) |
| `web.test-setup` *(added in M1-07b)* | `web/app/src/test-setup.ts` | newline | accessibility (axe matchers), formkit (installs FormKit with the project config for component tests), design-system web-components (defines its elements) |
| `web.lint-ignores` *(added in M1-07b)* | `web/app/eslint.config.js` | `,` + newline | rtk-query-codegen, orval, openapi-fetch (the generated client) |
| `web.format-ignores` *(added for #38)* | `web/app/.prettierignore` | newline | rtk-query-codegen, orval, openapi-fetch (the generated client, `openapi.json`) |
| `web.typecheck-excludes` *(added for #126; declared by react)* | `web/app/tsconfig.json` (`exclude`, rendered only with a contribution) | `, ` | rtk-query-codegen (the generated client, without keycloak: its document starts with no paths) |
| `web.store-imports`, `web.store-reducers`, `web.store-middleware` *(added in M1-07b; declared by redux-toolkit)* | `web/app/src/store.ts` | newline / `,` + newline / none | rtk-query-codegen |
| `web.api-imports`, `web.api-headers` *(added in M1-07b; declared by every api-client pack)* | `web/app/src/api/baseApi.ts` | newline | oidc-client-ts, msal (the bearer token; `reauthorize`'s import) |
| `web.api-unauthorized` *(added for #929, owner decision of 2026-12-13 on #954; declared by every api-client pack, `at-most-one`)* | `web/app/src/api/baseApi.ts`: what the client hands a 401 to, an expression with `renew()`, which resolves true once the sign-in client has a new access token (the request is then asked once more; when the `Authorization` header `web.api-headers` sets has changed since the request was sent, another request renewed the token meanwhile and it is asked once more without a renewal, #1047), and `signIn()`, which asks the app's sign-in state to sign the user in again (which shows a redirect that fails) and answers true when there is one to ask (orval's and openapi-fetch's `ApiError.signingIn`, which the query client does not report). Without a contribution a 401 is an error like any other | none | oidc-client-ts, msal (`reauthorize`, `src/auth/reauthorize.ts`) |
| `web.openapi-paths`, `web.openapi-schemas` *(added for #184; role slots of `frontend.api-client`)* | `web/app/openapi.json` (`paths` after the host's own; `components.schemas`, sorted by name with the host's own) | `,` + newline / blank line | base core (every module's `GET /<module>/permissions/manage` and the `PermissionDto` it answers, with authorization choices; `optional: true`; a module added later gets its probe from add-module, ADR-0005, #609), frontend.dashboards.user-editable (the dashboards module's endpoints), tenancy column with `writes_for_tenants` (the host's `GET /tenants`, #629; `optional: true`) |
| `web.vite-imports` *(added in M1-07)* | `web/app/vite.config.ts` | newline | tailwind, pwa yes |
| `web.vite-plugins` | `web/app/vite.config.ts` | `,` + newline | tailwind, module-federation (`federation(shellFederation)`), native-federation (`shellFederation()`, the `virtual:federation` module), mfe-technique web-components (`shellRemotes()`, the `virtual:remotes` module), pwa yes (`VitePWA({...})`, the service worker and manifest) |
| `web.custom-element-prefixes` *(added for #388; declared by vue, not a role slot: React needs no telling)* | `web/app/vite.config.ts` (Vue's `isCustomElement`: a tag starting with one of these quoted prefixes is left to the browser; rendered only with a contribution; the contributing pack also declares its elements in Vue's `GlobalComponents`, or a template using one fails its type check, #597), and with native-federation or mfe-technique web-components every remote's `web/modules/<module>/vite.config.ts` | `, ` | design-system web-components (`'ds-'`) |
| `web.imports` | `web/app/src/main.tsx` | newline | redux, router, oidc, design-system web-components (defines its elements) |
| `web.providers` | `web/app/src/main.tsx` | `,` + newline | redux, oidc, router — wrappers composed in order |
| `web.styles` | `web/app/src/index.css` | newline | tailwind, shadcn, design-system tokens-and-components (the tokens' Tailwind theme, `@source` for the ui package), design-system tokens and web-components (the tokens' Tailwind theme, or their CSS custom properties with css-modules), micro-frontends (`@source` for the remotes) |
| `web.head` *(added for #693; declared by react and vue, not a role slot)* | `web/app/index.html`, after the title (rendered only with a contribution) | newline | shadcn, shadcn-vue (the script that sets the stored or system theme's `.dark` class before the first paint; with a design system too since #694) |
| `web.shell-imports`, `web.shell-actions` *(added for #693; declared by react-router, tanstack-router and vue-router)* | `web/app/src/App.tsx` or `App.vue` (imports; elements at the end of the navigation bar, or of the sidebar's footer in the shadcn and shadcn-vue shell since #695; rendered only with a contribution) | newline | shadcn, shadcn-vue (`ThemeToggle`; with a design system too since #694); oidc-client-ts (`UserMenu`, in the shadcn and shadcn-vue shell, #695) |
| `web.axe-themes` *(added for #693; declared by test extras accessibility)* | every module screen's `<Name>Page.axe.test.*` (`themes`, each `{ name, switchOn }`; rendered only with a contribution) | `,` + newline | shadcn, shadcn-vue (`dark`, with a design system too since #694; `optional: true`) |
| `web.restricted-imports` *(added in M1-07)* | `web/app/eslint.config.js` | `,` + newline | router, shadcn, react-hook-form, zod — each bans its alternatives; micro-frontends (the shell imports no remote); agent-ui none (no AG-UI or CopilotKit client), agent-ui ag-ui (no CopilotKit) |
| `web.lint-configs` *(added for #607; a role slot of `frontend.framework`)* | `web/app/eslint.config.js` (config objects after the framework's own, each with the `files` it applies to; rendered only with a contribution) | `,` + newline | agent-ui ag-ui (outside `src/api/baseApi.ts`, `src/agents/connectAgent.ts` and, with `frontend.realtime: sse`, `src/realtime/connection.ts`, any reference to `fetch`, `XMLHttpRequest`, `Headers`, `HttpAgent` or `EventSource`, bare or through `window`, `globalThis` or `self` (`HttpAgent` through anything), in a Vue template too) |
| `web.remote-restricted-imports` *(added for #156; declared by module-federation, native-federation and mfe-technique web-components)* | `web/modules/<module>/eslint.config.js` | `,` + newline | mfe-mixed-frameworks no (bans every UI framework but the shell's) |
| `web.ui-package-fields` *(added for #285; declared by tokens-and-components and web-components)* | `web/packages/ui/package.json`, after `"private"` | `,` + newline | native-federation (`"version": "0.0.0"`: native federation shares a package only when its package.json names a version) |

#### The colour-scheme vocabulary *(#694)*

The colours of shadcn's and shadcn-vue's theme come from the chosen
`frontend.color-scheme` pack (blue, green or orange): shadcn/ui's own themes
on its slate neutrals. A function, not a slot, because the theme is itself a
contribution (to `web.styles`), and a contribution cannot read a slot. The
UI library's `src/index.css` keeps slate's neutrals and calls the functions
for the scheme's variables; a design system's tokens call
`color_scheme_brand` for their brand shades and `color_scheme_signal` for
their accent, and only with a scheme, so the tokens of the other UI libraries
keep their indigo brand, their amber accent and one light value per colour. A scheme pack that lacks a function fails generation naming it.
`ColorSchemeTests` fails when a scheme's palettes are not shadcn/ui's values
or a text colour (the primary as text on the background included) has less
than 4.5:1 on its background in either theme, with each design system's
tokens over them too, and when the tokens' accent is less than 60° of hue
from their primary.

| Function | Returns (blue) |
|---|---|
| `color_scheme_light` | the light palette's (`:root`) scheme variables, one per line, indented two spaces: `--primary`, `--primary-foreground`, `--ring`, `--chart-1` to `--chart-5`, `--sidebar-primary`, `--sidebar-primary-foreground`, `--sidebar-ring` (`--primary: oklch(0.488 0.243 264.376);`, …) |
| `color_scheme_dark` | the same variables of the dark palette (`.dark`) |
| `color_scheme_brand` | the entries of the tokens' `brand` group in `web/packages/tokens/src/color.tokens.json`, indented six spaces: `400` (the dark primary), `500`, `700` (the light primary) and `800` as `#rrggbb` (`"700": { "$value": "#1447e6" }`) |
| `color_scheme_signal` *(#721)* | the entries of the tokens' `signal` group, the accent, in the same file and indentation: `500`, at least 60° of OKLCH hue from the primary in both themes (`"500": { "$value": "#d97706" }`; sky `#00a6f4` for orange) |

#### The font vocabulary *(#699)*

The typeface of shadcn's and shadcn-vue's theme comes from the chosen
`frontend.font` pack (inter or geist): a variable font from npm (Fontsource),
which the pack adds to `web.dependencies` and the theme imports, so the build
bundles its files and the page loads no font from another host. Functions,
not a slot, for the colour scheme's reason: the theme is itself a
contribution to `web.styles`. The UI library's `src/index.css` calls them for
its imports and for `--font-sans` and `--font-mono` in its `@theme` block,
beside the type scale (`--text-display`, `--text-title`, `--text-body`,
`--text-caption`). A font pack that lacks a function fails generation naming
it. Each font pack's `src/theme/font.test.ts` fails when `index.html` or
`src/index.css` loads anything from another host.

| Function | Returns (inter) |
|---|---|
| `font_imports` | the `@import` lines of the font's packages (`@import '@fontsource-variable/inter';`; geist: `geist` and `geist-mono`) |
| `font_sans` | the value of `--font-sans`: the font's family first, then the system's (`'Inter Variable', ui-sans-serif, system-ui, sans-serif`) |
| `font_mono` | the value of `--font-mono`: the system's monospace fonts (geist: `'Geist Mono Variable'` first) |

#### The design-token contract *(#373)*

With `frontend.design-system=tokens`, `web/packages/tokens` is the one place
the project's colours live, so another pack's screens read the tokens'
semantic names instead of colours of their own. This is a contract, not a
slot: each pack branches on the choice itself (ADR-0006),
`{{ if project["frontend.design-system"] == "tokens" }}`, and a project
without the tokens keeps its output byte for byte. The tokens pack keeps
every name below; renaming or removing one breaks the packs that read it.
The tokens packages of `web-components` and `tokens-and-components` define
the same names, `muted-foreground` and `destructive` included (#548), but the
screens read them only under `tokens` today.

| Name | CSS Modules | Tailwind | Reads it |
|---|---|---|---|
| `primary` | `var(--ds-color-primary)` | `bg-primary`, `border-primary`, `ring-primary` | the user's bubble, the default button (hover: `primary` at 90%), a pending widget's dashed border, focus outlines and rings |
| `primary-foreground` | `var(--ds-color-primary-foreground)` | `text-primary-foreground` | text on `primary` |
| `accent`, `accent-foreground` | `var(--ds-color-accent)` | `bg-accent`, `text-accent-foreground` | an outline or ghost button under the pointer |
| `surface` | `var(--ds-color-surface)` | `bg-surface` | a widget, an answer bubble, an outline button, a FormKit input |
| `border` | `var(--ds-color-border)` | `border-border` | the borders of inputs, tool calls, the assistant, widgets and table rows |
| `muted-foreground` | `var(--ds-color-muted-foreground)` | `text-muted-foreground` | status lines, speaker labels, notes, help text, placeholders |
| `destructive` | `var(--ds-color-destructive)` | `text-destructive`, `border-destructive`, `ring-destructive` | alerts and invalid inputs |

With a colour scheme (shadcn and shadcn-vue, #694) each colour above also has
a dark value, in `web/packages/tokens/dark/color.tokens.json`, compiled to
`dist/dark.css` under `.dark`, which the tokens' Tailwind theme imports after
the light values.

The tokens also define radius `sm`, `md`, `lg` and spacing `1`, `2`, `3`,
`4`, `6`, `8` (`var(--ds-radius-md)`, `var(--ds-spacing-4)`; with Tailwind
`rounded-md`, `p-4`). The packs read the colours today: the agent panel
(ag-ui), both dashboards packs, tanstack-table's data table, FormKit's inputs
and the radix-headless and Reka UI buttons. `DesignTokensScreensTests` fails
when one of their screens in a tokens project writes a hex colour or a
Tailwind palette class.

### CI

| Slot | File | Filled by |
|---|---|---|
| `ci.backend-steps` | `.github/workflows/ci.yml` (with `aspire-fixture` in the job `unit` too, and in `backend` with `&& needs.changes.outputs.integration-shards == '[]'` added to each condition: with shards those steps run in `unit`) | xunit, nunit or tunit (runs every test project with code coverage, then the coverage gate; the integration tests need Docker, which GitHub's runners have). Each contributed step carries `if: needs.changes.outputs.backend == 'true'` (#980): the job always runs and fails when the change's scope is unknown, its steps run only where the change reaches the backend; `ChangesJobTests` fails a step without it |
| `ci.integration-steps` *(added for #985)* | `.github/workflows/ci.yml` (the `integration` job, before the build; rendered only with `aspire-fixture`; it runs only when the tests are split into shards) | react, vue (pnpm and Node.js for the web app the application starts; the same steps are in `ci.backend-steps`) |
| `pr-template.sections` *(added in M1-06)* | `.github/pull_request_template.md` | fabric (`## Spec and plan`), red-first (`## Tests observed failing`, `## Tests observed passing before the change`) |
| `ci.frontend-steps` | 〃 | pnpm, react (`pnpm format:check`), rtk-query-codegen (generated client is current), accessibility |
| `readme.first-steps` *(added for #11)* | `README.md` (`## First steps`, printed by `fabric new`) | pnpm (create and commit `web/pnpm-lock.yaml`) |
| `readme.prerequisites` *(added for #691)* | `README.md` (`## Run locally`, after the .NET SDK and Docker the base always lists) | pnpm-workspaces, nx, turborepo (Node.js and the pnpm major `web/package.json`'s `packageManager` pins) |
| `e2e.apphost-arguments` *(added for #203; a role slot of `frontend.framework` since #208, separator a space)* | `.github/scripts/e2e.sh` (`dotnet run ... -- <contributions>`; rendered only with a contribution) | anthropic, openai, azure-openai (`optional: true`: the key-shaped values the AspireFixture gives them, without which the AppHost waits for its secret parameters); agent-ui ag-ui (`--Parameters:model-stand-in=true`, order 90: the host's stand-in model answers the agents) |
| `e2e.after-tests` *(added for #282; a role slot of `frontend.framework`)* | `.github/scripts/e2e.sh` (after `pnpm e2e`, while the AppHost still runs; rendered only with a contribution) | screenshot-tests (the screenshot tests, in Playwright's pinned container) |
| `ci.e2e-steps` *(added in M1-09)* | `.github/workflows/ci.yml` | react, vue (builds, then `.github/scripts/e2e.sh` starts the AppHost and runs Playwright); screenshot-tests (`order: 50`, after them: uploads a failed comparison's images as `screenshot-diffs`); without a contribution there is no e2e job |
| `dependabot.updates` *(added for #55)* | `.github/dependabot.yml` (base writes the NuGet and GitHub Actions entries) | the workspace packs (npm for `/web`, whose held versions `npm_held_updates` lists with the reason and the issue, #597); a pack that adds a package ecosystem adds its entry here |
| `dependabot.nuget-ignore` *(added for #613)* | `.github/dependabot.yml` (the NuGet entry's `ignore` list; rendered only with a contribution) | base (`Microsoft.CodeAnalysis.CSharp` at 5.9.0 for Wolverine 7, #1016; 5.0.0 for Wolverine 6 until #615; ef-core held EF Core at Npgsql's rc.3 build until #551); a pack that holds a package version back on purpose ignores its updates here, with a comment naming the issue that lifts the hold, and that issue's change removes the entry |

## Generator changes this needs

1. **Slot separators.** `declares-slots` gains `separator` (default
   newline). JSON lists and object entries need `,` between contributions
   and none after the last; templates cannot know which contribution is
   last.
2. **The generator writes what every pack already declares.** Today
   `adr`, `agents.agents-md` and `agents.briefs` are validated but not
   used. The generator renders each pack's ADR to
   `docs/adr/NNNN-<dimension>-<option>.md` (numbered in selection order;
   since #840 `docs/adr/fabric/<dimension>-<option>.md`, ADR-0018)
   and contributes `agents-md` and briefs to the reserved slots
   `agents.sections` and `agents.brief.<role>`, which the base declares.
   Packs may not contribute to those slots themselves.
3. **A project name.** Templates need `name` (lower kebab-case, from the
   target directory unless `--name` is given) and `namespace`
   (PascalCase). Recorded in `fabric.yaml`.

## Known open point

`frontend.framework.react` owns `web/app/`. That fits a single SPA; for
`multi-app` and `micro-frontends` (M2) the app layout belongs to the
architecture pack and the framework pack must contribute into it. That
recut is M2's first task, not a reason to design for it now.

*As built for `micro-frontends` (#156):* no recut was needed. `web/app` stays the
framework pack's and becomes the shell; each module's remote is a package of its
own, `web/modules/<module>`, owned per module by the technique pack. The one
file whose content changes is the shell's page for a module, which mounts the
remote instead of holding the screens: `react-router` branches on the
architecture there (ADR-0006).
