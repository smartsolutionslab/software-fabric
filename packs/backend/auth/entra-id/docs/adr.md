{{~
  # Staff sign in from a staff directory, AzureAd:StaffDirectories, whose users belong to no tenant (#614), where the
  # tenant-column pack lets staff read across tenants. cross_tenant_reads is that pack's; no other tenancy defines it.
  staff_directories = false
  if project["backend.tenancy"] == "column"
    staff_directories = cross_tenant_reads
  end
~}}
# Authentication: Microsoft Entra ID

**Status:** Accepted (generated)

## Decision

The application accepts Microsoft Entra ID access tokens (v2.0). The host validates JWT bearer tokens with ASP.NET Core's own JwtBearer handler, not Microsoft.Identity.Web, against the signing keys Entra ID publishes for every directory (`AzureAd:Instance`, `https://login.microsoftonline.com` in production), for the audience `AzureAd:Audience`: the API's application ID URI, `api://<name>-api`. Every module's routes require an authenticated user by default.

**One Entra ID directory per tenant, and only the listed ones.** `AzureAd:Tenants:<tenant> = <directory id>` lists the directories whose users may sign in{{ if project["backend.tenancy"] != "none" }}, each one tenant's{{ end }}. The host accepts a token only when its issuer is one of them (`<instance>/<directory id>/v2.0`): a token of any other directory, a valid Entra ID token included, is refused as having an unknown issuer and never reaches a module.
{{~ if staff_directories ~}}

**Staff sign in from a staff directory, which is no tenant's** (#614). Staff who read across tenants (`AcrossTenants()`), write the records shared by all tenants and write for a named tenant hold the app role `{{ cross_tenant_role }}` (`CrossTenantRole.Name`) and belong to no tenant, as Keycloak's and generic OIDC's staff belong to no tenant group. With Entra ID every listed tenant directory is a tenant, so staff sign in from a directory of their own, the operator's: `AzureAd:StaffDirectories:<name> = <directory id>` lists them, and the host accepts their tokens beside the tenants'. A staff directory's user maps to no tenant, so outside the endpoints that opt in they see nothing and save nothing. A directory is a tenant's or staff's, never both: the host refuses to start with one listed in both. Every directory assigns the application's app roles to its own users, so a tenant's administrator could assign `{{ cross_tenant_role }}` to a tenant's user; `EntraRoleClaims` therefore copies `{{ cross_tenant_role }}` into `ClaimTypes.Role` only from a token of a staff directory, and a tenant's user holding it is refused like any other (403). This is the closest equivalent of the other identity providers' staff user in no tenant; the alternative, staff as a tenant of their own, would let staff save rows into that tenant outside `AcrossTenants()`. Locally, the stand-in's user `{{ cross_tenant_role }}` belongs to the directory `staff` (`00000000-0000-0000-0000-0000000000ff`), which the AppHost gives the host as its staff directory. Production lists the operator's directory there, and assigns the app role `{{ cross_tenant_role }}` to staff in it.
{{~ end ~}}

**The application reads Entra ID's claims under the names Entra ID gives them.** The JwtBearer handler renames nothing (`MapInboundClaims = false`). What the application reads, and so what the app registration must put into the access token:

| Claim | Read by | Holds |
|---|---|---|
| `oid` / `sub` | whatever records who owns or did something | the user's stable identifier |
| `scp`, `idtyp` (optional) | `SubjectClaims.IsApplication()` | whether a user's or an application's own token: `scp` is in every user's; `idtyp` says `app` in an application's |
| `preferred_username` | `GET /me` | the user's name |
| `tid` | the issuer check{{ if project["backend.tenancy"] != "none" }}; the tenancy's `HttpTenantContext`, which maps it to the tenant through `AzureAd:Tenants`{{ end }} | the directory that issued the token |
{{~ if project["backend.authorization"] | array.contains "roles" ~}}
| `roles` | `EntraRoleClaims`, which copies them into `ClaimTypes.Role` for the modules' policies; the browser reads them from the ID token | the app roles assigned to the user, a string array (also in the ID token) |
{{~ end ~}}
{{~ if project["backend.authorization"] | array.contains "claims" ~}}
| `department` | the modules' claim policies | the sample claim, an optional claim or a claims-mapping policy in Entra ID (also in the ID token) |
{{~ end ~}}

**An application's own token is no person.** A client that signs in as itself (the client-credentials grant) gets an access token whose object id (`oid`, the service principal's) is a Guid too, so nothing in the id says that nobody stands behind it. `user.IsApplication()` (`src/BuildingBlocks/Identity/SubjectClaims.cs`) tells: the optional claim `idtyp` decides when the token has it (`app` is an application, anything else a person); without it, a token without a scope (`scp`) is an application's, since Entra ID puts `scp` into every user's access token and into no application's. `SubjectId()` answers null for it, so every module route refuses it with 403 and the code `<module>.identity-incomplete`, and an agent's tool refuses it as the endpoint does. An endpoint meant for applications says so where it is mapped, `.AllowApplications()`; it still requires the default policy and its own, and it has no caller to act for. So this errs towards refusing: a user's token without a scope, which Entra ID does not issue for an API, would be refused. The stand-in issues `scp` with users' access tokens and `idtyp` with an application's.

The browser signs in with the public PKCE client `<name>-web` at `<instance>/organizations/v2.0`, so a user of any listed directory can.

**Locally, a stand-in plays Entra ID.** `src/IdentityStandIn` is a small ASP.NET project that serves Entra ID's v2.0 endpoints under Entra ID's paths: the discovery documents, the signing keys, the token endpoint (the authorization code with PKCE, and the resource owner password grant for the tests) and a sign-in form. It issues tokens shaped like Entra ID's, from two directories with fixed IDs (`00000000-0000-0000-0000-00000000000a` for `tenant-a`, `…0b` for `tenant-b`){{ if staff_directories }} and a staff directory (`…ff`){{ end }}, signed with a key it makes when it starts. The AppHost runs it as the resource `identity`, in Development only (it refuses to start in any other environment), and passes the host its address as `AzureAd:Instance`, the audience and the two directories{{ if staff_directories }} and the staff directory{{ end }} (`src/AppHost/Wiring/StandInWiring.cs`). It is never deployed: only an AppHost that runs adds it, so a published AppHost has neither the stand-in nor any of its settings, and the deployment configures `AzureAd` itself and no real Entra ID tenant is needed to develop or test.

{{~ if project["frontend.auth-client"] == "msal" ~}}
**With MSAL the stand-in also serves https.** msal-common accepts an https authority only, so the stand-in serves `https://localhost:8443` with the ASP.NET Core development certificate beside `http://localhost:8080`, and the AppHost gives the browser the https address as `VITE_OIDC_AUTHORITY` (owner decision on #266). The host still reads the stand-in's keys over http (`AzureAd:Instance`), and the integration tests sign in over http; a token names its issuer at the address it was issued at, so the AppHost also gives the host the https address as `AzureAd:BrowserInstance`, whose issuers it accepts too. `BrowserIssuerTests` checks that a token issued at the https address is accepted. Production leaves `AzureAd:BrowserInstance` unset: the browser and the host both use Entra ID's own instance. **Locally, trust the development certificate once with `dotnet dev-certs https --trust`**; without a development certificate at all (`dotnet dev-certs https` makes one, as the SDK's first run does) the stand-in does not start.

{{~ end ~}}
**Only the AppHost knows the stand-in.** `OnlyTheAppHostRunsTheStandIn` fails, naming the file, for any project but the AppHost that references `src/IdentityStandIn`, and, naming file and line, for a source under `src/` but the AppHost's and the stand-in's that names it or Keycloak (`IdentityStandIn`, `keycloak`, `realm_access`, `resource_access`, `/realms/`). Comments are prose and are not checked.

**Test users are part of the provider's contract.** The stand-in has the users the tests sign in as, passwords equal to their names (`src/IdentityStandIn/appsettings.json`): `developer`{{ if project["backend.tenancy"] != "none" }} and `developer-b` (directories of `tenant-a` and `tenant-b`){{ end }}, and, where roles, claims or dashboards need them, `visitor`, `clerk` and `analyst`{{ if staff_directories }}, and `{{ cross_tenant_role }}` in the staff directory{{ end }}. `outsider` belongs to {{ if staff_directories }}another{{ else }}a third{{ end }} directory the host does not list; `DirectoryTests` checks that their token is refused. The integration tests sign users in with the password grant at the token endpoint the stand-in's discovery document names. With `backend.test.integration` `testcontainers`, the fixture runs the built stand-in in a container of its own (`mcr.microsoft.com/dotnet/aspnet`) and gives the in-process host its address, audience and directories.

**Every endpoint declares its authorization.** As with every identity provider, an endpoint requires authorization (`RequireAuthorization()` or a policy, inherited from its group or its own) or is anonymous through an explicit `.AllowAnonymous()` where it is mapped; `EveryEndpointDeclaresItsAuthorization` starts the host in Development and in Production and fails for every endpoint with neither.

## Consequences

- **No end-to-end tests.** Nothing signs a browser in at Entra ID or at the stand-in in CI (the generator's decision D8, roadmap M3-26): the integration tests check token validation, tenants, roles and claims against the stand-in, and the web app's unit tests use sample ID tokens. The stand-in's sign-in form exists for local development; the browser flow against a real Entra ID tenant is checked by hand.
- **The stand-in is not Entra ID.** It checks what the host relies on (issuers, audience, signature, claims) and no more: no consent, no conditional access, no refresh tokens, no group overage, no v1.0 tokens. Its password grant also takes a `lifetime`, which Entra ID's does not, so the tests can see a token expire.
- Production registers the API in Entra ID with the application ID URI `api://<name>-api`, `requestedAccessTokenVersion` 2, its app roles and the optional claims above, and the web client `<name>-web` as a single-page application. Where Entra ID puts the API's client ID rather than its URI into `aud`, `AzureAd:Audience` is that ID. Each tenant's directory consents to the application and is added to `AzureAd:Tenants`{{ if staff_directories }}; the operator's directory, where staff hold the app role `{{ cross_tenant_role }}`, to `AzureAd:StaffDirectories`{{ end }}.
- The stand-in issues an access token for the API whatever scope the browser asks for; Entra ID issues one only for a scope of the API (`api://<name>-api/<scope>`). {{ if project["frontend.auth-client"] == "oidc-client-ts" }}The browser's oidc-client-ts configuration (`web/app/src/auth/oidcConfig.ts`) takes the web client's ID and the scope from the web app's build environment: `VITE_OIDC_CLIENT_ID`, the registration's Application (client) ID (sign-in fails with AADSTS700016 for a client Entra ID does not know), and `VITE_OIDC_SCOPE`, `openid` and a scope of the API (`openid api://<name>-api/<scope>`). Unset, they are `<name>-web` and `openid`, which only the stand-in accepts. Neither is checked against a real Entra ID, for want of end-to-end tests.{{ end }}
- A directory joins or leaves by configuration alone; no code names one.
- The architecture tests reference the host project, so they build and start it. With the host referenced, a bare `Host` in the architecture tests names the project's `<Name>.Host` namespace; write `Microsoft.Extensions.Hosting.Host` there.
