# Frontend workspace: Nx

**Status:** Accepted (generated)

## Decision

`web/` is a pnpm workspace run by Nx. pnpm installs and links the packages (`pnpm-workspace.yaml`, `pnpm-lock.yaml`); Nx runs their tasks. Each frontend application or shared package is a workspace package, and its targets are its own `package.json` scripts: the workspace is package-based, with no Nx plugins and no `project.json` files, so what a package does is what its scripts say. The root's `build`, `lint` and `test` run `nx run-many -t <target>` across all of them, and `build` builds a package's workspace dependencies first (`"dependsOn": ["^build"]` in `nx.json`).

Nx caches `build`, `lint` and `test` locally, in `web/.nx/cache`. A task whose inputs (the package's files, its dependencies' and the lockfile) have not changed is replayed from the cache, with its output and the build's `dist/` and `storybook-static/`, instead of running again. A build is also keyed on every `VITE_*` and `REMOTE_*` environment variable, the values Vite and module federation bake into a bundle, so a build against another sign-in authority or remote URL runs again instead of replaying a bundle that points elsewhere. The cache never leaves the machine: `nx.json` sets `"neverConnectToCloud": true`, so Nx neither prompts for nor connects to Nx Cloud.

CI runs the same three on every pull request and keeps no Nx cache between runs, so every package is built, linted and tested from scratch on every run; a cached success can never stand in for a check.

`web/pnpm-workspace.yaml` sets `minimumReleaseAge: 1440`: pnpm installs no version published less than a day ago. A just-published release is often not yet served by the registry, nor are its new dependencies (`ERR_PNPM_NO_MATCHING_VERSION`, `ERR_PNPM_FETCH_404`), and a day lets a bad or compromised release be withdrawn before it reaches the workspace. CI fails when the setting is missing or below a day.

## Consequences

- Commit `web/pnpm-lock.yaml` once `pnpm install` has created it; CI then installs exactly what you tested.
- `web/.gitignore` ignores `.nx/` and the builds' own outputs (`dist/`, `*.tsbuildinfo`). Nx hashes every file of a package that is not ignored, from `web/` down, so a build output it could see would change the next build's inputs and no build would ever be read from the cache.
- A build that writes somewhere other than `dist/` or `storybook-static/` is still cached as a success, but its output is not restored from the cache; add the folder to the package's `nx.outputs` in its `package.json` when another package reads it.
- `pnpm nx reset` clears the local cache when it is in doubt.
- A remote cache (Nx Cloud or self-hosted) and `nx affected` in CI are not used; either would be a decision of its own.
- Dependabot updates the workspace's packages, Nx included, through its npm entry for `/web`, which also updates `pnpm-lock.yaml`. Its npm entry has `cooldown: { default-days: 1 }`, so Dependabot's version updates wait the same day `minimumReleaseAge` does and propose no release pnpm would hold back (#890). The cooldown does not apply to security updates: a security fix less than a day old can still be proposed, and pnpm refuses it until that version is listed under `minimumReleaseAgeExclude`.
- A committed lockfile still installs as is. `pnpm add`, or a pin of a release less than a day old, fails with `ERR_PNPM_NO_MATURE_MATCHING_VERSION` until the release is a day old. A security fix that cannot wait is taken by listing each package pnpm names under `minimumReleaseAgeExclude`, each as its exact version (a young release often brings young dependencies of the same version), with the reason in the pull request; the setting itself is never removed or lowered. CI fails on any entry that is not one exact version (`<package>@<exact version>`, scoped names included); `*`, a bare name or a range would turn the protection off.
- An install can fail for a few seconds when a package has just turned a day old but a dependency it pins was published seconds or minutes after it, as a monorepo's packages often are: `ERR_PNPM_NO_MATURE_MATCHING_VERSION` names the dependency, a little short of a day (#945; seen with `tldts` 7.6.5 and `tldts-core` 7.6.5, published 23 s apart). The failure clears by itself once the dependency is a day old too, a few seconds later, perhaps a little longer with pnpm's metadata cache. It is a known failure, not the project's: re-run the job. No retry is added to the install or the CI step, and `minimumReleaseAgeExclude` is not used for it.
