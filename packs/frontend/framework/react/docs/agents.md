## Frontend framework: React

- Components are function components in `.tsx`; one component per file, named like the file.
- Import from `@/…` (= `web/app/src`), never with long relative paths.
- Tests sit next to the code (`Thing.test.tsx`), use Testing Library queries by role and label, and import `test`/`expect` from `vitest`.
- A test waits for a condition, never a count: `await screen.findBy…(...)` or `await waitFor(() => expect(...))`. No loop of `await new Promise(...)`, no sleep or empty `act` right before `expect`; lint fails on both. Driving fake timers (`vi.advanceTimersByTimeAsync`) is fine.
- Call the backend through `/api/...`; the dev server forwards it to the host. Never hard-code the host's port.
- End-to-end tests go in `e2e/` (Playwright); run them with the AppHost up: `pnpm e2e`.
- Tag every end-to-end test with each module it exercises, by its route name, or with `@app` when it exercises the shell, the sign-in or a journey across modules: `test('…', { tag: '@order-management' }, async ({ page }) => { … })`, or `{ tag: ['@billing', '@order-management'] }`. CI runs a changed module's tests by their tags, and `src/e2e.test.ts` fails a test without a tag or with one that is no module.
- No `any`, no non-null assertions (`!`); lint fails on both.
- An `if` condition is very short, with at most one `&&` or `||`, or has a name that says what holds: not `if (draft && !draft.isSaved && draft.lines.length > 0) {` but `if (canBeSaved(draft)) {`. A `const` beside it does when one place asks (`const isShortcut = event.key === 'k' && (event.metaKey || event.ctrlKey);`). Name what holds, not how you found out, and not as a negation. Lint (`conditions/short-or-named`) names the ones that are neither; `??` does not count, and a `while`, a `?:` and a `&&` chain in JSX are not checked. It warns until fabric 0.18.0, then it fails.
- TypeScript 7 checks the types: `pnpm build` runs it, and `pnpm exec tsc -b` in a package runs it alone. The package `@typescript/native` is TypeScript 7 and gives `tsc`; `typescript` is TypeScript 6, for the tools that need its API. Never import from `typescript` expecting 7, never call `typescript/bin/tsc`, and change neither version.
- A `.d.ts` file you write is type-checked by `pnpm build` (`check-declarations.mjs`), although `skipLibCheck` is on; fix its errors, never exclude it.
- Run `pnpm format` in `web/app` before committing; CI runs `pnpm format:check` and fails on any file Prettier would change. Do not add formatting rules to ESLint.
- A file a tool writes (not people) goes in `.prettierignore`, never a hand-formatted copy.
