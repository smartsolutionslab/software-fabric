## Messaging library: Wolverine

- Do not reference Wolverine from Domain or Application code; publish through `I<Module>UnitOfWork`, consume with a `*Consumer` class.
- A consumer may take dependencies by constructor or as extra `Handle` parameters (Wolverine injects them), and returns `void` or `Task`; one that awaits is named `HandleAsync`.
- Local runs need the broker and database from Aspire: `dotnet run --project src/AppHost`.
{{~ if project["backend.bus.transport"] == "rabbitmq" || project["backend.bus.transport"] == "azure-service-bus" ~}}
- An event one module of the host publishes and another consumes goes through a durable local queue in the host, not the broker: it is saved with the publisher's changes, survives a restart, and is retried and dead-lettered like any other. The broker carries only what another service sends or receives, and an event a module of the host consumes is never sent to it. Do not route events through the broker by hand; that is a decision, not a fix.
{{~ end ~}}
- A consumer that throws is retried with backoff (1, 2, 4 … 32 seconds), then dead-lettered in `wolverine.wolverine_dead_letters`, whichever way it arrived, never in a dead-letter queue of the broker's; `replayable = true` on its row delivers it again. Throw for a failure worth retrying; do not catch and swallow it. Because a retry runs the consumer again, it must be idempotent.
- After adding, renaming, removing or changing a consumer{{ if project["backend.mediator"] == "wolverine" }}, a command handler or a query handler{{ end }}, run `bash .github/scripts/codegen.sh` (it builds the hosts itself), then commit what it writes under `Internal/Generated`: outside development the hosts run that code and compile nothing, and CI fails while it is stale. Never edit it by hand; the style rules leave it as Wolverine writes it.
