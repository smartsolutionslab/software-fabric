# Frontend framework: React with Vite and TypeScript

**Status:** Accepted (generated)

## Decision

React 19, built with Vite and TypeScript in strict mode, linted with typescript-eslint's strict rules, formatted with Prettier, tested with Vitest and Testing Library. `@/` resolves to `web/app/src`. Aspire runs the app in development (`AddViteApp`) alongside the backend.

TypeScript 7 checks the types, and TypeScript 6 stays beside it for the tools that need its API, which 7.1 does not offer in the old form. Two packages, by the names typescript-eslint looks for:

- `@typescript/native` (`npm:typescript@7.1.2`) is TypeScript 7. It gives the package's `tsc`, which the build and `check-declarations.mjs` run.
- `typescript` (`npm:@typescript/typescript6@6.0.2`) is TypeScript 6. Tools and scripts that `import` from `typescript` get it; it offers `tsc6`, not `tsc`, and no `typescript/bin/tsc`.

`.github/dependabot.yml` holds both back at a minor or major release: typescript-eslint takes TypeScript 7 below 7.2 only, and the release that takes 7.2 moves both together (smartsolutionslab/software-fabric#597).

Tests wait for a condition, never for a count. A fixed number of timer yields, or a settle right before an assertion, passes on the author's machine (the fastest the test will ever run on) and fails on a loaded CI runner. A test waits with `findBy*` or `waitFor`, which poll the condition against a deadline: the deadline bounds failure, not the wait. Driving fake timers forward (`vi.advanceTimersByTimeAsync`) is not waiting and stays allowed.

Playwright runs end-to-end tests in `web/app/e2e` against the running application (`pnpm e2e` after starting the AppHost). In development the Vite server answers on http://localhost:5173 and forwards `/api/*` to the host, so the browser talks to one origin. Every start of the Vite server pre-bundles the app's dependencies afresh (`optimizeDeps.force`), from a scan of everything the app imports, so no page load finds one the pre-bundle lacks: Vite would otherwise reuse its cache while the lockfile and its config are unchanged, bundle a newly imported dependency only once a page asks for it, and reload that page, whose requests for the earlier bundles answer 504. The scan costs well under a second per start.

## Consequences

- Type errors fail the build (`tsc -b`, TypeScript 7, runs before `vite build`), lint errors fail CI.
- `skipLibCheck` skips every declaration file, so after `tsc -b` the build runs `check-declarations.mjs`: `tsc` checks the app again with `skipLibCheck` off, so a declaration file it includes or imports is checked, and only errors outside `node_modules` fail the build; a check that does not finish fails it too. A micro-frontend's remote runs its own copy in its own build, as a workspace's cache keys each build on its own package. Declaration files under `node_modules` stay skipped; their errors are not ours to fix.
- CI's `e2e` job keeps Chromium and the `.deb` files of its system libraries in the Actions cache, since a download that stalls costs the run minutes. The key names the runner's image and the version of `@playwright/test` pnpm installed, so a new one of either starts a new entry by itself; no version is written in the workflow. On a hit apt still fetches its package lists, and any package Ubuntu has updated since the entry was made. GitHub scopes a cache by ref: a pull request reads `main`'s entries, and what its own run writes is read only by that pull request's runs, never by `main`'s.
- Formatting is Prettier's alone (`.prettierrc.json`: single quotes, trailing commas, 2 spaces, 120 columns); CI runs `pnpm format:check` and fails on any file Prettier would change. The ESLint rules are correctness rules only, so the two never disagree; files a tool writes (the generated client, `openapi.json`) are listed in `.prettierignore`.
- In `*.test.ts(x)`, ESLint (`no-restricted-syntax`) fails on two shapes: a `for`, `for...of` or `for...in` loop that awaits a `new Promise(...)`, whatever its bound; and, immediately before a statement calling `expect`, an awaited `new Promise(...)`, an awaited call to a helper named `settle`, `sleep`, `delay`, `wait`, `pause`, `tick`, `nextTick`, `flushPromises` or `setTimeout`, or an empty `await act(async () => {})`.
- That rule is necessary, not sufficient. It cannot see:
  - a settle inside a wrapper (`await goLive()` where `goLive` sleeps), or a helper under any name outside the list above: the list is closed, a reserved-name guard, not a bound;
  - a settle two or more statements before the assertion it guards;
  - a `while` or `for (;;)` loop of timer yields, which has the shape of a genuine poll;
  - a poll whose condition is already true on entry, so it never waits: a settle that cannot fail, in the sanctioned idiom's clothes;
  - anything under `e2e/`: Playwright's `*.spec.ts` are outside the rule and wait with Playwright's own retrying assertions.

  Reviewers keep those. The loop selector cannot tell a timer promise from an event promise (`img.onload = resolve`), or driving fakes from synchronising an assertion, and a settle before `await waitFor(() => expect(...))` is flagged too (the settle adds nothing the poll does not; delete it); where a counted loop is genuinely the need, disable the rule for that line with the reason in the comment. Never delete or narrow the rule instead: a false positive costs one comment, a false negative a red CI nobody can reproduce.
