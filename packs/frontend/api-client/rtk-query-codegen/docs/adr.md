# API client: generated RTK Query endpoints

**Status:** Accepted (generated)

## Decision

The frontend's API client is generated from the backend's OpenAPI document by `@rtk-query/codegen-openapi`. The document is checked in as `web/app/openapi.json`; `pnpm codegen` turns it into `src/api/generated.ts` and runs before every `dev`, `build` and `test`; the generated file is not checked in. The generated endpoints are injected into `src/api/baseApi.ts`, which owns the base URL (`/api`) and the credentials.

The document is checked in rather than produced while building: the host only starts with its database, broker and identity provider, so it cannot describe itself during a plain build. Instead the integration tests, which run the whole application, compare the checked-in copy with what the host serves. A stale copy fails the test, which also rewrites the file so the fix is one commit away.

**A 401 to a token that still looked valid** (owner decision of 2026-12-13 on the generator's pull request #954). {{ if project["backend.auth"] != "none" }}The sign-in client fills the slot `web.api-unauthorized`, so the base query (`withReauthorization` around `fetchBaseQuery`) hands it the 401: it renews the access token, one renewal for every request the host refused at once, and the request is asked once more with the new token; when renewing fails or the host refuses the new token too, the sign-in client sends the user to sign in again. It is a 401 whatever its body is: a gateway's page, which `fetchBaseQuery` cannot parse and reports as `PARSING_ERROR`, is read by its `originalStatus` (`src/api/httpStatus.ts`, #1065){{ if object.has_key(project, "backend.authorization") && array.size(project["backend.authorization"]) > 0 }}, as a 403 to a module's permission probe is{{ end }}. A 401 that arrives after another request renewed the token renews nothing: the client compares the `Authorization` header the request was sent with to the one it would send now, and asks once more with the current token (#1047). A request is sent at most twice, so when the host refuses that token too the user signs in again, although a renewal might have cured it: an accepted trade-off, since that takes a second token refused while one request is under way.{{ else }}Without browser sign-in nothing fills the slot `web.api-unauthorized`: a 401 is an error like any other.{{ end }}

## Consequences

- Changing an endpoint means: run the integration tests (or fetch `/openapi/v1.json` from the running host), commit the rewritten `openapi.json`, run `pnpm codegen`, adapt the frontend.
- Hand-written `fetch` calls to the API are not used; the types would drift.
- The host serves OpenAPI 3.1.2. `@rtk-query/codegen-openapi` 2.2.0 asks for `@apidevtools/swagger-parser` 10, which refuses that version, so the workspace root's `package.json` overrides it to 13.1.0 (`pnpm.overrides`); 12.1.0 was the first to read it. Remove the override once a codegen release depends on a parser that reads the host's version: 2.2.0, still the newest, does not.
