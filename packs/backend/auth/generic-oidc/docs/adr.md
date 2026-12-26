# Authentication: a generic OpenID Connect provider

**Status:** Accepted (generated)

## Decision

The application accepts the access tokens of any OpenID Connect provider: Auth0, Okta, Zitadel, Authentik, a company's own, or Keycloak. The host validates JWT bearer tokens with ASP.NET Core's own JwtBearer handler against the provider's discovery document at `Authentication:Authority`, for the audience `Authentication:Audience`. Every module's routes require an authenticated user by default.

**The application reads standard claims only, under the names the provider gives them.** The JwtBearer handler renames nothing (`MapInboundClaims = false`). What the application reads, and so what the provider must put into the access token:

| Claim | Read by | Holds |
|---|---|---|
| `sub` | `SubjectClaims.SubjectId()`, so whatever records who owns or did something | the user's stable identifier at the provider, any string |
| `iss` | `SubjectClaims.SubjectId()`, for a `sub` that is no Guid | the provider's issuer URL, which a JWT access token carries and the handler already validates |
| `idtyp` | `SubjectClaims.IsApplication()` | `app` in every token a client gets for itself (the client-credentials grant), and in no user's |
| `preferred_username` | `GET /me` | the user's name |
{{~ if project["backend.authorization"] | array.contains "roles" ~}}
| `roles` | `OidcRoleClaims`, which copies them into `ClaimTypes.Role` for the modules' policies; the browser reads them from the ID token | the user's roles, a string array (also in the ID token) |
{{~ end ~}}
{{~ if project["backend.tenancy"] != "none" ~}}
| `tenant` | the tenancy's `HttpTenantContext` | the user's one tenant; a token naming none or several has no tenant |
{{~ end ~}}
{{~ if project["backend.authorization"] | array.contains "claims" ~}}
| `department` | the modules' claim policies | the sample claim (also in the ID token) |
{{~ end ~}}

**An application's own token is no person.** A client that signs in as itself (the client-credentials grant) gets an access token whose subject (`sub`) is a Guid too, so nothing in the id says that nobody stands behind it. `user.IsApplication()` (`src/BuildingBlocks/Identity/SubjectClaims.cs`) tells: the provider marks it with `idtyp` `app` (the table above), or its subject is the client itself (`sub` equals `client_id`, as RFC 9068, section 2.2 has it). `SubjectId()` answers null for it, so every module route refuses it with 403 and the code `<module>.identity-incomplete`, and an agent's tool refuses it as the endpoint does. An endpoint meant for applications says so where it is mapped, `.AllowApplications()`; it still requires the default policy and its own, and it has no caller to act for. The host's own routes (`/me`, an MCP, gRPC or AG-UI endpoint) are no module's: they require a signed-in caller, and an application's token reaches them.{{ if project["frontend.realtime"] == "signalr" || project["frontend.realtime"] == "sse" }} The browsers' realtime stream is the exception: it requires a person, as a module's route does.{{ end }} The limit: OpenID Connect has no standard mark, so a provider that does neither has its applications taken for people. Setting `idtyp` on every client that signs in as itself is part of the contract; the local realm does it for its own (a hardcoded claim). Give client credentials a client of its own: a fixed `idtyp` `app` on a client that also signs people in has those people refused.

The audience is the API's identifier at the provider (`<name>-api` locally); the browser signs in with the public PKCE client `<name>-web`.

**Locally, the provider is Keycloak acting as a plain OpenID Connect provider.** The AppHost runs it as a plain container named `identity` (`quay.io/keycloak/keycloak`, `start-dev --import-realm`) and imports `src/AppHost/realms/realm.json`: a realm named after the project, the two clients, and protocol mappers that put the claims above at the top level of the token. The AppHost is the only place that knows it is Keycloak; the host and the browser receive its authority and nothing else. In development it serves plain HTTP on port 8080, so the host does not require HTTPS metadata there.

**The container is declared by hand, not through Aspire's Keycloak hosting integration**, as in the keycloak pack: that integration has no stable release yet, every use of it reports diagnostics the AppHost would have to silence, and the project silences no rule. The container declares its administrator (`admin`, with a password Aspire generates once and keeps in the AppHost's user secrets as the parameter `identity-password`), a readiness check on Keycloak's management port (`/health/ready`), the realm directory mounted read-only at `/opt/keycloak/data/import`, and a data volume.

**Test users are part of the provider's contract.** The local provider has the users the tests sign in as, passwords equal to their names: `developer`{{ if project["backend.tenancy"] != "none" }} and `developer-b` (tenants `tenant-a` and `tenant-b`){{ end }}, and, where roles, claims or dashboards need them, `visitor`, `clerk` and `analyst`. The integration tests sign them in with the resource owner password grant at the token endpoint the provider's discovery document names. With `backend.test.integration` `testcontainers`, the fixture starts the same Keycloak and realm in a container of its own and gives the in-process host its authority and audience.

**The person a token names is a Guid, whatever the provider's subject looks like.** Modules record people as Guids, but a provider's `sub` is only a string that is stable and unique within that provider: Auth0 issues `auth0|5f7c...`, Google a number. `user.SubjectId()` (`src/BuildingBlocks/Identity/SubjectClaims.cs`) therefore answers:

- a `sub` that is a Guid other than the empty one: that Guid, as it is;
- any other non-blank `sub`: the name-based UUID of `{iss}#{sub}`, computed as RFC 9562, appendix B.2 does (SHA-256 of the URL namespace and the name, first 128 bits, version 8); every token with that issuer and subject derives the same Guid, so nothing is stored;
- no subject, the empty Guid, or a subject that is no Guid in a token without `iss`: null, which every module's group refuses with 403 `<module>.identity-incomplete`.

*Why the issuer is part of the name:* a subject is unique only within its issuer, so two providers may issue the same `sub` for two people. With the issuer in the name they name two Guids. The name is the issuer's URL with the subject as its fragment; an OIDC issuer has no fragment, so no pair of issuer and subject spells the same name as another.

*Why a Guid subject is kept rather than derived:* a provider that issues Guids as subjects (Keycloak does) already gives a globally unique id, and keeping it means the application's person is the provider's own user id: it can be looked up in the provider's console, it matches what the other identity packs answer for the same user, and it does not change when the issuer's URL does (a new host name, a realm renamed, a move from `http` to `https`). Collisions do not follow from keeping it: a random Guid issued by one provider is in practice not issued by another, the host accepts one issuer at a time (`Authentication:Authority`), and a derived id carries version 8 in its version bits where a provider's Guid subject is a random (version 4) one, so a derived id and a kept one do not meet.

*What a change of provider means:* a person is bound to their provider's subject. Moving users to another provider (or another issuer URL for providers whose subjects are not Guids) gives every one of them a new Guid, as it would give them a new `sub`; the records they own must be migrated by a mapping the migration builds once, from the old ids to the new. The application keeps no such mapping, by decision: a stored mapping would be a second user directory to keep in step with the provider.

*Why version 8 with SHA-256, not version 5:* version 5 hashes with SHA-1, which the generated build refuses (CA5350, an error in Release), and the project silences no rule. RFC 9562 gives SHA-256 in a version 8 UUID for exactly this.

**Every endpoint declares its authorization.** As with every identity provider, an endpoint requires authorization (`RequireAuthorization()` or a policy, inherited from its group or its own) or is anonymous through an explicit `.AllowAnonymous()` where it is mapped; `EveryEndpointDeclaresItsAuthorization` starts the host in Development and in Production and fails for every endpoint with neither.

**The application stays provider-neutral.** `ProviderNeutralHost` parses every source under `src/` but the AppHost and fails, naming file and line, for code that names Keycloak or a claim or path only Keycloak issues or serves (`realm_access`, `resource_access`, `/realms/`). Comments are prose and are not checked.

## Consequences

- Production sets `Authentication:Authority` and `Authentication:Audience` to the real provider, registers the API and the web client there, and configures it to issue the claims above. A provider that names a claim differently maps it on its side (a claim mapper, a custom claim, an action), not in the application.
{{~ if project["frontend.auth-client"] == "oidc-client-ts" ~}}
- The web client's ID and the scope the browser asks for are the provider's too: the web app's build environment sets `VITE_OIDC_CLIENT_ID` and `VITE_OIDC_SCOPE` (`web/app/src/auth/oidcConfig.ts`) beside `VITE_OIDC_AUTHORITY`. Unset, they are the local client `<name>-web` and `openid`.
{{~ end ~}}
- `ProviderNeutralHost` checks names, not behaviour: code that reads a provider's quirk under a neutral name is review's to catch.
- Nothing provider-specific is generated for email, account management or user administration: those are the provider's own consoles. The local Keycloak sends no email.
- A token that lives briefly cannot be asked of a provider in a standard way; the tests that need one ask the local Keycloak's admin API, in the tests only.
- The architecture tests reference the host project, so they build and start it. With the host referenced, a bare `Host` in the architecture tests names the project's `<Name>.Host` namespace; write `Microsoft.Extensions.Hosting.Host` there.
