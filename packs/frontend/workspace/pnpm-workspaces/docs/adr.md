# Frontend workspace: pnpm

**Status:** Accepted (generated)

## Decision

`web/` is a pnpm workspace. Each frontend application or shared package is a workspace package; the root runs `build`, `lint` and `test` across all of them. CI runs the same three on every pull request.

`web/pnpm-workspace.yaml` sets `minimumReleaseAge: 1440`: pnpm installs no version published less than a day ago. A just-published release is often not yet served by the registry, nor are its new dependencies (`ERR_PNPM_NO_MATCHING_VERSION`, `ERR_PNPM_FETCH_404`), and a day lets a bad or compromised release be withdrawn before it reaches the workspace. CI fails when the setting is missing or below a day.

## Consequences

- Commit `web/pnpm-lock.yaml` once `pnpm install` has created it; CI then installs exactly what you tested.
- Dependabot updates the workspace's packages through its npm entry for `/web`, which also updates `pnpm-lock.yaml`. Its npm entry has `cooldown: { default-days: 1 }`, so Dependabot's version updates wait the same day `minimumReleaseAge` does and propose no release pnpm would hold back (#890). The cooldown does not apply to security updates: a security fix less than a day old can still be proposed, and pnpm refuses it until that version is listed under `minimumReleaseAgeExclude`.
- A committed lockfile still installs as is. `pnpm add`, or a pin of a release less than a day old, fails with `ERR_PNPM_NO_MATURE_MATCHING_VERSION` until the release is a day old. A security fix that cannot wait is taken by listing each package pnpm names under `minimumReleaseAgeExclude`, each as its exact version (a young release often brings young dependencies of the same version), with the reason in the pull request; the setting itself is never removed or lowered. CI fails on any entry that is not one exact version (`<package>@<exact version>`, scoped names included); `*`, a bare name or a range would turn the protection off.
- An install can fail for a few seconds when a package has just turned a day old but a dependency it pins was published seconds or minutes after it, as a monorepo's packages often are: `ERR_PNPM_NO_MATURE_MATCHING_VERSION` names the dependency, a little short of a day (#945; seen with `tldts` 7.6.5 and `tldts-core` 7.6.5, published 23 s apart). The failure clears by itself once the dependency is a day old too, a few seconds later, perhaps a little longer with pnpm's metadata cache. It is a known failure, not the project's: re-run the job. No retry is added to the install or the CI step, and `minimumReleaseAgeExclude` is not used for it.
