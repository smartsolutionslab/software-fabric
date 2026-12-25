# ADR-0027: Conversions in both directions are extension members in `*Mappings`

**Status:** Accepted (owner, 2026-12-09, on #932: the proposal accepted as written; 2026-12-13: the four points it left
open, D7 to D10). D1 to D6 record the proposal; "As built" records how this generator implements it.
**Date:** 2026-12-13

## Context

One direction had a shape. Logical CQRS generates a model's way to its DTO as extension members of a `<Model>Mappings`
class (`To<Name>Dto()`, `To<Name>DtoExpression()`), and `<Module>HandlersBuildNoDtos` keeps handlers from building a
DTO themselves.

The other direction had none. Endpoints turned requests into value objects inline (`InvoiceNumber.From(request.Number)`),
consumers did the same with integration events, many times per module, and each copy decided again what a value the
factory refuses answers. The DTO rule looked at handlers only, so an endpoint, a consumer or an infrastructure adapter
could still build a DTO its own way.

## Decision

- **D1. Model to DTO stays, and its rule widens** from handlers to every type outside `*Mappings`: no `new …Dto(` in an
  endpoint, a consumer or an infrastructure adapter either.
- **D2. Request to command or query:** `<Request>Mappings` in the Api project with `To<Command>(...)`. Route values and
  the caller are passed in: `request.ToPayInvoice(id)`. With value objects bound from the route (#930), the endpoint
  becomes `dispatcher.SendAsync(request.ToPayInvoice(id), cancellationToken)`.
- **D3. Integration event to model:** `<Event>Mappings` in the consuming module's Application project, with
  `To<Model>()`. Model to integration event stays `To<Event>()`.
- **D4. The direction back is named after the type it produces:** `To<Target>()`.
- **D5. Mappings stay pure:** no I/O, no `Result`, no logging. A refused value throws through the factory's guard
  (`GuardException`, 400). Anything a caller should expect is checked in the handler.
- **D6. A new rule:** value-object factories (`From`, `TryFrom`) are not called in `Api/Endpoints` or in consumers.

Decided by the owner on the escalation of 2026-12-13:

- **D7. With `backend.guards: bcl` a refused value answers 500.** There the factory's guard throws a plain
  `ArgumentException`, which the host cannot tell from a bug's and answers with 500, as that pack's ADR says of every
  failed guard. A 400 under both guard styles would be its own issue.
- **D8. The ddd and event-sourced samples lose `<module>.invalid-sample-name`.** Their request mapping makes the name
  through `SampleName.From`, so a bad name answers 400 `invalid-argument` (500 under D7). The CRUD sample keeps its code:
  its command carries the raw name and its handler checks it, which is D5's second half.
- **D9. An endpoint without a request body** takes its value object through an extension on the route value, in a
  `*Mappings` class of the Api project (`id.ToRemoveDashboard()` in `DashboardRouteMappings`), until #930 binds value
  objects from the route. **Superseded by ADR-0030:** a value object binds itself from the route, and
  `DashboardRouteMappings` is gone.
- **D10. No consumer template changes.** No pack generates a consumer that converts an event; this ADR, the agent rules
  and the rule's probe show the shape.

## As built

- **The samples.** Every module style writes `Create<Module>SampleRequestMappings` beside the request in
  `<Module>.Api/Endpoints`, and the sample's endpoint sends `request.ToCreateSample()`. Under ddd and event-sourced the
  mapping calls `SampleName.From`; `InvalidSampleName` and `SampleFailures.InvalidName()` are gone there (D8). The
  base's integration test of a blank name expects, through the same vocabulary as before, 400 with the sample's own code
  under crud, 400 `invalid-argument` under the other styles with `Ensure.That`, and 500 under them with the BCL guards
  (D7), where the test is named for what it shows.
- **The dashboards module** (ddd and event-sourced): `SaveDashboardRequest.ToCommand(id)` is
  `SaveDashboardRequestMappings.ToSaveDashboard(id)`, and the DELETE's id becomes its command in
  `DashboardRouteMappings.ToRemoveDashboard()` (D9). Its endpoints still refuse the empty Guid before either is called.
- **D6 is `EndpointsAndConsumersMakeNoValueObjects`**, a rule of the base, one for the project. It reads the compiled
  code, lambdas, closures, local functions, iterators and async state machines included, of:
  - every class implementing `IEndpoint`, wherever it is, and every other type of an Api project's `Endpoints` folder
    (a request record with a conversion of its own is the same mistake);
  - every type with a method that takes the `IEndpointRouteBuilder`: routes mapped without an `IEndpoint`;
  - every class named `*Consumer` or in a `Consumers` folder.

  A nested endpoint or consumer (`Routes.InvoiceEndpoints`) is read for itself and named as itself, not with the type
  around it, so a call is reported once. A type is also read with the project's base classes it derives from: a helper
  an endpoint inherits is the endpoint's code. The rule does not follow calls further: a helper class of another name
  that an endpoint calls is not read, since a handler or a domain service makes value objects rightly and the rule
  cannot tell the two apart; review does.

  A top-level `*Mappings` class is exempt wherever it is; a class nested in an endpoint is not, whatever its name, since
  extension members need a top-level class. A value object's factory is recognised by its shape, since light ddd
  has no marker interface: a static `From` that returns its own type, or a static `TryFrom` with an `out` parameter of
  its own type, declared by one of the project's types. `ApiError.From` and `DomainError`s have that shape and are
  excepted by their type: they map an error and make no value object. A call, a method group (`Select(SampleName.From)`)
  and a call inside an expression tree (`Expression<Func<string, SampleName>>`, which holds the method's token) all
  count. A factory reached through reflection does not: nothing in the code names it.
- **D1 is `<Module>OnlyMappingsBuildDtos`**, a rule of logical CQRS, one per module that chose it, beside
  `<Module>HandlersBuildNoDtos`. It reads every top-level type of the module's projects that is not named `*Mappings`,
  the same way the handlers' rule reads handlers. A DTO builds itself in two places only: a constructor that chains to
  another of its own or of the DTO it derives from, and the copy the compiler writes for a record's `with`. A factory
  of its own (`InvoiceDto.From(invoice)`) is a conversion that left its `*Mappings` class, and is named like any other.
- **Both rules are report-only until 0.13.0** (ADR-0021, `enforced-from` on their gates). A project of the previous
  release cannot meet D6 unedited (its sample endpoints call `SampleName.TryFrom`), and a project's own endpoints,
  consumers and adapters may build DTOs today. The handlers' rule is not held back with them: it stays as it was,
  enforced, which is why the widened rule is a class of its own and not a change of the old one. A handler that builds
  a DTO is therefore named twice for this one release, failed by the old rule and reported by the new. The release
  that enforces the new rule removes the old one.
- **New projects meet both** (ADR-0021 R3): no generated endpoint or consumer calls a factory, and no generated type
  outside `*Mappings` builds a DTO.
- **D4 and D5 are stated, not checked:** AGENTS.md says how a conversion is named and that a mapping is pure. Nothing
  reads a mapping's body for I/O or a `Result`.

## Consequences

- An endpoint is the route, the mapping and the dispatch; what a request becomes is in one place, testable without HTTP.
- A value the factory refuses is no longer answered with a module's own code unless the handler checks it, which under
  strict depth it cannot, since a command carries no primitive. Projects that want their own code for a refused value
  validate in the handler on a value the command may carry, or wait for the issue D7 leaves open.
- Under the BCL guards a caller's bad value in a request body is a 500 (D7). The sample's integration test documents it.
- `From` and `TryFrom` are names the rule owns in endpoints and consumers: a type of the project with a static `From`
  returning itself is treated as a value object there, whatever it is.
- `DashboardRouteMappings` and its like extend a primitive (`Guid`) inside the Api project's `Endpoints` namespace.
  #930 removes the need: the endpoint then takes the value object from the route.
- The 0.13.0 release drops `enforced-from` from both gates' meaning (it is inert then), removes
  `<Module>HandlersBuildNoDtos`, and edits the "until fabric 0.13.0" sentences in the packs' agent rules.
