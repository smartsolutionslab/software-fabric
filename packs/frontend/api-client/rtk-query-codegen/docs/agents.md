## API client: RTK Query codegen

- Never write `fetch` to the backend; use the generated hooks from `@/api/generated` (`useGetBillingNotesQuery`, ...).
- After changing an endpoint: the integration tests rewrite `web/app/openapi.json`; commit it, run `pnpm codegen` in `web/app`, then adapt the screens. CI fails while the document is stale.
- Do not edit `src/api/generated.ts`; it is regenerated before every dev, build and test. Put shared request behaviour in `src/api/baseApi.ts`.
{{~ if project["backend.auth"] != "none" ~}}
- A 401 is the sign-in client's: when the host refuses a token that still looked valid, the base query (`withReauthorization` in `src/api/baseApi.ts`) has the sign-in client renew it, one renewal for every request refused at once and none when another request renewed the token meanwhile, and asks once more; when that fails it sends the user to sign in again. Never retry a 401, renew a token or send the user to sign in yourself.
{{~ end ~}}
