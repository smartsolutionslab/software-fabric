# ADR-0005: Modules register by convention

**Status:** Accepted. Amended (owner, 2026-12-26, #1059): `add-module` refuses
a project another fabric version wrote, whatever the module, see the last
section.
**Date:** 2026-10-30

## Context

`fabric add-module` only creates files: it never rewrites a file that
may have changed since generation (ADR-0001). A generated project still
has to build, run and test a module the moment its files exist.

Most project templates register modules in a list — a solution file, a
`ProjectReference` per module in the host, a `services.AddBillingModule()`
line per module in `Program.cs`, a route per module in the frontend. Each
list is a shared file that `add-module` would have to edit, and that 20
agents adding modules in parallel would conflict on.

## Decision

**Nothing in a generated project needs a line per module.**

- Builds find module projects with globs: `build.proj`
  (Microsoft.Build.Traversal) and the host's `ProjectReference` both use
  `src/Modules/*/…` patterns.
- Each module exposes one `IModule` implementation; the host discovers
  modules by assembly scan and lets each register its services and map
  its endpoints.
- Package references per layer come from `src/Modules/Directory.Build.props`,
  keyed on the project-name suffix.
- A pack that needs code in every module puts a generic implementation in
  BuildingBlocks; the per-module file derives from it.
- The frontend finds module routes with `import.meta.glob`.
- The `.slnx` lists the projects present at generation; `add-module`
  prints the `dotnet sln add` command rather than editing it. CI builds
  `build.proj`, so a stale solution file cannot break CI.

**A pack may bring a module.** Some options are a bounded context of their
own, a dashboards module for example. Such a pack declares the module in
`pack.yaml` with the module-scoped choices it pins
(`modules: { dashboards: { module.style: crud } }`, schema/pack.schema.json).

- `fabric new` adds each module the selected packs bring, in name order, as
  `add-module` would: pins first, then the project's module defaults. It is
  recorded in `fabric.yaml` as any module, and the module packs give it the
  normal skeleton. The declaring pack adds the module's own code as
  per-module files with `when: module.name == "<name>"` (ADR-0006).
- A pin the catalog does not allow is a generation error naming the pack.
  A project option's condition on a module dimension is checked against the
  module defaults, as `fabric validate` checks it without packs, so a
  brought module cannot satisfy it. Two packs that bring the same module and
  pin a dimension differently fail, naming both.
- `add-module` refuses a name a selected pack brings: that module starts with
  the pack's choices, and add-module would otherwise take the module defaults.
  The project changes them later with `fabric change --module` (ADR-0016 C4,
  amended 2026-12-25).
- Only a base or project-scoped pack may bring a module. Which module-scoped
  packs are selected follows from the modules, so a module-scoped pack that
  brought one would decide its own selection.

## Consequences

- `add-module` stays a pure file creator, and parallel module work does
  not conflict on registration files.
- A project without a pack that brings a module generates exactly as
  before: no module, `modules: {}`.
- The generator needs no per-module slots (docs/slots.md).
- Startup cost of an assembly scan over a handful of module assemblies —
  negligible, and it happens once.
- Discovery hides wiring: a module that fails to register is found by a
  test, not by reading `Program.cs`. The base ships an architecture test
  that every module assembly has exactly one `IModule`.
- IDE users run one `dotnet sln add` after `add-module`.

## Amendment (2026-11-12, #609)

The owner's decision on #609. The text above stands; where this section
differs, it takes precedence.

**`add-module` also extends the frontend's copy of the OpenAPI document**,
`web/app/openapi.json`, with the paths and schemas the new module adds to
it. Every module's permission probe, `GET /<module>/permissions/manage`, is
an ordinary endpoint described in the document, and the module's page calls
it through the generated client; that client is generated from the copy, so
the copy must have the path the moment the module's files exist.

- What the module adds is what the generator writes for the copy with the
  module and not without it: add-module renders the copy for both choice
  sets and takes the difference. Nothing else in the copy changes, so what a
  person or the integration tests wrote there stays.
- The new paths go where the host serves them: before the first path of a
  module the host maps after the new one (modules are mapped in the order of
  their namespaces, each under `/<module>`), or last. The new schemas go in
  name order.
- add-module refuses, and writes nothing, when the copy already has one of
  those paths or schemas, or when the project has the copy among its
  generated files but not on disk.
- `fabric upgrade` regenerates a project the same way (ADR-0016), so a
  module recorded in `fabric.yaml` has its paths in the regenerated copy too.

The consequence above, that add-module stays a pure file creator, holds for
every file but this one: the copy is a file a tool writes, never one people
edit by hand, and inserting new keys into it cannot conflict with parallel
module work any more than the integration tests rewriting it can.

## Amendment (owner, 2026-11-20, #848)

The owner's decision on #848, option (b) of two. The text above stands;
where this section differs, it takes precedence.

**Context.** A project could not hold modules of different styles. Each
style and event store has a pack with project-wide content (the
`BuildingBlocks.Domain` or `BuildingBlocks.EventSourcing` projects, Marten's
store and its `host.services` and `migration-runner.steps` contributions),
and `add-module` refused any pack new to the project that had some, because
that content would have to be merged into files that may have changed. So
whichever style `fabric new` chose, the other was refused, and `fabric
upgrade` refused a mixed project made by hand too. The alternative set aside,
(a), was to let `fabric new` take the modules up front.

**Decision.** "`add-module` only creates files" holds unless the module
brings a pack new to the project.

- **Which modules merge.** A module whose packs the project already has
  keeps the create-only path above, with no git requirement. A module that
  selects any pack the project does not have yet (another style, another
  event store) merges instead.
- **How it merges.** As `fabric change` does (ADR-0016 C3): this fabric
  writes the project from the `fabric.yaml` it records (base) and the whole
  project with the module, every module composed at once as `fabric new`
  composes them (theirs), and merges theirs into the project three-way with
  D8's merge. Overlapping edits stay git conflicts and the summary lists
  them; nothing is committed. The new packs' files, slot contributions, ADRs
  and agent rules all reach the project in that one merge, written once
  whatever the number of modules that use them.
- **Preconditions,** only in that case: the top of a git repository with a
  clean working tree (D8), and a project this fabric and catalog wrote, so
  `fabric.yaml` records the running version and catalog hash (C3's version
  rule). Each refusal is given before the project is touched.
- **Regeneration.** `fabric upgrade` replays `new` and `add-module` from
  `fabric.yaml` (ADR-0016 E4). At a module that brings new packs the
  regenerated tree becomes that whole project, which is exactly what the
  merge leaves in a project nobody edited, so a mixed project regenerates
  without a refusal. The old fabric that writes an upgrade's base runs its
  `add-module` calls in a scratch tree committed to a git repository of its
  own, so a merging `add-module` can run there too.

**Consequences.**

- A project can hold DDD, event-sourced and CRUD modules, each on the event
  store its module chooses, with each style's project-wide content once.
- The whole-project render puts every module where `fabric new` puts it, so
  the merge that brings a new style also lists the earlier modules in the
  `.slnx`, and may conflict with a `dotnet sln add` line the project already
  has for one of them.
- The first module of a new style needs a commit first and may leave
  conflicts; every later module of that style is created as before.

## Amendment (owner, 2026-12-26, #1059)

The owner's decision on #1059, option A of two. The text above stands; where
this section differs, it takes precedence.

**Context.** The amendment of 2026-11-20 asks for a project this fabric wrote
only when `add-module` merges. When it only created files, nothing checked the
version, although ADR-0016 D5 had decided it for both. From 0.14.0 on a
module's architecture rules derive from rules the project has once (#926), so a
module added with 0.14.0 to a project 0.13.0 wrote does not compile. And
`fabric.yaml` then records 0.14.0 for files 0.13.0 wrote, so a later
`fabric upgrade` takes 0.14.0's tree as its merge base and never brings what
changed between the two.

**Decision.** `add-module` always refuses a project `fabric.yaml` records with
another version than the running one, or with none, whether it would create
files or merge.

- It names both versions and says to run `fabric upgrade` first. For a project
  a newer fabric wrote it says to install that version or a later one instead
  (ADR-0016 D4), since an upgrade with the older one would take the project
  back.
- It exits with an error before anything is written; `fabric.yaml` stays as it
  is.
- The versions are compared as recorded, so a development build
  (`0.14.0-dev`) adds modules to what a build of the same version wrote, and
  the release does not.
- The clean working tree, the git repository and the catalog hash stay
  required only when it merges.

The option set aside, B, was to leave the command as it was and warn in
0.14.0's upgrade notes.

**Consequences.** After a tool update, the first module waits for the upgrade.
A project `fabric upgrade` cannot upgrade (no recorded version, or a
development build's, ADR-0016 D3) gets no module from another version either;
the fabric that wrote it still adds them.
