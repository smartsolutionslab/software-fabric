# ADR-0021: A rule existing projects cannot meet at once ships report-only for one minor release

**Status:** Accepted (owner, 2026-12-09, on #935: the proposal accepted as written). R1 to R4 below record the proposal;
"As built" records how this generator implements it.
**Date:** 2026-12-09

## Context

A release that adds an architecture rule fails every project whose code does not meet it yet. Such a project has two
ways out, and neither works:

- meet the rule in the upgrade's pull request, which for a rule over every module means migrating the whole project in
  one pull request;
- switch the rule off, which the project's own rules forbid: no `#pragma`, no `NoWarn`, no severity change, and an
  architecture rule a project deletes comes back with the next upgrade.

Several open issues propose such rules: names of identity types (#931), primitives in every model type (#933),
conversions only in `*Mappings` (#932), value objects in queries (#930), `!` in `src/` (#920), a probe for every rule
(#926) and assertions through `?.` (#918). The shape follows the transition release of #921: for one minor release the
old way still works, and the release says what is left.

## Decision

- **R1. A rule existing projects cannot meet in one pull request ships report-only for one minor release.** It runs and
  lists every finding in the test output, and fails only from the next minor release on.
- **R2. `fabric upgrade` names each such rule in its summary**, with the release that will enforce it.
- **R3. New projects are unaffected:** `fabric new` and `add-module` generate code that meets the rule, so its findings
  are empty there from the first release.
- **R4. The mechanism is the generator's**, keyed by the release that enforces the rule, so no project switches anything
  off.

Which rule needs it is the pack author's call, made in the pull request that adds the rule: one an unedited project of
the previous release already meets needs no transition and is enforced at once.

## As built

- **The pack declares it on the rule's gate.** An `architecture-test` gate whose `file` is a template of the pack's own
  `files`, rendered to a `.cs` file, may carry `enforced-from: X.Y.0`, the release that fails on the rule's findings.
  The rule is the class the file is written as (SA1649 makes them one), named exactly: a per-module file is one rule per
  module it is written for, each by its own name, so another pack's rule of a similar name (light depth's
  `AggregatesHaveNoPublicSetters` beside strict's `<Module>AggregatesHaveNoPublicSetters`) is never held back with it.
  The pack loader refuses the field anywhere else. R1's "one minor
  release" is checked over the repository's packs: `enforced-from` is at most the minor release after the one this
  generator's version belongs to (`ReportOnlyRuleTests`), so a gate cannot hold a rule back for longer.
- **The generated project knows it from fabric.** The base writes `tests/Architecture.Tests/ReportOnlyRules.cs` from
  the selected packs' gates (templates see them as `report_only_rules`): each rule of the project's own files and its
  release, and the check; a module with report-only rules gets
  `tests/Architecture.Tests/ModuleReportOnlyRules/<Module>ReportOnlyRules.cs` (`module.report_only_rules`), which
  `add-module` writes with the module and the check finds by convention. The
  runner of every test framework asks it before failing: a rule with findings whose release is later than the
  generator version the project's `fabric.yaml` records reports them, as a skipped test whose reason says
  `Report-only until fabric X.Y.0` and lists every finding, and the run passes. Once `fabric.yaml` records that release,
  as the upgrade to it writes, the same findings fail the run. Nothing in the project turns a rule report-only: the
  file is fabric's, `fabric upgrade` takes it from the new generator, and a hand edit of `fabric.yaml` breaks the
  upgrade's base (ADR-0016 D3).
- **The summary.** `fabric upgrade` lists, under "report-only rules", every rule the upgraded project's packs mark
  report-only at the new version, with the release that enforces it. fabric does not build the project, so the
  findings themselves are what the architecture tests list (`dotnet test --project tests/Architecture.Tests`), and the
  summary says so; an agent finishing the upgrade runs them anyway (ADR-0016 D1).
- **The upgrade test** (`ReportOnlyRuleUpgradeTests`): a project with findings for a rule its new packs add upgrades,
  its architecture tests pass and list the findings, and with `fabric.yaml` at the enforcing release they fail on them.

## Consequences

- A rule that needs a transition reaches existing projects as a list of work, not a red build, and still fails a
  project that ignored it for a whole release.
- Every report-only rule is visible in each run's output as a skipped test with its findings; a rule without findings
  passes as any other.
- An `enforced-from` already reached is inert: the rule fails as any other. The pack may drop the field in any later
  change.
- A project that skips the minor release a rule was report-only in meets the rule enforced at once, as SemVer before
  1.0 allows (ADR-0016 D7).

## Note: analyzers are not covered (owner, 2026-12-22, on #938)

This transition covers architecture tests only: it works in the runner of the generated architecture tests, which an
analyzer never reaches. A severity a pack raises in the generated `.editorconfig` has no report-only release: an
upgraded project's Release build fails on its findings from the release that raises it.

For IDE0042, IDE0033 and IDE0330 the owner decided the order instead: the templates meet them in 0.12.0, 0.13.0 raises
them, and its release notes say what an owner has to do.
