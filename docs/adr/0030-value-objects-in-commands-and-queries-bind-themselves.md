# ADR-0030: Value objects in commands and queries bind themselves, and share one JSON converter

**Status:** Accepted (owner, 2026-12-23, on #930: the proposal accepted as written). D1 to D4 record the proposal; "As
built" records how this generator implements it. What the caller of D4 holds: owner, 2026-12-25, on #930.
**Date:** 2026-12-24

## Context

A strict module keeps primitives out of its aggregates, commands and domain events, and its commands get their value
objects from the request's mapping (ADR-0027). Three gaps were left.

A query could hold anything, so `GetInvoice(Guid Id)` reached a handler that had to make the identifier itself and
decide what the empty Guid answers. Each endpoint repeated the conversion of its route value, or had an extension for
nothing else (`id.ToRemoveDashboard()`, ADR-0027 D9). And only the event store could read a value object from JSON: an
agent's tool whose request holds one was refused at every call, because its factory is not a constructor JSON can call.

## Decision

- **D1. Queries take value objects too.** The strict primitives rule covers query records. DTOs stay primitive: they are
  the wire contract and what the OpenAPI document describes.
- **D2. A value object binds itself.** Each identifier and value object declares
  `public static bool TryParse(string? value, IFormatProvider? provider, out T result)`, one line that delegates to a
  Kernel helper over the type's own `TryFrom`. An endpoint takes `InvoiceIdentifier id`; a malformed value, or one the factory
  refuses, answers 400 `invalid-argument` without any code in the endpoint. Minimal APIs look for a public static
  `TryParse` on the type itself and do not find an interface's default, so the line stays on each type.
- **D3. One JSON converter for every `IValueObject<T>`,** in the Kernel. The host's JSON options, the event store and
  `DispatcherTool` use it. A tool's schema shows the primitive, and a value the factory refuses is a tool error the
  model sees.
- **D4. The caller binds too, in the Api layer, after authorization:** `<Module>Caller(Guid Person)`, the token's subject,
  with `BindAsync` over `SubjectId()`. It binds nothing when there is none, and the request's `*Mappings` makes the
  module's own identifier of it. The type is the same for every module style and depth, and no Domain type is generated.
  Rejected: `<Module>Caller(PersonId Person)`. It would generate a `PersonId` into every Domain that nothing in a new
  module uses, a CRUD module would still hold a `Guid`, and a project with a `PersonId` of its own would meet a second.

## As built

- **`ValueParsing.TryParse<TValue, TResult>`** (`src/Kernel`, with its delegate `TryFrom<TValue, TResult>`) parses the
  backing value (any `IParsable<TValue>`) and hands it to `TryFrom`. Every project gets it, at light depth too: the
  ddd and event-sourced samples' `SampleIdentifier` and `SampleName` declare `TryFrom` and `TryParse` at both depths, and so
  does the dashboards module's `DashboardIdentifier`. A CRUD module has no value objects and keeps `Guid id` with its `:guid`
  route constraint.
- **What changes for a caller.** The route constraint `:guid` goes where an identifier binds, so a malformed id answers
  400 where no route used to match (404), and the empty Guid answers 400 where the sample's handler answered 404 and
  the dashboards' endpoints 404 or 400 `dashboards.invalid-id`. ADR-0027 D9's `DashboardRouteMappings` is gone, and
  with it the endpoints' own checks for the empty Guid.
- **Both guard styles answer 400.** `TryParse` returns `false` and throws nothing, so ADR-0027 D7 (a value refused in a
  mapping answers 500 with the BCL guards) does not apply to a bound value. A value object read from a JSON
  body is made by `From`, so there D7 stands: 400 with `Ensure.That`, 500 with the BCL guards.
- **The code of a binding's 400.** `AddErrorResponses()` gives every 400 problem without a `code` of its own
  `invalid-argument`; an `ApiError` or a guard keeps its own. Minimal APIs throw for a failed binding in Development
  only, and elsewhere answer a 400 without a body, so `UseBadRequestResponses()`, after the exception handler, writes
  the problem details there. It touches no other status.
- **The OpenAPI document does not change.** The generator describes any parameter it binds with `TryParse` as a plain
  string. `DescribeValueObjects()` describes one by the type behind its `Value` (`"format": "uuid"` for an identifier),
  so the frontend's client is the same as for the `Guid` before.
- **The converter moved** from `src/BuildingBlocks/EventStore` to `src/Kernel`, unchanged in what it writes: events and
  documents stored before are read as before. Strict depth brings it, as it brings `IValueObject<T>`; a project without
  a strict module has neither. A light module's identifiers are not `IValueObject<T>`, so JSON does not read them.
- **Tools.** `UseCaseFunction` (agents) and `RequestTool` (the MCP server) add the converter and describe a value object
  by its backing type's schema (`ValueObjectJsonSchema`, `src/Kernel`), alone and in a list or dictionary, keeping its
  description, wherever a strict module is chosen or is the default for new
  ones. The MCP server is a consequence the proposal does not name: without it a strict module's query could not be an
  MCP tool, since no arguments could build it. It also reports a refused value as a tool error now, where an
  `ArgumentException` escaped the call. A test calls both kinds of tool with a value object.
- **The rule** is `<Module>QueriesHoldNoPrimitives`, one per strict module, beside `<Module>HoldsNoPrimitives`. It is a
  rule of its own so that queries alone are report-only until 0.15.0 (ADR-0021) and aggregates, commands and events
  stay enforced. It walks from every `IQuery<TResult>` with the same walk. `Page` and `PageSize` are the Kernel's types,
  not primitives.
- **What fabric generates meets it:** `GetSample(SampleIdentifier Id)`; `AskTheModel(Question Question)` in a strict module with
  a model; and in a strict dashboards module `GetDashboard`, `DescribeWidget`, `RunWidget` and `ProposeWidget`, over
  `DashboardIdentifier`, `WidgetSource`, `WidgetVisual` and `WidgetKey`. At light depth only the queries behind a bound
  identifier change (`GetSample`, `GetDashboard`).
- **The caller** is a file of the base for every module, those a pack brings included, wherever `backend.auth` is not
  `none`: `<Module>.Api/<Module>Caller.cs`, with `<Module>CallerBindingTests` in the module's tests. No project without
  sign-in has one, since `SubjectId()` is the identity provider pack's.
  - A token without a person never reaches it on a module's route: the group's requirement answers 403 first (#955,
    #1046). Where it binds nothing, on an endpoint mapped with `.AllowAnonymous()`, the framework answers 400 for the
    missing parameter and the host's problem details give it `invalid-argument`, as for any binding. The OpenAPI document
    describes no parameter and no schema for it, so the generated client does not change.
  - **Only a bare parameter binds from the token.** In a request record, with `[FromBody]` or with `[AsParameters]`, the
    client would fill it and choose whom it acts for. The architecture rule `OnlyTheTokenNamesTheCaller` finds every such
    place, report-only until 0.15.0 (ADR-0021), and `NotFromJson` refuses the type from JSON at run time, with 400.
    `[AsParameters]` reads the query without JSON, so the rule alone stands against it.
  - **An application is no caller** (owner, 2026-12-26, on #1061). A token an application gets for itself (client
    credentials) carries a Guid too, so from #928 until #1061 it passed the group's requirement and became a caller. Each
    identity pack now tells it by the provider's own mark (`IsApplication()`), `SubjectId()` answers null for it, and the
    group's requirement refuses it with 403. An endpoint for applications is mapped with `AllowApplications()`. With
    Entra ID a token without a mark is an application's when it has no scope; with Keycloak and generic OIDC it is a
    person's, which their ADRs name as the limit. A module's routes, an agent's tools (which ask for what
    the endpoint that sends their request asks) and the browsers' realtime stream (`/hubs/events` or `GET
    /server-events`) refuse it; the stream exists for browsers, so it requires a person too (owner, 2026-12-26, on
    #1086), on the host and on the edge, and a project admits applications where it maps the stream. Every other route
    of the host's own asks for a signed-in caller, as before, and an application's token reaches it: MCP, gRPC and
    AG-UI, `/me`, `/me/tenant` and `GET /tenants` (which also asks for its policy).
  - **Never a tool.** A request that holds an identifier made from the caller is not given to an agent or marked as an MCP
    tool: the model fills a tool's arguments. AGENTS.md says so; no rule checks it.
  - **No generated endpoint takes it yet:** none reads the person. The dashboards module's use cases read their owner
    through `ICurrentUser` (ADR-0015), and stay so: a widget's query runs for the user without an endpoint handing it
    one, and a stored owner is the token's raw `sub`, which `SubjectId()` is not with every provider (Entra ID's `oid`, a
    derived Guid for an opaque subject), so moving them would hide saved dashboards from their owners.
  - **An upgrade never replaces a project's own.** Where a module declares a type named `<Module>Caller`, in any of its
    projects or its tests, whatever its kind, fabric's is left out with its test, and the summary says so and what to do
    (ADR-0016 D1). Everywhere else the new file is unused until the project's endpoints take it. One a
    project deletes after that stays deleted while fabric's is unchanged, as any generated file does; a release that
    changes it makes the upgrade ask.
- **Tests.** The base's integration test of the sample asks for a malformed, an empty and an unknown id. A token without
  a person is refused by authorization with `<module>.identity-incomplete` before anything binds (#928), a malformed id
  included.

## Consequences

- An existing strict project sees its queries' primitives listed when it upgrades to 0.14.0 and has until 0.15.0 to
  give them value objects. Its own identifiers need `TryFrom` and `TryParse` to bind; `fabric upgrade` writes neither.
- A request body stays primitive and becomes value objects in its mapping (ADR-0027). The host's converter reads a value
  object in a body, but the OpenAPI document cannot describe one, so a DTO never holds one.
