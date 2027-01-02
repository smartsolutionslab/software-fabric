# Agent guide — Software Fabric (the generator repo)

This file is read by every agent that works here, whichever model or
runtime it is: Claude Code (via `CLAUDE.md`, which imports this file),
Codex, or any other tool that reads `AGENTS.md`. Rules that only one
runtime needs go in that runtime's own file, never here.

## What this repo is

The generator, not a generated project. It turns a set of choices from
`catalog/catalog.yaml` into a concrete .NET + React/Vue project. Read
`README.md`, then the ADRs in `docs/adr/` in order.

## Non-negotiables

1. **Generate, don't configure** (ADR-0001). A generated project contains
   only the options that were chosen. No runtime switches between options,
   no `if (options.UseKafka)` in generated code.
2. **A pack touches only its own files and declared slots** (ADR-0002).
   A pack that needs to change another pack's output is a design error —
   add a slot instead, in its own change.
3. **An option without a gate is not done** (ADR-0002). Every pack ships
   code, an ADR, agent rules, and at least one check that fails the build
   of a generated project when the rule is broken.
4. **Same input, same output.** The generator is deterministic. No
   timestamps, random IDs or machine paths in generated files.
5. **Nothing is "supported" that the matrix does not build** (ADR-0003).

## Code

- One top-level type per file under `src/` and `tests/`, and the file is named after it (StyleCop SA1402, SA1649,
  the same configuration as generated projects): `PackManifest.cs` holds `PackManifest`. That counts every kind: a
  class, record, struct, interface, enum or delegate, however small, gets its own file. Only types nested inside
  another type, and generated code, are exempt. A Release build fails on a violation.
- An `if` condition is very short, with at most one `&&` or `||`, or has a name that says what holds: not
  `if (pack.Modules.Count > 0 && found && dimension.Scope == DimensionScope.Module)` but
  `if (pack.Modules.Count > 0 && isModuleScoped)`. The name is a method's, a property's or a `bool` local's. A pattern
  (`is "a" or "b"`) is one check. Name what holds in the domain's words, not how it was found out and not as a
  negation; two guards with the same exit are fine. Templates follow it too. Tests fail on a longer one
  (`NamedConditionsTests`, `NamedConditionsLintTests`); a `while`, a `?:` and a returned condition are not checked.
- Never silence a rule with `#pragma`, `[SuppressMessage]`, `NoWarn` or an `.editorconfig` severity; change the code.
- In `Fabric.Packs.Tests`, hand `Generator.New`, `AddModule` and `Regenerate` `Repository.GeneratorPacks`, never
  `Repository.Packs.Packs`: CI runs a pull request's tests by the packs each class used (#987), and a test
  (`PackUseOfTheGeneratorTests`) fails otherwise.

## Workflow

Milestones M0 and M1 are **supervised**: stop at every gate in
`docs/roadmap.md` and wait for a human. Agents work autonomously from M2
on, through the board protocol in ADR-0004.

- Branch from `main`; one issue per branch; PRs target `main`.
- Conventional Commits; a scope is one of `.github/commit-scopes`. CI checks every commit a PR adds.
- Tests first for new behaviour; quote the failing output in the PR.
- A change to `catalog/catalog.yaml` regenerates `docs/catalog.md` (`fabric reference`), and a change to the catalog or
  `packs/` regenerates `build/matrix.json` (`fabric matrix`), in the same PR; a test fails while either is stale. The
  commands are in `docs/catalog-rules.md` and `docs/packs.md`.
- Dependabot (`.github/dependabot.yml`) proposes this repository's NuGet packages and actions weekly, never what
  `packs/` pins. A pull request of its that changes only `Directory.Packages.props` or workflows' `uses:` lines gets
  no model review (ADR-0004) and its verdict within the hour from `cross-model-review-retry`: with every check green, a
  person merges it. Two kinds cannot go green as they are:
  - a test holds the templates or a list to the same version (`ActionVersionsTests`, `NuGetReleaseTests`);
  - it changes a composite action (`.github/actions/`), which `dependency-update.sh` does not exempt, so a model
    review is owed, and Dependabot's runs cannot do one.

  For those, take the update up in a pull request of your own, for an issue, that moves every place at once;
  Dependabot closes its own when `main` has the version. Never push to its branch, and never widen
  `dependency-update.sh` to let one through.

## Board protocol (from M2)

This repo runs the protocol its packs generate (ADR-0004), copied into
`.github/scripts/board/`; a test fails when the copy drifts from the packs.

- **Take work** with `GITHUB_REPOSITORY=smartsolutionslab/software-fabric
  bash .github/scripts/board/next.sh <lane> <executor> [issue]`. Lanes: `generator`
  (src/, catalog, schema), `packs-backend`, `packs-frontend`, `ci` (workflows,
  build/). With an issue, it claims that one only if it is eligible. Exit 3:
  nothing eligible. Exit 1: the named issue is not eligible, or the claim
  failed; stop and report it. Claude Code: `/next-issue`.
- **An issue that waits on something outside the repository** (a release
  upstream, a nightly failure recurring) says so in a `## Waits on` section;
  `next.sh` skips it until the section is emptied or removed. Never hold such
  an issue by taking `agent:ready` off, and never give it `agent:ready` back
  while its condition is unmet.
- **Work only on the `agent/<issue>` branch you claimed**, push at
  least every two hours, and end every commit with
  `Agent-Executor: <family>-<runtime>/<detail>`.
- **Open the pull request against `main` as a draft** (`gh pr create --draft`)
  with `## Spec and plan` and `## Tests observed failing`; a reviewer of the
  other model family runs on it. On a draft, CI runs the fast stage only (the
  build and the generator's tests), and `build` is red by design: watch `fast`.
- **Mark it ready** (`gh pr ready`) after verify. From then on every push runs
  the tests and profiles the change can alter (ADR-0003, amendment of
  2026-12-10).
- **Escalate instead of guessing** with `escalate.sh <issue> needs:decision
  "<question>"` (or `agent:blocked` with the verbatim failure). A decision
  this repo's ADRs do not settle is always a `needs:decision`: agents
  implement decisions, they do not make them.
- An issue with a human assignee belongs to that human.
- **Phases**, each with a brief in `.claude/agents/`: architect (spec and
  plan) → test-writer (tests first, failing output verbatim) → engineer (may
  not edit those tests) → the reviewer for what the diff touches
  (`backend-reviewer` for `src/` and backend packs, `frontend-reviewer`,
  `security-reviewer`). Without subagents, work the same phases yourself, in
  that order.

## Layout (target)

```
catalog/        catalog.yaml — dimensions, options, rules, profiles
schema/         JSON schemas for catalog and pack manifests
src/            the generator (C#)
packs/<dimension>/<option>/
                pack.yaml + templates + docs (adr, agent rules) + gates
tests/          generator tests + matrix runner
docs/adr/       decisions about the generator itself
```
