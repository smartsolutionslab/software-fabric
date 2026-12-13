# Event store: Marten

**Status:** Accepted (generated)

## Decision

Event-sourced modules keep their events in Marten (MIT) on the project's PostgreSQL. Each such module has its own Marten store in its own schema, the one its DbContext uses, so one module's streams and documents are never another's. Events are serialized with System.Text.Json; one stream per aggregate, keyed by the aggregate's id.

The module's `<Module>AggregateStore` (Infrastructure, `EventStore/`) implements `I<Module>AggregateStore` over that store and checks the expected stream version on every save. The store is registered as one of the host's Marten stores under the module's own `I<Module>EventStore` (`AddMartenStore`).

A module's events and the integration events announcing them commit in one transaction. `SaveAsync` only stages an aggregate's events; the module's unit of work, `<Module>UnitOfWork` in `EventStore/` (over `MartenUnitOfWork<TContext>`, `src/BuildingBlocks/EventStore/`), commits them in `CommitAsync` together with what the request published, in one transaction of the module's event store. {{ if project["backend.bus.transport"] == "none" }}Without a broker the integration events are written to the module's outbox table (`outbox_messages`, in the same schema of the same database) in that transaction, and the host's dispatcher delivers them once it has committed.{{ else }}The store is integrated with Wolverine (`IntegrateWithWolverine`): a commit that publishes opens its session through Wolverine's outbox, so the outgoing messages are stored in the event store's transaction and sent once it has committed.{{ end }} A request that fails before its commit stores neither, a commit the event store refuses (a duplicate stream, a lost update) keeps neither, and a commit that succeeds stores the events and each message once, in the same transaction. A commit that fails keeps what it would have committed, so `CommitAsync` called again on the same unit of work commits the staged events with their messages, once. Every adapter over the module's store that the request created commits in it, not only `I<Module>AggregateStore`, and the saves commit in the order they were made, whichever adapter made them. Storing is atomic, delivery is at least once: a consumer may still receive a message twice (a crash after it ran and before its delivery was recorded, or a retry after another consumer of the message failed), so consumers stay idempotent. What the module records through its DbContext in the same request (a table its queries read) is saved after the events and messages, in a transaction of its own. Projections in the module's Infrastructure project (`SingleStreamProjection<TReadModel, Guid>` and the other Marten projection types) are registered with the store and run inline: a read model changes in the same transaction as the events that change it.

Two saves that both create one aggregate id race: both can find no aggregate before either saves, and Marten refuses the second stream (`Marten.Exceptions.ExistingStreamIdCollisionException`). The host answers that with `409` problem details and the code `already-exists`, as a unique index's refusal answers with EF Core, instead of `500` (`DuplicateStreamExceptionHandler`, nested in `src/BuildingBlocks/EventStore/Wiring/DuplicateStreamResponses.cs`). Nothing from the exception reaches the caller. Only a stream that had to be new counts: a save that loses to another on a stream that exists (`EventStreamUnexpectedMaxEventIdException`) is a lost update, not a duplicate, and stays a `500`. As with a unique index, this is a backstop for the race; a handler that creates looks for the aggregate first and returns a `Result` failure with its own code, which names the rule.

Only a module's Infrastructure project references Marten; an architecture rule fails the build otherwise.

The MigrationRunner creates and updates every module's event store tables (streams, events and the projections' read models) after the EF Core migrations; the host never changes the schema (`AutoCreate.None`), so a module whose tables are missing fails rather than creating them.

Built without tenancy only: generating it with a tenancy option fails, because the streams are not separated by tenant yet.

## Consequences

- A stream is append-only; an event's type name is part of the stored data, so renaming an event type needs a Marten event type alias.
- The `409` is generic: the handler knows that the stream existed, not which rule of the domain the id stands for. A caller that needs to know gets it from the application-level check.
- Every command that changes an aggregate ends with `CommitAsync`; a `SaveAsync` without it stores nothing. The architecture rule `MartenWritesAreCommitted` fails a type in a module's Application project that calls `SaveAsync` or `PublishAsync` without calling `CommitAsync`. A partial type's declarations count as one type.
- No module needs to find and re-announce events whose integration events were lost: a commit stores both or neither (docs/adr/0024 of the generator).
- A table the module writes through its DbContext beside the events is saved after them, in a transaction of its own: a failure there leaves the events and their messages committed and the table behind, as before.
