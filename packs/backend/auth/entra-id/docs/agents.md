{{~
  # Staff sign in from a staff directory, AzureAd:StaffDirectories, whose users belong to no tenant (#614), where the
  # tenant-column pack lets staff read across tenants. cross_tenant_reads is that pack's; no other tenancy defines it.
  staff_directories = false
  if project["backend.tenancy"] == "column"
    staff_directories = cross_tenant_reads
  end
~}}
## Authentication: Microsoft Entra ID

- The host accepts Entra ID access tokens for `AzureAd:Audience` from the directories `AzureAd:Tenants` lists (`AzureAd:Tenants:<tenant> = <directory id>`), and from no other. A new tenant is a new directory there, never code.
{{~ if staff_directories ~}}
- Staff sign in from the directories `AzureAd:StaffDirectories` lists (`AzureAd:StaffDirectories:<name> = <directory id>`), which are no tenant's; a directory is never in both lists. The app role `{{ cross_tenant_role }}` counts only in a staff directory's token: `EntraRoleClaims` drops it from a tenant's. Never grant staff access by a tenant directory's app role.
{{~ end ~}}
- Read claims by the names Entra ID gives them (`oid`, `preferred_username`, `tid`{{ if project["backend.authorization"] | array.contains "roles" }}, `roles`{{ end }}); claims are not renamed on the way in, so never read them by `ClaimTypes.*` except `ClaimTypes.Role`, which the role mapping fills.
- Locally, `src/IdentityStandIn` stands in for Entra ID; its users and directories are in its `appsettings.json`. Only the AppHost references it, and no source under `src/` but the AppHost's and its own names it; the architecture rule `OnlyTheAppHostRunsTheStandIn` fails the build otherwise. A claim the application needs is Entra ID's to issue: add it to the stand-in locally, and document it in docs/adr for the app registration.
- Every module route requires an authenticated user. Open an endpoint to anonymous callers only with an explicit `.AllowAnonymous()` where it is mapped, and a reason in the PR; the architecture rule `EveryEndpointDeclaresItsAuthorization` fails the build for an endpoint that declares neither.
- The person a token names is `user.SubjectId()` (`src/BuildingBlocks/Identity/SubjectClaims.cs`): its object id (`oid`) as a Guid, or null when it names none; Entra ID's `sub` is pairwise, one value per application, and names no person, so never read either yourself. Every module's group requires a person (`RequireAPerson()`): a token that names none is refused before the endpoint binds anything, with 403 and the code `<module>.identity-incomplete`. An endpoint that acts for a person, or shows them what is theirs, takes `<Module>Caller caller` as a parameter (`BillingCaller(Guid Person)`, in the module's Api project; its `BindAsync` reads `SubjectId()`), beside the route values and the body; any other endpoint does not take it. The request's mapping makes the module's own identifier of it (`request.ToPayInvoice(id, caller)`, with `CustomerIdentifier.From(caller.Person)` there), and an endpoint without a body has the mapping on the caller (`caller.ToListMyInvoices(page)` in `BillingCallerMappings`); a CRUD module, which has no identifier types, passes `caller.Person`. The Application never sees the caller or a `ClaimsPrincipal`. The caller is only ever a bare parameter: never a member of a request record or any other type, never inside a collection or a generic type, never with `[AsParameters]` or a `[From...]` attribute, each of which would let the client say who calls (`OnlyTheTokenNamesTheCaller`, report-only until fabric 0.15.0). Never check for a missing person in an endpoint or an endpoint filter, which runs after binding: only an endpoint mapped with `.AllowAnonymous()` can be asked without one, and there the caller binds nothing and the host answers `400`, code `invalid-argument`.
- `RequireAPerson()` also requires the project's default policy (`AuthorizationOptions.DefaultPolicy`, or what an `IAuthorizationPolicyProvider` of the project's own answers), so every module route does. It reads that policy once, when the host builds its endpoints: a rule that changes while the host runs is a requirement whose handler decides per request, never a default policy that changes. On an endpoint beside a module's group, never attach a policy object (`.RequireAuthorization(policy => ...)`): ASP.NET Core then leaves the default policy out, whatever else the endpoint requires. A policy it names keeps the default only beside a bare `.RequireAuthorization()`.
- `GET /me` answers who the caller is (`name`); the frontend uses it.
- Authorisation rules are policies registered by the module, not role checks inside handlers.
- There are no end-to-end tests of the sign-in; prove sign-in behaviour with an integration test against the stand-in.
- Local login: user `developer`, password `developer`, at the stand-in (run by the AppHost, development only).
{{~ if project["frontend.auth-client"] == "msal" ~}}
- MSAL signs the browser in at the stand-in's https address (`https://localhost:8443`): run `dotnet dev-certs https --trust` once on your machine. The host accepts tokens issued there through `AzureAd:BrowserInstance`, which only the AppHost sets; never set it in production.
{{~ end ~}}
