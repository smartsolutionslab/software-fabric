# ADR-0003: Support tiers and the test matrix

**Status:** Proposed
**Date:** 2026-10-30

## Context

The catalog allows far more combinations than any CI can build. Testing
each option in isolation misses the defects that matter most here — the
ones that appear when two options meet (a UI library and a styling
approach, an event store and a database, a bus and a tenancy model).

Every option is also permanent maintenance: each library upgrade touches
every pack that uses the library.

## Decision

**Three layers of testing:**

| Layer | Runs | Generates and builds |
|---|---|---|
| Generator unit tests | every PR | — (rule evaluation, slot rendering, determinism) |
| Profiles | every PR | every profile in the catalog, full build + tests + gates |
| Pairwise matrix | nightly | a covering set in which every pair of supported options from different dimensions appears at least once |

A generated project counts as passing when it restores, builds with
warnings as errors, runs its unit, architecture and integration tests,
and its frontend builds, lints and passes its tests.

**Two tiers per option:**

- `supported` — appears in the profile run or the pairwise matrix and
  passed its last run.
- `experimental` — generated with a warning; not in the matrix.

An option is promoted to `supported` only by being added to the matrix
and passing. A `supported` option whose nightly run fails becomes a
`bug` issue on the board; it is not silently demoted.

## Consequences

- Pairwise does not prove every combination works. A defect needing
  three specific options together can slip through; when one is found,
  that triple is added to the matrix explicitly.
- Nightly cost grows with the catalog. Budget is a project decision;
  the matrix runner reports duration per combination so it can be watched.
- Dependency upgrades (Renovate/Dependabot) run through the same layers
  and are well-suited agent issues.

## Amendment (2026-11-06, M3)

The owner's decisions on the M3 plan. The text above stands; where this
section differs, it takes precedence.

**The matrix domain is every option that has a pack**, not only the
`supported` ones. Read as written, the decision above lets no experimental
option enter the matrix, so none could ever be promoted.

- An option without a pack cannot be generated; it joins the domain in the
  PR that adds its pack.
- A *deferred* option stays in the catalog as experimental and has no pack,
  so it is outside the domain. A *dropped* option leaves the catalog. The
  roadmap's M3 section lists both.
- Each combination has one module set: the module defaults, on every module.
  A defect that needs a second module style, or any three options together,
  is covered by adding that combination explicitly, as above.
- A pairwise matrix over experimental options turns the tiers' meaning
  around: `experimental` now means *not yet passing*, not *not tested*. The
  warning on generation stays.

**An option is promoted to `supported` once its pairs pass**: every matrix
combination that contains it is green in the same nightly run. The PR that
changes its tier cites that run. Adding a pack does not promote its option.
The rule above for a `supported` option that fails stands: a `bug` issue on
the board, no silent demotion.

**Cadence:**

| Layer | Runs | Does |
|---|---|---|
| Pairwise matrix, generation | every PR | generates every combination of the covering set; any generation error fails the PR |
| Pairwise matrix, build and test | nightly, and on demand | builds each combination and runs its unit, architecture and integration tests and its frontend checks; no end-to-end tests |
| Profiles | every PR | unchanged: full CI, end-to-end tests included |

Building the matrix on every PR would take CI capacity the agents need for
their own runs; a nightly run does not compete with them. The definition of
passing above already leaves end-to-end tests out.

**Gate.** The matrix counts as green after two consecutive green nightly
runs, which filters out a single flaky failure. M3's gate is that, with
every option in the domain `supported`.

## Amendment (2026-12-10, #987)

The owner's decision on what a pull request's run owes. The text above
stands; where this section differs, it takes precedence. "Every PR" in the
tables above now reads: every pull request that is ready for review, for the
tests and profiles its change can alter.

**A pull request runs the tests and profiles its change can alter.** The
generator's own tests (`Fabric.Core.Tests`, `Fabric.Cli.Tests`) and the
Release build run on every push, first, as the fast stage. Of
`Fabric.Packs.Tests`, a change to an option's pack runs the classes that
asked for that pack, by a record of the packs each class asked for that a
full run on `main` uploads as an artifact of its run; a change to a test
class runs it, the classes that name it and the classes that read the test
sources or the test assembly; documentation runs none; anything else, the generator, the catalog,
a base pack, the build scripts and the workflows among them, runs every
class, and so does a record that is missing or of another state of the
repository. The profile jobs already ran only the profiles a change affects
(M3-09). At most ten test shards and four profile jobs run at a time.

**A draft runs the fast stage only.** Its `build` check fails, saying so:
the check is on the same commit as the ready run's, and a skipped or passing
check on a draft would let the commit merge untested. Marking the pull
request ready for review starts the run that owes the rest.

**An unchanged diff keeps its result.** When a pull request's own diff, its
head against the commit it shares with its base, is byte for byte the one an
earlier run of the pull request already passed, and that run owed the same
tests and profiles, the test shards and profile jobs are not run again;
`build` passes, naming that run. Merging `main` into a branch whose files
`main` did not touch is the usual case.

**What is skipped is decided by what a pull request cannot write.** The
earlier run is found in GitHub's record of runs: a successful run of the
workflow for this pull request, of a commit whose diff is recomputed from
git, that left an artifact naming what it owed. The pack record is an
artifact of a run on `main`. No cache entry decides either: any job of an
earlier commit of a pull request can write one.

**Every push to `main` runs everything**, so "nothing is supported that the
matrix does not build" holds on `main` and in the nightly matrix as before:
the tiers are decided there, never by a pull request's selective run.

**What is accepted:** a defect that shows only in combination with a newer
`main` (a kept result), or in a `Fabric.Packs.Tests` class that reads
`docs/` (`OwnBoardTests`, `ProfileCiTests` and a few others do) after a
change to documentation alone, is found by the run on `main` after the
merge, not on the pull request.

## Amendment (2026-12-26, #986)

The amendment of 2026-12-10 stands, its limit of ten test shards and four
profile jobs at a time included; this one says what the limit is for, how
to change it and which profiles get a job.

**The organisation runs at most 20 jobs at once**, GitHub's limit on the
Free plan, shared by every repository in it. A job past the limit waits, in
this repository or another. Raising the number of shards therefore trades
wall time for runners only while runners are free: past 20 jobs, every
extra job only waits.

**Ten shards and four profile jobs leave runners to the others.** With
`matrix-generation`, one run takes at most 15. The repository variable
`CI_TEST_MAX_PARALLEL` sets another number of shards without a pull
request; unset, it is ten. A full run's tests add up to about 320 minutes,
so ten at a time take about 32 minutes plus the slowest shard's tail,
against 15 to 20 with 30 free runners (both estimates).

**A profile the change does not affect gets no job.** A job that runs no
step still waits for a runner and takes it. `build` waits for the profile
jobs and is the one check that says a pull request may merge: GitHub counts
a skipped check as passed, so `build` fails when an affected profile
failed, was skipped or did not report, and when the job that lists the
affected profiles did not pass.
