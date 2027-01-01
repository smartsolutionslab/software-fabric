# Frontend framework: Vue with Vite and TypeScript

**Status:** Accepted (generated)

## Decision

Vue 3 with single-file components and the Composition API (`<script setup lang="ts">`), built with Vite and type-checked with TypeScript 7 in strict mode, linted with eslint-plugin-vue's essential rules and typescript-eslint's strict ones (`@vue/eslint-config-typescript`), formatted with Prettier, tested with Vitest and Testing Library (`@testing-library/vue`). `@/` resolves to `web/app/src`. Aspire runs the app in development (`AddViteApp`) alongside the backend.

TypeScript 7 checks the types, and TypeScript 6 stays beside it for the tools that need its API, which 7.1 does not offer in the old form. Two packages, by the names typescript-eslint looks for:

- `@typescript/native` (`npm:typescript@7.1.2`) is TypeScript 7. It gives the package's `tsc`, which the build and `check-declarations.mjs` run.
- `typescript` (`npm:@typescript/typescript6@6.0.2`) is TypeScript 6. Tools and scripts that `import` from `typescript` get it; it offers `tsc6`, not `tsc`, and no `typescript/bin/tsc`.

TypeScript 7 reads `.vue` files through a content mapper: `tsconfig.json` names `@vue/content-mapper` under `contentMappers`, and `tsc` starts it, which it does only when told to with `--runExternalCode`. That flag runs code from the project's packages during a type check, as whoever runs the check:

- It starts the content mappers the project's own `tsconfig.json` names, and nothing else. That is one: `node start.js` of `@vue/content-mapper`, pinned to an exact version, with its dependencies as the lockfile fixes them. It reads the project's sources, starts a TypeScript 7 process for their types and, in a large app, more copies of itself.
- A mapper's options could name plugins, which it would load too. The project gives it no options, and a `tsconfig.json` extends no other that could name a mapper.
- It is the trust the build already gives its packages: Vite and its plugins run code of theirs in the same build. A type check of a branch nobody has reviewed runs what that branch's `tsconfig.json` names, so treat it as you would running its build.
- Without the flag, without the package, or when the mapper fails, the check fails; it never passes over the `.vue` files.

**The control.** `@vue/content-mapper` 4 is an alpha. Until it is stable, CI also checks the app and every remote with `vue-tsc`, on TypeScript 6 (`pnpm --recursive run typecheck:vue-tsc`, a step of `ci.yml`), and fails on whatever it finds. It is not part of `pnpm build`, and pnpm runs it itself, so no workspace tool's cache answers for it. It checks what the build's first check does, not hand-written declaration files, which `check-declarations.mjs` checks. The step, the scripts and `vue-tsc` go once `@vue/content-mapper` 4 is stable (smartsolutionslab/software-fabric#597).

`.github/dependabot.yml` holds back both TypeScript packages at a minor or major release, as typescript-eslint takes TypeScript 7 below 7.2 only, every release of `@vue/content-mapper`, as each may change what the build finds, and a major one of `vue-tsc` (smartsolutionslab/software-fabric#597).

Every library is installed in `src/main.ts` by a provider, `(app, root) => Component`: it installs itself into the app (`app.use(router)`) and returns the root component, as it came or wrapped (a sign-in gate around everything). Providers are listed outermost first and applied from the innermost; the root renders at mount, once all of them have run.

Tests wait for a condition, never for a count. A fixed number of timer yields, or a settle right before an assertion, passes on the author's machine and fails on a loaded CI runner. A test waits with `findBy*` or `waitFor`, which poll the condition against a deadline. Driving fake timers forward (`vi.advanceTimersByTimeAsync`) is not waiting and stays allowed.

Playwright runs end-to-end tests in `web/app/e2e` against the running application (`pnpm e2e` after starting the AppHost). In development the Vite server answers on http://localhost:5173 and forwards `/api/*` to the host, so the browser talks to one origin. Every start of the Vite server pre-bundles the app's dependencies afresh (`optimizeDeps.force`), from a scan of everything the app imports, so no page load finds one the pre-bundle lacks: Vite would otherwise reuse its cache while the lockfile and its config are unchanged, bundle a newly imported dependency only once a page asks for it, and reload that page, whose requests for the earlier bundles answer 504. The scan costs well under a second per start.

## Consequences

- Type errors fail the build (`tsc -b --runExternalCode` runs before `vite build`, `.vue` files included), lint errors fail CI.
- Templates are checked strictly: a component the template does not import, an attribute or listener a component neither declares nor passes on, and a `v-model` whose component may write back what its variable does not take, are type errors, where `vue-tsc` lets them pass. A component installed globally, a directive and a custom element are declared once in Vue's `GlobalComponents` or `GlobalDirectives`.
- `skipLibCheck` skips every declaration file, so after `tsc -b` the build runs `check-declarations.mjs`: `tsc` checks the app again with `skipLibCheck` off, so a declaration file it includes or imports is checked, and only errors outside `node_modules` fail the build; a check that does not finish fails it too. A micro-frontend's remote runs its own copy in its own build, as a workspace's cache keys each build on its own package. Declaration files under `node_modules` stay skipped; their errors are not ours to fix.
- eslint-plugin-vue's `recommended` and `strongly-recommended` sets are left out: beyond `essential` they are mostly layout rules (attributes per line, indentation) that Prettier owns and would contradict.
- Components are named in more than one word (`vue/multi-word-component-names`): a module's page is `BillingPage.vue`; the start page keeps its file name `Home.vue` and is named `HomePage` with `defineOptions`.
- CI's `e2e` job keeps Chromium and the `.deb` files of its system libraries in the Actions cache, since a download that stalls costs the run minutes. The key names the runner's image and the version of `@playwright/test` pnpm installed, so a new one of either starts a new entry by itself; no version is written in the workflow. On a hit apt still fetches its package lists, and any package Ubuntu has updated since the entry was made. GitHub scopes a cache by ref: a pull request reads `main`'s entries, and what its own run writes is read only by that pull request's runs, never by `main`'s.
- Formatting is Prettier's alone (`.prettierrc.json`: single quotes, trailing commas, 2 spaces, 120 columns); CI runs `pnpm format:check` and fails on any file Prettier would change. The ESLint rules are correctness rules only; files a tool writes are listed in `.prettierignore`.
- In `*.test.ts`, ESLint (`no-restricted-syntax`) fails on a loop that awaits a `new Promise(...)` and on a settle (an awaited `new Promise(...)` or a helper named `settle`, `sleep`, `delay`, `wait`, `pause`, `tick`, `nextTick`, `flushPromises` or `setTimeout`) immediately before a statement calling `expect`. The rule is necessary, not sufficient: a settle inside a wrapper, two statements before the assertion, or in a `while` loop is for review. Never delete or narrow the rule; where a counted loop is genuinely the need, disable it for that line with the reason.
- Vitest runs without globals, so the test setup registers Testing Library's `cleanup` after each test itself.
