# Mediator: hand-rolled

**Status:** Accepted (generated)

## Decision

Commands and queries are records implementing `ICommand<TResult>` / `IQuery<TResult>`; each has exactly one handler implementing `ICommandHandler<,>` / `IQueryHandler<,>` in the same module's Application project. Endpoints send them through `IDispatcher`. Handlers are found per module by assembly scan; there is no registration list.

No mediator library: the whole mechanism is three interfaces and a dispatcher in `src/BuildingBlocks/Messaging`, so there is no licence to track and nothing hidden.
{{~ if object.has_key(project, "backend.bus.library") && project["backend.bus.library"] == "wolverine" ~}}

A consumer of integration events may take `IDispatcher` and its module's own services (its unit of work, its aggregate store in an event-sourced module, any interface the module's Application project declares and its Infrastructure project implements) by constructor or as a `Handle` parameter. Wolverine builds consumers in generated code, which cannot build the dispatcher or the unit of work, since both take the service provider, nor an event store's adapters, which a factory makes; with `ServiceLocationPolicy.NotAllowed`, Wolverine's default, it would refuse the consumer (`InvalidServiceLocationException`) and dead-letter every event it handles. So the host has Wolverine take the dispatcher and every such interface of every module from the message's scope (`ResolveDispatcherFromScope`, `ResolveModuleServicesFromScope`), found by convention, so a new module needs no entry anywhere. The dispatcher then resolves the handlers it sends to from that scope as well, so a consumer, its handlers and their stores share one DbContext. Service location stays refused for everything else.
{{~ end ~}}

`Dispatcher` logs every request once, when its handler ends, through `UseCaseLog` in `src/BuildingBlocks/Messaging` (generator ADR-0025): one structured entry with the request's kind, type name, outcome, error code, status and elapsed time, never its members, and one Activity on `{{ namespace }}.UseCases`. A success logs at Information for a command and Debug for a query; a failed result or an exception the host answers with a status logs at Warning for 401, 403 and 429, Information below 500 and Error from 500, and carries it; a result nobody set logs with 500 and the code `unset-result`; the caller's own cancellation at Information; any other exception at Error, attached and rethrown unchanged. Which exceptions the host answers with a status comes from the packs that map them, through the role slot `use-cases.exception-statuses`.

## Consequences

- Pipeline behaviours (validation, transactions) are decorators written here when a need appears, not a library feature waiting to be configured.
