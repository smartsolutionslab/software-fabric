# ADR-0028: No service locator in generated code

**Status:** Accepted (owner, 2026-12-09, on #936). It records the proposal of #936, accepted as written, and the owner's
answers of 2026-12-13 to the five questions it left open.
**Date:** 2026-12-13

## Context

Generated infrastructure took an `IServiceProvider` and asked it for what it needed. A module's unit of work was
`BillingUnitOfWork(IServiceProvider services)`, and with Wolverine it resolved the outbox on first use; a module's
DbContext was `BillingDbContext(options, IServiceProvider services)`, and tenancy, the schema per tenant and the
domain-event dispatch each read their service from it; the event metadata was a static `Fill(event, services)`.
`NoServices` stood in for the provider where `dotnet ef` built a context without the application.

It cost three things. A project that needed one more dependency in its unit of work, or its own event metadata, had
nowhere to put it but the generated file's constructor, and resolved it from the provider like everything around it. A
missing registration failed at the first request that reached it, not when the container was built. And the pattern
spread: code written beside the generated files copied it.

The resolution was lazy for three reasons, none of them a cycle. A module's test builds the module's registrations
alone, with `ValidateOnBuild`, and the outbox, the tenant source and the outbox signal are the host's. The
MigrationRunner and the tenancy tests register contexts without tenancy or reactions. And `dotnet ef` has no container
at all.

## Decision

Generated code under `src/` takes what it needs by constructor. A provider is asked only where the container is put
together, and by the few types that cannot know the service's type before they run, which say so.

1. **The event metadata is a service.** `IntegrationEventMetadata` is a scoped class that takes `TimeProvider`, and
   with a tenancy `ITenantContext`, and fills an event in `Fill(event)`. Every unit of work takes it by constructor,
   the same under every tenancy. A project that stamps its own metadata changes that one class.

2. **A unit of work takes its outbox or context by constructor.** With Wolverine,
   `BillingUnitOfWork(IDbContextOutbox<BillingDbContext> outbox, IntegrationEventMetadata metadata)`; with
   `backend.bus.transport: none`, `(BillingDbContext context, IntegrationEventMetadata metadata, OutboxSignal signal)`;
   on Marten, `(context, aggregates, metadata, IWolverineRuntime runtime)` or `(…, metadata, OutboxSignal signal)`.
   The per-module file lists them, so a project adds its own beside them, and an upgrade conflicts only where the
   project edited that file.

3. **A module's DbContext takes one `ModuleDbContextDependencies`.** It is a record ef-core generates in
   `src/BuildingBlocks/Persistence`, and its parameters are what the chosen packs contribute through the slot
   `persistence.dependencies`: the tenant source, the configuration a schema per tenant reads, the domain-event
   dispatch. A module's own file is `BillingDbContext(options, ModuleDbContextDependencies dependencies)` whatever the
   project chose, so a choice that adds a dependency changes no module's file. The other persistence slots read
   `Dependencies.<Name>`.

4. **Nothing optional stands in for a missing service.** What a dependency needs is registered wherever a context is:
   `AddModuleDbContext` renders the slot `persistence.dependency-services`, with `TryAdd`, so the hosts, the
   MigrationRunner and a test's container all resolve a context. The unit of work's registration adds the metadata
   and, without a broker, the signal; a module's test registers Wolverine beside the module, never started, through
   `tests.module-host-services`. Only `dotnet ef` has no container: a module's design-time factory passes
   `ModuleDbContextDependencies.ForDesignTime()`, hand-built stand-ins from the slot
   `persistence.design-time-dependencies` that build a model and write a migration and reach no request or tenant.
   `NoServices` is removed.

5. **A rule, with one named exception.** The architecture rule `ServicesComeThroughTheConstructor` parses every
   source under `src/` except the AppHost, the `Wiring/` folders and `Program.cs`, where the container is put together.
   There, no source names `IServiceProvider`, `IKeyedServiceProvider` or `IServiceScopeFactory`, calls `GetService`,
   `GetRequiredService` or their keyed and plural forms, or reads `RequestServices`. A type outside the modules that
   must resolve while it runs is marked `[ResolvesAtRunTime("why")]` (`src/BuildingBlocks`): it may hold an
   `IServiceScopeFactory` and resolve from a scope it created or from the request's services. The rule refuses the
   marker without a reason, the marker on a module's type, and a marked type that names an `IServiceProvider`. EF Core's
   own accessor, `context.Database.GetService<T>()`, reads EF Core's services, not the application's, and is not
   counted. The rule reads names, not symbols.

   The packs mark their own: the in-process outbox dispatcher and its consumers, the domain-event dispatch, the
   hand-rolled dispatcher, the MCP tool catalog and its request tool, the dashboards' widget catalog, the agents' tool
   access, and with Entra ID the tenant source, which reads the directory-to-tenant map from the request.

6. **Report-only until 0.13.0** (ADR-0021). A project generated earlier holds the old unit of work and DbContext in
   its modules until it merges the upgrade, and may have copied the pattern; the rule lists its findings as a skipped
   test and fails from the release that records 0.13.0.

## Consequences

- A missing registration fails when the container is built, in the module's own test, not at the first request.
- The hand-rolled `Dispatcher` takes the way to a handler of its own scope, a `Func<Type, object>` its registration
  hands it, since a marked type holds no provider and a handler must come from the scope of whoever sent the request.
  Code that created one by hand passes `provider.GetRequiredService`.
- Wolverine's `Dispatcher` takes `IMessageBus bus`, required (the owner's answer on #1002): a container that registers
  the dispatcher and no Wolverine fails when it is validated, at start-up, not when the first request is sent. The
  Wolverine mediator needs the Wolverine messaging library, so every host that has the dispatcher has the bus, and a
  module's own test gets Wolverine from `tests.module-host-services`. A test that creates the dispatcher by hand
  passes it a started Wolverine's bus, or stands in for `IDispatcher` when it sends nothing.
- On Marten with a broker, the aggregate store opens its outboxed session through a function the event store's
  registration hands it, beside the staged-events log; the store names no provider.
- `TenantSchemas.Of` takes the tenant source and the configuration; `ModuleVectorIndex` under a schema per tenant takes
  them by constructor too.
- A module's test registers Wolverine, so `IMessageBus` and `IWolverineRuntime` resolve there; nothing starts it.
- An upgrade rewrites each module's `<Module>UnitOfWork.cs` and `<Module>DbContext.cs` constructor. A file the project
  did not edit merges cleanly; one it edited conflicts in that file alone.
- A pack that gives a context a new dependency contributes three slots, never a line in a module's file.
- The rule cannot tell a provider reached through a delegate or a type alias; review still has to.
