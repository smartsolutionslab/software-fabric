## Event store: Marten

- Load and save aggregates only through `I<Module>AggregateStore`; never open a Marten session in Application or Api code. Only Infrastructure references Marten, and an architecture rule checks it.
- Each event-sourced module has its own Marten store in its own schema; never read another module's streams or documents.
- A projection is a class in the module's Infrastructure project deriving from a Marten projection type (`SingleStreamProjection<InvoiceSummary, Guid>`); it is picked up and runs inline by itself. Never register one by hand.
- Event store tables come from `src/MigrationRunner` (`dotnet run --project src/AppHost` runs it first); never let the host create them. A new projection or event type needs the runner run again.
- A command that creates an aggregate looks for its id first and returns a `Result` failure with its own code when it exists. If another save creates the same id in between, the store refuses the second stream and the host answers `409` with the code `already-exists`; never catch that exception yourself.
- `SaveAsync` only stages the aggregate's events. `I<Module>UnitOfWork.CommitAsync` stores them together with the integration events published beside them, in one transaction of the module's event store: both are kept, or neither. End every command that saves an aggregate or publishes with `CommitAsync`; before it, the order of `SaveAsync` and `PublishAsync` does not matter. The architecture rule `MartenWritesAreCommitted` fails a type in a module's Application or Api project that calls either without calling `CommitAsync`.
- An aggregate store over the module's store derives from `MartenAggregateStore<TStore>` and comes from the container, never `new`: one created by hand fails its first save, and one that implements `IAggregateStore` another way stops the host at startup.
- Never add a marker of announced events, a sweep of unannounced ones, a command or a job that re-announces them: a commit cannot store events without their integration events.
- Never edit or delete stored events, and never rename an event type without a Marten alias for the old name.
