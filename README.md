# Software Fabric

A generator for larger industrial and SaaS applications — .NET backend,
React or Vue frontend — built so that 10–20 coding agents can work on the
generated project in parallel, coordinated through GitHub.

Two halves, one repo:

- **The generator.** You pick options from [`catalog/catalog.yaml`](catalog/catalog.yaml)
  (database, event sourcing, message bus, CQRS, DDD depth, test strategy,
  micro-frontends, state management, UI library, …) or start from a profile.
  The generator produces a concrete project with those decisions fixed —
  code, ADRs, agent rules and the gates that enforce them.
  See [ADR-0001](docs/adr/0001-generate-dont-configure.md).
- **The fabric.** Every generated project ships with the agent setup:
  `AGENTS.md`, Claude Code agents and skills, a GitHub board protocol in
  which agents claim their own issues and escalate to developers, and
  cross-model review. See [ADR-0004](docs/adr/0004-github-is-the-coordination-bus.md).

## Status

M0 (generator core) is done. M1 (profile `saas-standard-react` end to end)
is done; its gate passed on 2026-10-31: the base pack, the backend packs, the Aspire integration
tests and the frontend are real (M1-01 to M1-07): a generated app signs a
user in through Keycloak and lists a module's data, checked end to end with
Playwright. Every generated project carries the board protocol (M1-08):
agents claim issues, escalate to developers and get reviewed by another
model family through GitHub alone. CI generates the profile with the CLI
and puts it through its own CI, end-to-end tests included (M1-09). In the
pilot (M1-10) an agent delivered an issue in a generated project through
the board protocol, reviewed by another model family and merged on green CI. `tests/Fabric.Packs.Tests`
generates the profile from the real packs — empty stand-ins for the rest —
builds it, runs its tests, installs, builds, lints and tests its web app, and starts it against real PostgreSQL and RabbitMQ
containers.

| Artifact | Purpose |
|---|---|
| [`catalog/catalog.yaml`](catalog/catalog.yaml) | Every option, its scope and its rules |
| [`docs/catalog-rules.md`](docs/catalog-rules.md) | The rule grammar the catalog uses |
| [`docs/catalog.md`](docs/catalog.md) | Every dimension and option, generated from the catalog by `fabric reference` |
| [`docs/packs.md`](docs/packs.md) | How to write a pack: layout, targets, template model, slots |
| [`schema/pack.schema.json`](schema/pack.schema.json) | What an option pack must declare |
| [`docs/adr/`](docs/adr/) | Decisions 0001–0016 |
| [`docs/roadmap.md`](docs/roadmap.md) | M0–M4 and the M0 task list |

## Using it

```bash
dotnet build Fabric.slnx -c Release
```

```bash
fabric() { dotnet src/Fabric.Cli/bin/Release/net11.0/fabric.dll "$@"; }
fabric profiles
fabric validate --profile saas-standard-vue --set backend.database=sqlserver
fabric new ../shop --profile everything --catalog tests/fixtures/minimal/catalog.yaml --packs tests/fixtures/minimal/packs
fabric add-module billing --project ../shop --catalog tests/fixtures/minimal/catalog.yaml --packs tests/fixtures/minimal/packs
fabric matrix --catalog catalog/catalog.yaml --packs packs --extra build/matrix-extra.yaml --output build/matrix.json
fabric reference --catalog catalog/catalog.yaml --output docs/catalog.md
```

`fabric new --namespace SmartSolutionsLab.Shop` writes the project's C#
in that root namespace instead of the name in PascalCase (`Shop`), and
records it in `fabric.yaml`; `add-module`, `upgrade` and `change` use the
recorded one. It must be dotted C# names (ASCII letters, digits and
underscores, each starting with a letter, none a keyword), not under
`System` or `Microsoft`. Without it, nothing is recorded.

`fabric add-module` adds a module to a project this fabric wrote. In one
another version wrote it writes nothing and says what to do: run `fabric
upgrade` first, or install the newer fabric that wrote it (ADR-0005). Only a
module that brings a pack new to the project, another style or event store,
is merged and needs a git repository with a clean working tree.

`fabric upgrade` brings a generated project up to the running fabric
(ADR-0016). In the project, the top of a git repository with a clean working
tree, it writes the project again from `fabric.yaml` twice: with the running
fabric, and with the version `fabric.yaml` records, installed from the feed
below (or `--from <path to that fabric>`, a tool or its `fabric.dll`, for one
that cannot be installed). It then merges the first into the project
three-way, with the second as the merge base: a file only the generator
changed is taken, one both changed is merged, and where the edits overlap it
is left as a git conflict. Nothing is committed; the summary it prints lists
each file and what the upgrade does not guarantee. A `fabric.yaml` without a
generator version, with a `-dev` version, or with a catalog hash the
recorded version does not write is refused, because the tree that generated
it cannot be reproduced. A project a newer fabric wrote is refused too, since
the merge would take it back: install that version or a later one, as the
refusal says. `add-module`, `change` and `remove-sample` give the same advice
for it (ADR-0016 D4).

A merge can list a package twice without a conflict: the project has an entry
for it on one line, and the merge adds the generator's on another.
`upgrade`, `change`, `add-module` and `remove-sample` name each such package in
their summary, with its project file (`.csproj`, `.props` or `.targets`), the
line and version of every entry, and whether the entries are the same. They
remove none and, as with a conflict, exit with 0: keep one entry yourself.
Entries under different conditions or target frameworks, and a package the
project listed twice before the merge, are left alone. Entries are compared
within one file, not across files that import one another.

**Upgrading to 0.17.0 with `backend.email: smtp`:** the host checks
`Email:SenderAddress` when it starts (#1166). A deployment whose sender is empty,
has no domain (`noreply`, `Shop <noreply>`) or is not an address starts today and
fails at every e-mail; after the upgrade it does not start, and the error names
the setting. Give it a full address, such as `noreply@example.com`, before you
deploy the upgrade.

With a module in the ddd style, the new architecture rule
`NoDomainEventReactionSendsEmail` fails a domain-event reaction that takes
`IEmailSender` (#1170). The pack used to allow it and said a failed send is retried
there; nothing retries a reaction, so its e-mail is lost while the server is down.
Publish an integration event and send from its consumer.

**Upgrading any project to 0.17.0:** an `if` condition has at most one `&&` or `||`,
or a name that says what holds (#1174). The new architecture rule
`ConditionsAreShortOrNamed` reports each longer one, naming file, line and
condition, as a skipped test, and the web app's lint warns of the same
(`conditions/short-or-named`; in Vue also a template's `v-if`). Nothing fails yet:
both do from 0.18.0 (ADR-0021), so name them before that upgrade. The
generator's own templates follow the rule, so the upgrade changes conditions in
many files it wrote; where you edited the same lines, the merge leaves a conflict.

**Upgrading to 0.16.0 takes the NuGet releases of December 2026** (#1135), and
some change what a project does. Check these before you deploy the upgrade:

- MailKit 5.2.1 refuses an address without a domain. `Email:SenderAddress` and
  every recipient need one.
- Wolverine 7.4.4 reads the time from the `TimeProvider` the host registers for
  retention, scheduled retries and its nodes' heartbeats too. A test of yours that
  gives a whole host a `FakeTimeProvider` has to `Advance` it for a retry to run.
- Marten 10.7.0 does not retry a write in a transaction your code opened, and the
  MigrationRunner replaces a few of its functions; no table changes.
- OpenTelemetry 1.22.0 writes `url.query` without the leading `?`. A dashboard or
  alert of yours that matches it has to follow.
- KurrentDB runs as 26.2.3 and Ollama as 0.40.26 in development, the images the
  new hosting packages name. If you go back to the older KurrentDB, delete its
  local data volume: an older server may not read what the newer one wrote.

`global.json` now requires SDK 11.0.101, or a later 11.0 SDK (#1138): its
runtime 11.0.1 has December's security fixes. Install it wherever you build,
also in a CI or container image of your own that brings its SDK, before you take
the upgrade; the generated workflows install what `global.json` asks for. With
only 11.0.100 installed, `dotnet build`, `run`, `test` and even `dotnet
--version` in the project stop at once with exit code 155 (on Linux) and "A
compatible .NET SDK was not found." and "Requested SDK version: 11.0.101",
naming the `global.json`. Where you run the application, install runtime 11.0.1:
`global.json` says nothing about a server that has only a runtime.

**Upgrading to 0.14.0 with an agent panel (`frontend.agent-ui: ag-ui`):** the
host now refuses an agent run that holds anything but text, tool calls and
their results, or more than 100 messages, 200 texts, calls and results, or
32,000 characters (#950). An agent of yours that takes images or longer
conversations stops doing so until you change
`src/Host/Agents/AgentRunLimits.cs`. If the project already bounds its runs,
the upgrade leaves git conflicts where the two differ: keep your numbers and
your texts, which the generated tests read from your code. `tests/AgentRuns.Tests`
compiles every file in `src/Host/Agents` and `src/Host/Wiring/Agent*.cs`: a file
of your own there may need a reference in that project.

**Upgrading from 0.12.0 or 0.13.0 with a default authorization policy of your
own,** set as `AuthorizationOptions.DefaultPolicy` or answered by an
`IAuthorizationPolicyProvider`: those releases' `RequireAPerson()` left it out on
every module route (#1046). A token that names a person was admitted there
without meeting what your default policy asks for beyond a signed-in user (an
audience, a scope, a claim); policies an endpoint names were enforced. The host's
`GET /tenants`, which a project with a tenant column and roles has, asked for its
named policy alone in every release before 0.14.0. 0.14.0 enforces the default
policy on both, and the upgrade's summary says so. Until you upgrade, change
`src/BuildingBlocks/Identity/Wiring/PersonEndpoints.cs` as 0.14.0 writes it, and
add a bare `.RequireAuthorization()` to `/tenants` in `src/Host/Program.cs`. A
project whose default policy is ASP.NET Core's own, a signed-in user, is not
affected.

**Upgrading to 0.14.0 with applications that call the API as themselves** (the
client-credentials grant: a nightly job, another service): every module route
refuses their tokens from 0.14.0, with 403 and `<module>.identity-incomplete`, as
an application is no person (#1061). Before, its id passed for a person's. Map
each endpoint such an application calls with `.AllowApplications()`, before you
deploy the upgrade; its policies still apply. With `generic-oidc`, the provider
has to mark these tokens with `idtyp` `app` (docs/adr/fabric/, authentication);
unmarked ones still pass for people. With `entra-id`, a user's token needs its
scope (`scp`), which Entra ID always issues: an identity stand-in or a test token
of your own has to carry it too.

**Upgrading to 0.15.0 with a realtime stream and sign-in:** the browsers' stream
(`/hubs/events` or `/server-events`) serves people only (#1086). An application
that listens with a token of its own gets 403. If one has to listen, map the
stream in `ServerEventsEndpoints.cs` with `.AllowApplications()` before you
deploy the upgrade; it then receives every event a browser of its tenant would,
or every event without tenancy.

**Upgrading from before 0.14.0, where a branch protection requires CI's checks:**
require `backend`. The generated CI now runs only what a pull request affects
(#980), so `frontend` and `e2e` are skipped when a change does not reach them,
and GitHub counts a skipped check as passed. `backend` always runs and fails
when what the change affects could not be computed; required beside it,
`frontend` and `e2e` still block when they run and fail. A job of the project's
own that `needs` one of them is skipped with it unless it runs under
`if: ${{ always() }}` and reads their results, and a step of its own in
`backend` takes `if: needs.changes.outputs.backend == 'true'`. The first pull
request, whose base has no `.github/scripts/affected.sh`, still runs
everything; so does one labelled `ci:full`, a label to create once, and one
against any other branch than the default one.

**Upgrading to 0.14.0 with a `.github/scripts/test.sh` or a "Test" step you
changed:** `test.sh` now runs the test projects side by side, one per core, and
those that start the AppHost alone after them; on a pull request CI gives it the
modules and test files the change reaches (#982). A test project of yours that
cannot run beside others (a fixed port, a shared file) runs after them when it
references `src/AppHost`; otherwise pass `--parallel 1`. Every project now runs
when one fails, and the script names the failed ones at the end.

**Before you upgrade to 0.14.0 with `backend.result-style: union` or
`backend.absence: nullable`:** 0.14.0 deletes the old API of `typed-outcomes` and
`option` that 0.13.0 kept beside the new one for code moved over (ADR-0016 C5,
#1096): `Success`, `Failure`, `IsSuccess`, `IsFailure`, `Match` and `MapError` on
a result, `Option<T>`, and `HasValue`, `Value`, `Match`, `Map` and
`GetOrDefault` on a `T?`. Code of yours that still uses it no longer compiles.
Run `fabric codemod` with fabric 0.13.0 first, rewrite what it names, and
upgrade when `OldResultApiIsReplaced` and `OldAbsenceApiIsReplaced` list nothing
any more. The codemod of 0.14.0 only refuses: the old API it asks is gone. If you
have upgraded already, go back to the commit before the upgrade, run 0.13.0's
codemod there, and upgrade again. The upgrade then deletes
fabric's files of the old API. `HandlersReturnResults` refuses a handler that
returns a `Result<T, ApiError>` again; answer `Result<T>`.

**Upgrading to 0.14.0 with integration tests of your own:** every class in
`tests/Integration.Tests` now names the modules whose change can alter it,
`[Trait("Module", "Billing")]`, or carries `[Trait("Module", "All")]` or
`[Trait("Scope", "Platform")]` (`Property` instead of `Trait` with NUnit and
TUnit), and a pull request's CI runs the classes its change reaches (#984). The
generated classes are tagged. Tag yours: until the last one is, every
integration test runs, as before. The architecture rule
`IntegrationTestsDeclareTheirModules` lists them, report-only until 0.15.0.

**Upgrade to 0.14.0 before you add a module with it.** From 0.14.0 `fabric
add-module` refuses a project another fabric version wrote, whatever the
module: it names both versions, says to run `fabric upgrade` first, and writes
nothing (ADR-0005, #1059). Before, it only refused when the module had to be
merged.

**Upgrading to 0.14.0 with a CI step of your own that reads `format.sh`:** on a
pull request the generated CI now checks only the whitespace of the C# files
the pull request changed (`format.sh --verify-no-changes --since HEAD^1`, #981),
and its `backend` job checks out two commits for it. The code style is the
Release build's, which now also reports `Int32` for `int` (SA1121). Where you
changed the checkout or the "Check formatting" step, the upgrade leaves a git
conflict: keep your own lines, with `fetch-depth: 2` if you take `--since`, or
the step without it to check every file as before.

**Upgrading to 0.14.0 with shadcn/ui or shadcn-vue and focus rings of your own:**
`src/theme/contrast.test.ts` now also reads the classes in `src/` that colour a
ring for the focus or for a refused field, and fails below 3:1 (#1085). The
generated components had `focus-visible:ring-ring/50` and
`aria-invalid:ring-destructive/20`; the upgrade writes them at full opacity. A
field of your own that copied those classes, or a component the shadcn CLI
added, fails `pnpm test` at once, named with its file and class: take the
opacity off (`focus-visible:ring-ring`, `aria-invalid:ring-destructive`) and
delete the `dark:aria-invalid:ring-destructive/40` beside it. With the
`screenshot-tests` extra, a baseline that shows a focused control is stale. With
radix-headless or Reka UI the generated rings change the same way, but no test
reads yours.

The test measures a ring on a phone's sidebar too, a sheet over the dimmed page
(#1092). There the light theme's ring had 2.1:1 to 2.8:1 with the green and the
orange colour scheme, so the upgrade darkens `--ring` and `--sidebar-ring` one
shade in their light palettes, to the primary's; the names stay, blue and the
dark themes keep their values. A ring colour of your own fails `pnpm test` when
it has less than 3:1 there: darken it in `:root`. Where you changed the opacity
of the sheet's overlay, give `dimming` in the test the same value.

**Upgrading to 0.16.0 with a web app:** its npm packages move to their newest
versions (#1135), three across a major: `@microsoft/signalr` 11, jest-dom 8 and
react-chartjs-2 6. Run `pnpm install` in `web/` and commit the lockfile. Code of
your own may need a change:

- a test that calls a Vite plugin's `load` hook passes the third argument Vite
  8.4 gives it, as `remoteBoundary.test.ts` does;
- with RTK Query, removing a cache entry now aborts its running request, and its
  `unwrap()` or `queryFulfilled` rejects: catch that where nothing does;
- with orval, `setQueryData` checks what it is given against the answer's type,
  so a stand-in has to be complete;
- with FormKit, an input's props are type-checked, and `onInput` may be given
  `undefined`;
- with MSAL, `msalConfig.ts` keeps the operating system's account broker off,
  which MSAL 5.32 turned on by default;
- with the `screenshot-tests` extra, the browser is a newer one: look at the
  baselines that differ, and write them again.

**Upgrading to 0.16.0 has TypeScript 7 check a web app's types** (#597). The
check takes a fraction of the time, and every package of `web/` now has two
TypeScripts: `@typescript/native` is 7 and gives `tsc`, `typescript` is 6, for
the tools that need its API. The upgrade changes the generated packages'
scripts, versions and, with Vue, `tsconfig.json`. There is no release that only
reports what is new: it is the compiler, not an architecture rule (ADR-0021).
After the upgrade run `pnpm install` in `web/`, then `pnpm build`, and commit the
lockfile. What of yours may need a change:

- a script that calls `typescript/bin/tsc`, or a package of your own under `web/`
  that has only `typescript` and calls `tsc`: neither is there any more once you
  take the new `typescript`. Give the package `@typescript/native` as `web/app`
  has it, and resolve it as `web/app/check-declarations.mjs` does;
- code that imports from `typescript` gets TypeScript 6, as before. Do not expect
  7 there.

With Vue, `tsc -b --runExternalCode` takes the place of `vue-tsc -b`. The flag lets
`tsc` run `@vue/content-mapper`, the pinned package that reads `.vue` files for it
and is still an alpha, so CI checks them with `vue-tsc` as well. The Vue pack's ADR
says whose code runs. Templates are checked more strictly than before, and the
build names each place:

- a component the template does not import (`Property 'X' does not exist`):
  import it, or declare one installed globally in Vue's `GlobalComponents`;
- a custom element of your own, `ds-` or not, likewise. With
  `frontend.design-system: web-components`, add it to
  `src/design-system-elements.d.ts` in the app and in every remote;
- an attribute, property or listener the component neither declares nor passes on
  to something that takes it;
- a `v-model` whose component may write back what its variable does not take: a
  FormKit select gives `undefined`, so type it `ref<string | undefined>('')`;
- a syntax error in a template's expression;
- a package of your own with `.vue` files needs `contentMappers` in its
  `tsconfig.json` and the scripts `build` and `typecheck:vue-tsc` as `web/app`
  has them.

Leave jsdom at 31.2.0 while Vitest is at 5.1.2: with 31.3.0 a test that hands a
`Blob` to `URL.createObjectURL` or `fetch` fails.

**Upgrading to 0.16.0 moves a project to Node.js 26** (#1144), the active LTS
line; 22 reaches its end of life on 2027-04-30. The upgrade changes the generated
workflows and the README's "Run locally". What is left to you:

- on every machine, install Node.js 26, and pnpm with the command the README
  names: Node.js ships no corepack since 25, so `corepack enable` is not there;
- workflows, jobs, images and deployments of your own: 26 as well. An image that
  ran `corepack enable` installs pnpm with `npm install --global pnpm@<version>`
  instead, the version `web/package.json`'s `packageManager` pins. The new
  architecture rule `TheProjectNamesOneNodeVersion` names every `setup-node` step
  and every Dockerfile's `FROM node:` while there are two versions, and every
  image, Node.js or not, that depends on an `ARG` without a default: give it one.
  Settings outside the repository, such as a hosting service's, it cannot see;
- a project that moved to 26 by itself has nothing to do in its workflows. Where
  it rewrote the README's Node.js line the merge conflicts there: keep either. A
  rule of its own that compares an image with CI may stay beside the new one.

**Architecture rules of your own declare a scope by 0.15.0.** From 0.14.0
`IArchitectureRule` has a member `Scope`, what the rule searches, and
`EveryRuleLooksAtSomething` names each rule whose scope is empty (#926). A rule
you wrote compiles without it and is listed as declaring none; from 0.15.0 the
finding fails the tests. Add `public RuleScope Scope(ArchitectureModel model)`
to it, as fabric's own rules have it, or answer `RuleScope.MayBeEmpty("why")`.
From 0.15.0 it also fails on a scope that is empty or throws, on a module without
one of the projects fabric gives it (`Billing.Application`), and on a project
under `src/Modules` whose assembly the tests do not load: one of your own that is
no part of a module, a seeder say, moves out of `src/Modules`.

From 0.14.0 the architecture rule `LogPlaceholdersNameNoPersonalData` lists each
`[LoggerMessage]` placeholder under `src/` named after personal data or a
credential, such as `{Email}` or `{Token}`; 0.15.0 fails on them.

**Architecture rules of your own have a probe by 0.16.0.** From 0.15.0
`IArchitectureRule` has a member `Probe`, an example that breaks the rule, and
`EveryRuleFailsOnItsProbe` names each rule that does not report its example
(#1075). A rule you wrote compiles without it and is listed as declaring none;
from 0.16.0 the finding fails the tests. Give it a `RuleProbe.Planting(path,
content)` as `NoControllers` has it, and let it read `model.Root` and
`model.Sources` where it read `Repository.Root` and `Sources.All`, which still
work but show it the project, not the example.

**A strict module keeps primitives out of all its types by 0.15.0.** From 0.14.0
the rule `<Module>ModelsHoldNoPrimitives` lists each primitive a read model, an
error, an application model or a public method of a strict module's Domain,
Application and Infrastructure holds, takes or answers (#933); from 0.15.0 the
finding fails the tests. The types fabric wrote change with the upgrade: use
cases answer an identifier, not a `Guid`, and errors and read models hold value
objects, so your own code that reads one gets a `.Value` or takes the value
object. In a strict `dashboards` module `WidgetPlacement` moves from the
Application project to the Api project, beside the request that holds it, and an
event-sourced one has no `DashboardWidget.From` any more: a widget is a record of
value objects, made with `new`. The HTTP contract, the columns and the stored
documents stay the same. Another service's answer in Infrastructure is marked
`[HoldsPrimitives("why")]`.

**Upgrading to 0.14.0 with a changed wait in `web/app/e2e/agent-panel.spec.ts` or
`web/app/e2e/remotes/<module>.spec.ts`:** the generated tests waited, after the
click on a page's link, for a heading by part of its name, which a start page
headed `my-assistant` or "AI assistant" has too (#1062). They now ask for
`{ name: 'Assistant', level: 1, exact: true }`. Where you changed that line
yourself, the upgrade leaves a git conflict: keep your own text for the name,
and `level: 1, exact: true` beside it.

**`tests/Fakes` is a class library from 0.14.0** (#926), which the generated
test projects reference instead of compiling its sources. A fake of your own
stays where it is, internal or not, and a line of yours that compiles one source
of the folder beside the reference is ignored. A fake that uses a module's types
no longer compiles there: move it to that module's test project. One that uses
another project or package needs its reference in `tests/Fakes/Fakes.csproj`.
With awesome-assertions, a fake cannot use the extensions in `tests/Assertions`
(`.Value()`, `.Be(sequence)`): only test projects compile them. A test project
of your own that compiles the folder keeps working.

**Upgrading to 0.14.0 with end-to-end tests of your own:** every test under
`web/app/e2e` now carries a Playwright tag, the module it exercises
(`{ tag: '@order-management' }`) or `@app`, and `src/e2e.test.ts` fails a test
without one, or with one that is no module (#983). Tag yours after the upgrade;
the failure names each. On a pull request CI then runs the changed modules'
tests alone. The generated tests are tagged, some under a shorter title: where
you changed one of those, the upgrade leaves a git conflict.

**Upgrading to 0.14.0 with `backend.test.integration: aspire-fixture`:** the
integration tests may now run in several CI jobs at once (#985). Every such
project gets the same, longer `ci.yml` (about 160 lines more) and `test.sh`
(about 130 more), a planner, `.github/scripts/integration-shards.sh`, its
architecture rule, `shard-weights.txt` beside the tests, and the setting
`backend.test.integration.aspire-fixture.shards` in `fabric.yaml`. At its
default of 1 the work stays what it was: `backend` runs everything, and two more
jobs, `unit` and `integration`, show as skipped. Keep `backend` as the required
check, not those two. To split the tests, set the number in `fabric.yaml` to 3,
say, and give the slow classes their seconds in `shard-weights.txt`; nothing is
generated again.

**Upgrading to 0.14.0 with `backend.test.integration: testcontainers`:** the upgrade
adds `tests/coverage.settings.xml` and `.github/scripts/test.sh` passes it to the
coverage tool, whose run-time instrumentation it switches off. With the host in the
test process that clashed with the one on disk in some builds, and every integration
test failed with an `InvalidProgramException` (#1073). The MigrationRunner and the
migrations it runs no longer count as covered; the coverage gate never checked them.
A gated figure can fall slightly, since the two together also counted lines nothing
ran: if a module or the Kernel falls below its threshold, add the missing test. Where you changed `test.sh`'s `dotnet test` call yourself, the upgrade
leaves a git conflict: keep yours and add
`--coverage-settings "$PWD/tests/coverage.settings.xml"`.

`fabric change --set frontend.color-scheme=orange` changes a choice the
catalog marks `changeable` (ADR-0016 C1 to C3) in a project this fabric and
catalog wrote, in the same kind of merge: the project written from its
recorded choices is the merge base, the project written with the changed
choice is merged in, and `fabric.yaml` ends up recording it. A dimension
the catalog does not mark is refused, by name, before anything is touched;
a project an earlier fabric wrote is upgraded first. With `--module billing` it
changes a module's own choices, one a pack brings (`assistant`, `dashboards`)
too, along the transitions the catalog lists, such as `module.style` from
`crud` to `ddd` (ADR-0016 C4).

`fabric remove-sample billing module-sample` removes a sample from a module,
in the same kind of merge, and records it in `fabric.yaml` (ADR-0029), so an
upgrade does not bring it back:

```yaml
modules:
  billing:
    module.style: ddd
    removed-samples: [module-sample]
```

The samples are `module-sample`, the `Sample` every added module starts with,
and `ask-the-model`, the use case of a project with a model provider. A
sample file the project edited is left as a git conflict, never deleted
silently. The sample's migration is deleted with it, unless the module has
migrations of its own; pass `--keep-migration` when a database outside your
machine has the sample's table, and add the migration that drops it. A
project that deleted a sample by hand runs the command once to record it.

Two choices change in one direction only, and only with fabric 0.13.0 (C5):
`backend.result-style` from `typed-outcomes` to `union`, and
`backend.absence` from `option` to `nullable`. 0.13.0 keeps the old API beside
the new one, so the project's own code still builds after the change; 0.14.0
has removed it and refuses the change. To move a project, use fabric 0.13.0 for
`fabric change` and `fabric codemod`, and upgrade to 0.14.0 once nothing is left
of the old API. What does not build after the change with 0.13.0:

- A `switch` or a pattern on the cases of a result or an option does not
  compile.
- A method that returns a generated store's task as a `Task<Option<T>>` without
  awaiting it does not compile (CS0029). It needs an `await`.
- A method that returns what a generated read model answers with as an
  `Option<IInvoice>`, of an interface, does not compile even with the `await`
  (CS0029): C# converts no interface by a type's own conversion. Declare it
  `Task<IInvoice?>`; its callers' `HasValue` and `Value` keep working.
- What a generated store or read model answers with is a `T?` now. If `T` has a
  `Value`, `HasValue`, `Match`, `Map` or `GetOrDefault` of its own, that member
  comes before the old API's. Mostly the compiler says so (CS8602, or a type
  that does not fit). Where it knows the value is not null, after an
  `if (found is null)` for example, the code can compile and mean something
  else: `found.Value` is then the invoice's `Value`, not the invoice. Write
  `is not { } invoice` there. An `Option<T>` the project declares is not
  affected.

In a project 0.13.0 wrote, the architecture rules `OldResultApiIsReplaced` and
`OldAbsenceApiIsReplaced` list what is left of the old API. Known limit of both:
they do not count an old member used only inside an expression tree,
`Expression<Func<Result<string, ApiError>, bool>>` with `r => r.IsSuccess`. It
does not compile with 0.14.0.

`fabric codemod`, which rewrites a project's own code from that API to `union`
and `nullable`, is a command of fabric 0.13.0. 0.14.0's only refuses, since it no
longer writes the types that tell what a use means, and 0.15.0 removed it (#1108).
Before you run 0.13.0's, read which shapes it rewrites, what it leaves and its
known limits in the
[README of 0.14.0](https://github.com/smartsolutionslab/software-fabric/blob/v0.14.0/README.md).

`fabric matrix` writes the pairwise matrix (ADR-0003): full choice sets
without a profile, each one's `choices` ready for `fabric new --choices`,
that together contain every pair of options with a pack that some valid
choice set contains, and the pairs none does. `build/matrix.json` is checked in, and a test fails when it is
stale; `build/matrix-extra.yaml` adds combinations a defect needs.

`fabric reference` writes `docs/catalog.md`: every dimension and option with
its tier, rules, note and the profiles that use it. It is checked in too, and
a test fails when it is stale.

`build/profiles.sh` is what CI runs in its fast stage, after the build: every
fixture profile generated twice and compared, a module added, every real
profile validated.
`build/profile-ci.sh saas-standard-react` generates that profile from the
real packs and runs the generated project's CI steps against it (Docker,
Node 26 with pnpm and the Aspire CLI bundle needed).
`build/profile-ci.sh saas-standard-react --set frontend.design-system=tokens-and-components`
does the same with overrides, so a pack can go through profile CI before
the profile that needs it is complete.
`build/profile-ci.sh --combination <name> --steps generate,build,test,web`
runs one combination of the pairwise matrix (`build/matrix.json`, ADR-0003)
instead of a profile, without the end-to-end tests: its choices go to
`fabric new --choices`, a JSON file of dimension to option.

### As a .NET tool

A `v*` tag publishes the CLI, with the catalog and the packs inside it, to
the organisation's GitHub Packages feed (`.github/workflows/release.yml`).
Its version is `VersionPrefix` in `Directory.Build.props`, and the tag must
be `v` and that version; bump the prefix after each release. Install it with
a GitHub token that may read packages:

```bash
dotnet nuget add source https://nuget.pkg.github.com/smartsolutionslab/index.json --name smartsolutionslab \
  --username <github user> --password <token> --store-password-in-clear-text
dotnet tool install --global fabric --version <version>
```

`build/tool-check.sh lean-crud <folder>` packs the tool into a folder,
installs it from there into an empty directory, checks `fabric --version`
against the package, and generates and builds the profile with it. With
`--release <tag>` it packs the version without its suffix, as a release
does. `build/release-check.sh <folder>` runs all a release does before it
publishes: the build and the generator's tests under the release's version,
then that check. The release workflow runs it on the tag;
`.github/workflows/release-rehearsal.yml`, started by hand, runs it before
the tag ([Releases](docs/roadmap.md#releases)).

## Stack of the generator itself

C# / .NET 11 CLI, distributed as a `dotnet tool`. Templates rendered with
Scriban. Tests in xUnit.
