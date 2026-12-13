{{~ authorization = object.has_key(project, "backend.authorization") ? project["backend.authorization"] : [] ~}}
{{~ roles = authorization | array.contains "roles" ~}}
{{~ claims = authorization | array.contains "claims" ~}}
{{~ if project["frontend.framework"] == "vue" ~}}
# Browser sign-in: oidc-client-ts

**Status:** Accepted (generated)

## Decision

The browser signs in with the authorization-code flow and PKCE through `oidc-client-ts`'s `UserManager`, read through a small hand-written composable, `useAuth()` (`src/auth/useAuth.ts`). No Vue OIDC library: none is maintained, and the composable needs only the user, the sign-in state and the two redirects. The whole app sits behind `SignedIn.vue`: an anonymous visitor is sent to the identity provider. Every API call carries the user's access token, added in `src/api/baseApi.ts`.

The identity provider's address arrives as `VITE_OIDC_AUTHORITY` (the AppHost sets it); {{ browser_client_adr }}

{{~ if roles || claims ~}}
**Showing and hiding by {{ if roles && claims }}role and claim{{ else if roles }}role{{ else }}claim{{ end }}.** With `backend.authorization` {{ if roles && claims }}`[roles, claims]`{{ else if roles }}`[roles]`{{ else }}`[claims]`{{ end }}, `src/auth/` has the composable{{ if roles && claims }}s{{ end }} {{ if roles }}`useHasRole(role)`{{ end }}{{ if roles && claims }} and {{ end }}{{ if claims }}`useHasClaim(type, value?)`{{ end }}, {{ if roles && claims }}each{{ else }}a{{ end }} `ComputedRef<boolean>`, and the component `RequirePermission.vue` (`{{ if roles }}role{{ end }}{{ if roles && claims }}`, `{{ end }}{{ if claims }}claim`, `value{{ end }}`), which renders its default slot for a user who meets the requirement{{ if roles && claims }} (both, when `role` and `claim` are given together){{ end }} and its `#fallback` slot, nothing by default, for anyone else. They read the ID token's claims (`useAuth().user`'s `profile`): no request, no token parsing. {{ id_token_claims_adr roles claims }} They mirror React's hooks and component (decided by the repository owner, 2026-11-04); the Vue branch, with no catalog rule, was decided on the generator's issue #517 (2026-11-10).

Hiding is a convenience, never protection: the browser and its ID token are the user's to change, and the backend policy decides. A user who should not see a button gets a 403 from its endpoint whether or not the button is hidden. The ID token is read at sign-in, so a role or claim granted later shows once the user signs in again (or the token is renewed); the backend sees it on the next access token.

{{~ end ~}}
**A 401 to a token that still looked valid** (owner decision of 2026-12-13 on the generator's pull request #954). The pack fills the API client's slot `web.api-unauthorized` with `reauthorize` (`src/auth/reauthorize.ts`). Asked to renew, it calls the app's `UserManager`'s `signinSilent`, which uses the refresh token, once for every request the host refused at once; oidc-client-ts stores the new user and raises `userLoaded`, which the sign-in state follows and which re-arms the token's expiry, and the API client asks the request once more. When that fails, or the host refuses the new token too, `reauthorize` asks the sign-in state to sign the user in again, and it does as it does the first time: once however many requests ask, never while the user signs out, and a redirect that cannot start is shown as `Sign-in failed`. Without a sign-in state on the page nobody is sent away and the 401 is an error like any other. `createAuth` (`src/auth/useAuth.ts`) hands `reauthorize` both: the `UserManager` to renew through and its own `signinRedirect`.

## Gates

`src/auth/SignedIn.test.ts` checks, against a fake `UserManager`, that an anonymous visitor is sent to the identity provider, that the way back completes the sign-in and drops its parameters from the address, that a failed sign-in, a failed silent renewal and a redirect that cannot start are shown (a failed sign-in is not retried), that an expired access token sends the user back to the identity provider, that signing out starts no sign-in on its way out, and that a signed-in user sees who they are and the app. `e2e/sign-in.spec.ts` signs {{ local_user }} in through the running AppHost.{{ if roles || claims }} `src/auth/RequirePermission.test.ts` shows an element to {{ if roles }}`developer` and hides it from `visitor` (role `manager`){{ end }}{{ if roles && claims }}, {{ end }}{{ if claims }}shows it to `analyst` and hides it from `clerk` (`department=finance`){{ end }}{{ if roles && claims }}, and shows one requiring both only to `developer`, not to `clerk` (only the role) or `analyst` (only the claim){{ end }}, with `useAuth()` answering with the ID token claims of {{ local_users }}. It cannot see whether an endpoint behind a hidden element has a policy: that is the backend's gate.{{ end }}

`src/auth/reauthorize.test.ts` checks that the requests the host refused at once share one renewal, that a renewal that fails answers false, that a request no renewal cured asks the sign-in state, that nothing happens without a sign-in client, and that the app's `reauthorize` renews through the `UserManager`'s `signinSilent` and asks the sign-in state only while there is one. `src/auth/SignedIn.test.ts` checks that a renewed user keeps the user signed in, that however many requests ask one sign-in starts, that its redirect failing is shown, and that none starts while the user signs out. The API client's `src/api/unauthorized.test.ts` checks the request asked once more, the sign-in and the shared renewal through the API client itself.

## Consequences

- Tokens live in session storage: closing the tab signs the user out of the app, not out of the identity provider.
- Components read the user with `useAuth()`; nothing else talks to the identity provider.
{{~ else ~}}
# Browser sign-in: oidc-client-ts

**Status:** Accepted (generated)

## Decision

The browser signs in with the authorization-code flow and PKCE through `oidc-client-ts`, wrapped by `react-oidc-context`. The whole app sits behind `SignedIn`: an anonymous visitor is sent to the identity provider. Every API call carries the user's access token, added in `src/api/baseApi.ts`.

The identity provider's address arrives as `VITE_OIDC_AUTHORITY` (the AppHost sets it); {{ browser_client_adr }}

{{~ if roles || claims ~}}
**Showing and hiding by {{ if roles && claims }}role and claim{{ else if roles }}role{{ else }}claim{{ end }}.** With `backend.authorization` {{ if roles && claims }}`[roles, claims]`{{ else if roles }}`[roles]`{{ else }}`[claims]`{{ end }}, `src/auth/` has {{ if roles }}`useHasRole(role)`, {{ end }}{{ if claims }}`useHasClaim(type, value?)`, {{ end }}and `<RequirePermission{{ if roles }} role{{ end }}{{ if claims }} claim value{{ end }} fallback>`, which renders its children for a user who meets the requirement{{ if roles && claims }} (both, when `role` and `claim` are given together){{ end }} and the fallback, nothing by default, for anyone else. They read the ID token's claims (`useAuth().user.profile`) synchronously: no request, no token parsing. {{ id_token_claims_adr roles claims }} The source, the {{ role_kind }}s and the API were decided by the repository owner (2026-11-04).

Hiding is a convenience, never protection: the browser and its ID token are the user's to change, and the backend policy decides. A user who should not see a button gets a 403 from its endpoint whether or not the button is hidden. The ID token is read at sign-in, so a role or claim granted later shows once the user signs in again (or the token is renewed); the backend sees it on the next access token.

**A 401 to a token that still looked valid** (owner decision of 2026-12-13 on the generator's pull request #954). The pack fills the API client's slot `web.api-unauthorized` with `reauthorize` (`src/auth/reauthorize.ts`). Asked to renew, it calls the app's `UserManager`'s `signinSilent`, which uses the refresh token, once for every request the host refused at once; oidc-client-ts stores the new user and raises `userLoaded`, which the sign-in state follows and which re-arms the token's expiry, and the API client asks the request once more. When that fails, or the host refuses the new token too, `reauthorize` asks the sign-in state to sign the user in again, and it does as it does the first time: once however many requests ask, never while the user signs out, and a redirect that cannot start is shown as `Sign-in failed`. Without a sign-in state on the page nobody is sent away and the 401 is an error like any other. `src/providers/auth` makes the one `UserManager`, hands it to `AuthProvider` and to `reauthorize` to renew through, and `SignedIn` hands `reauthorize` its sign-in (react-oidc-context's `signinRedirect`, whose failure it shows) while it is on the page.

## Gates

`src/auth/RequirePermission.test.tsx` shows an element to {{ if roles }}`developer` and hides it from `visitor` (role `manager`){{ end }}{{ if roles && claims }}, {{ end }}{{ if claims }}shows it to `analyst` and hides it from `clerk` (`department=finance`){{ end }}{{ if roles && claims }}, and shows one requiring both only to `developer`, not to `clerk` (only the role) or `analyst` (only the claim){{ end }}, with `useAuth` mocked to the ID token claims of {{ local_users }}. It cannot see whether an endpoint behind a hidden element has a policy: that is the backend's gate.

{{~ end ~}}
`src/auth/reauthorize.test.ts` checks that the requests the host refused at once share one renewal, that a renewal that fails answers false, that a request no renewal cured asks the sign-in state, that nothing happens without a sign-in client, and that the app's `reauthorize` renews through the `UserManager`'s `signinSilent` and asks the sign-in state only while there is one. `src/auth/SignedIn.test.tsx` checks that however many requests ask one sign-in starts, that its redirect failing is shown, and that none starts while the user signs out. The API client's `src/api/unauthorized.test.ts` checks the request asked once more, the sign-in and the shared renewal through the API client itself.

## Consequences

- Tokens live in session storage: closing the tab signs the user out of the app, not out of the identity provider.
- Components read the user with `useAuth()`; nothing else talks to the identity provider.
{{~ end ~}}
