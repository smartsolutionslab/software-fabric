# ADR-0024: Event-sourced modules on Marten commit events and integration events in one transaction

**Status:** Accepted (owner, 2026-12-09, on #924). It records the proposal of #924, accepted as written, and the owner's
answers of 2026-12-09 to the two questions it left open.
**Date:** 2026-12-09
**Amended:** 2026-12-25 (#1045): how the DbContext's changes commit, below.

## Context

With `module.event-store: marten`, an event-sourced module appended its events through its Marten store, and
`I<Module>AggregateStore.SaveAsync` committed them at once. The integration events announcing them went through the
module's unit of work, whose outbox is the bus's: Wolverine's EF Core outbox over the module's DbContext, or, with
`backend.bus.transport: none`, the outbox table the in-process dispatcher reads. Two transactions: a crash between them
kept the events and lost the integration event. The agents rule said to save first, so that the loss went that way and
never the other.

Projects closed the gap by hand: markers of announced events, sweeps of unannounced ones, re-announce commands and
jobs. In one project that was about half of an event-sourced module's code outside the domain, and it still missed
events.

## Decision

`packs/module/event-store/marten` commits an event-sourced module's events and the integration events it publishes in
one transaction of the module's event store, for every bus transport the catalog lets it combine with.

1. **Each module's store is a registered Marten store.** The module's Infrastructure project has
   `I<Module>EventStore : IDocumentStore`, and the host registers the module's store under it
   (`AddMartenStore<I<Module>EventStore>`), still one store per module in the module's own schema.
2. **With a broker (Wolverine), the store is integrated with Wolverine** (`IntegrateWithWolverine`), as the proposal
   says: a commit that publishes opens its session through Wolverine's outbox (`OutboxedSessionFactory<TStore>`), so
   the outgoing envelopes are stored in the event store's transaction, in the same database, and sent once it commits.
   The host integrates the stores, beside its messaging (`AddEventStoresToMessaging`, through `host.services`), so a
   module's own registrations, which its tests validate without a host, stay free of Wolverine's runtime.
3. **Without a broker (`backend.bus.transport: none`), the outbox rows are written inside the Marten session's
   transaction, in the same database** (owner's answer 1, option a): the commit queues one insert into the module's
   `outbox_messages` table per integration event, in the module's schema, and the host's dispatcher delivers them
   after the commit as before. No Wolverine, and no combination the catalog allows today is removed.
4. **`SaveAsync` only stages the events; `I<Module>UnitOfWork.CommitAsync` commits events and messages together**
   (owner's answer 2, option a). The module's unit of work is the event store's (`MartenUnitOfWork<TContext>`,
   `src/BuildingBlocks/EventStore/`), not the bus's, so every event-sourced handler ends with `CommitAsync`, as a
   handler of the other module styles ends with its DbContext's commit. What the module records through its DbContext
   in the same request (the logical-CQRS table its queries read) is saved after the events, as before.
5. **KurrentDB's `SaveAsync` stays immediate, and its docs say so** (owner's answer 2): KurrentDB has no transaction
   to share with an outbox. Its module keeps the bus's unit of work and the gap this ADR closes for Marten.

A commit that publishes nothing opens a plain session of the module's store, so a module's own tests that register
only the module commit their events without a running host.

## Consequences

- A request that fails before its commit stores neither its events nor its messages; a commit the event store refuses
  (a duplicate stream, a lost update) keeps neither; a commit that succeeds stores its events and each of its messages
  once, in the same transaction (`EventStoreOutboxTests`, over every transport). A failed commit keeps the staged events
  and the queued messages, and each attempt publishes through a Wolverine message context of its own, so calling
  `CommitAsync` again on the same unit of work commits both, each message stored once. Every adapter over the module's
  store that the request's scope created takes part in that commit, not only `I<Module>AggregateStore`: they stage in
  one log per scope, so the saves commit in the order they were made, whichever adapter made them, and each expected
  version counts the events staged before it.
- Persistence is atomic; delivery stays at least once. A consumer can still receive a message twice: without a broker
  the dispatcher invokes consumers before it records the delivery, so a crash between the two delivers again, and a
  message with several consumers runs the earlier ones again when a later one fails. Consumers stay idempotent, as the
  module-communication rules require; this decision does not make delivery exactly once.
- The gate in a generated project is the architecture rule `MartenWritesAreCommitted`: a type in a Marten module's
  Application or Api project that calls `SaveAsync` or `PublishAsync` without calling `CommitAsync` fails the build,
  since its tests' in-memory stores would keep a save production never commits. A partial type's declarations count as
  one type, and a call counts however it is written (null-conditional, a method group, inside a local function).
- Only an aggregate store the module's registration created can stage: it hands each one, whatever store type it is
  declared over, the scope's one log for the module's store. A store created any other way fails its first save, and an
  adapter over the store that implements `IAggregateStore` without deriving from `MartenAggregateStore` stops the host
  at startup, naming it. No save can stage where no commit reads it, or store outside the commit's transaction.
- `IAggregateStore.SaveAsync` means different things per event store: staged on Marten, stored on KurrentDB. A handler
  written for Marten (save, publish, commit) is correct on KurrentDB too; the reverse ordering advice stays only in
  KurrentDB's agent rules.
- The generated agent rules no longer advise saving before publishing on Marten, nor anything that sweeps or
  re-announces events.
- The bus packs no longer write a unit of work for a module on Marten; the Marten pack writes it, under
  `Infrastructure/EventStore/`.
- A DbContext table written beside the events is still a second transaction: a failure there leaves the events and their
  messages committed without it. Closing that is not part of this decision.

## Amendment (2026-12-25, #1045): an announcement commits with what it announces

Decision 4 left the DbContext's changes to a plain `SaveChangesAsync` after the event store's transaction, whatever the
use case had staged or published. Two things were lost that way, both silently:

- a transaction the use case opened on the DbContext, such as one holding an advisory lock, was never committed: the
  use case reported success and its rows were rolled back with the scope;
- an integration event published without aggregate events (a consumer that records a copy and announces that it did)
  was stored in a transaction of its own before the rows it announces. When the second commit failed, the event was sent
  anyway, and again under a new `EventIdentifier` for each retry.

`MartenUnitOfWork.CommitAsync` now decides by what there is to commit:

| Staged events | DbContext changes | Published events | Commit |
|---|---|---|---|
| yes | no | any | one transaction of the event store, as before |
| yes | yes | none | the events, then the changes in the DbContext's transaction, as before |
| yes | yes | yes | refused with an `InvalidOperationException` before anything is stored |
| no | any | any | one transaction of the DbContext, the announcement in it: through Wolverine's `DbContextOutbox`, or as rows of `outbox_messages` without a broker |

A transaction the use case opened on the DbContext is committed in every row that commits. The unit of work without a
broker of the other module styles still refuses one.

The third row is refused because the announcement can share only one of the two transactions. "DbContext changes" are
those it tracks and those a statement (`ExecuteUpdate`, SQL) wrote in the transaction the use case opened, which
PostgreSQL tells apart from one that only read or only holds an advisory lock by its transaction id
(`pg_current_xact_id_if_assigned`); locking an aggregate's key, saving it and publishing therefore still works (a row lock, `select … for update`, counts as a write). What a
statement wrote outside a transaction has already committed by itself and is not seen. No generated use case is
refused: the sample and the dashboards module save events and record a row, and publish nothing.

Making the third row one transaction, by enlisting Marten's session in the DbContext's, would be a change of decision 1
to 4 and is not made here. The last consequence above therefore stands for events with rows and no announcement.
`EventStoreRowCommitTests` holds the table against PostgreSQL on both outboxes.
