## Frontend workspace: Turborepo

- Work in `web/`: `pnpm install`, then `pnpm build`, `pnpm lint`, `pnpm test`; each runs `turbo run <task>` over every package, dependencies' builds first. For one package: `pnpm turbo run <task> --filter <package>`, or the script inside the package.
- A package's tasks are its `package.json` scripts. Keep the one root `turbo.json`: no per-package `turbo.json`, no remote cache; `remoteCache.enabled` stays `false`.
- `transit` keys `lint` and `test` on the package's workspace dependencies; keep it, and give a new cached task that reads its dependencies `"dependsOn": ["transit"]`.
- A task sees only the environment variables `turbo.json` names. A build reads `VITE_*` and `REMOTE_*`; a new variable a task needs goes into its `env` there.
- Unchanged tasks are read from the local cache in `web/.turbo/`; never commit it. `pnpm build --force` runs everything again.
- Turborepo's telemetry stays at its default; to opt out, `turbo telemetry disable`, `TURBO_TELEMETRY_DISABLED=1` or `DO_NOT_TRACK=1`. Do not change it in the project or in CI.
- Add a dependency with `pnpm add <name> --filter <package>`; never edit versions by hand without installing.
- Commit `pnpm-lock.yaml`.
- `web/pnpm-workspace.yaml` sets `minimumReleaseAge: 1440`, so pnpm installs no release less than a day old. Never remove or lower it. To take a security fix sooner, add each package pnpm names in `ERR_PNPM_NO_MATURE_MATCHING_VERSION` to `minimumReleaseAgeExclude`, each as its exact version (`- "<package>@<version>"`, quoted): a young release often comes with young dependencies, such as platform packages of the same version. Give the reason in the pull request (the advisory), and remove the entries once the versions are a day old. CI fails on any `minimumReleaseAgeExclude` entry that is not `<package>@<exact version>`: never `*`, a bare name or a range. Pin exact versions only once they are a day old.
- The npm entry of `.github/dependabot.yml` waits a day (`cooldown: { default-days: 1 }`), matching `minimumReleaseAge`. Never remove or shorten it while `minimumReleaseAge` stays.
