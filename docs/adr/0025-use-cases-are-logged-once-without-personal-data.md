# ADR-0025: Every use case is logged once, without personal data

**Status:** Accepted (owner, 2026-12-09, #923). It records the proposal on #923, accepted as written, the owner's
decisions 1 to 4 of 2026-12-09 and the owner's decisions on N1 to N3 of the same day.
**Amended:** 2026-12-27 (owner, #1093): the classification's project is `src/DataClassification`, no longer
`src/Compliance`, see "No personal data".
**Date:** 2026-12-09

## Context

A generated project had no rule for what its use cases log. A handler could log its start, its end and its failure,
each in its own words, or nothing; a consumer's failure showed only as Wolverine's or the outbox's infrastructure
entry; and nothing kept a request's members, a name or an e-mail address among them, out of the log. The proposal on
#923 moved the entry to the two places every use case already passes through, the dispatcher and the consumers'
delivery, and gave the project one classification of personal data that the log erases.

The packs involved are the two mediators (`backend.mediator`: `hand-rolled`, `wolverine`), the two ways consumers run
(`backend.bus.library.wolverine` with any broker, `backend.bus.transport.none` in process), and the base, which owns
the service defaults every host builds its logging from.

## Decision

### The entry

Every command and query sent through `IDispatcher`, and every consumer run, writes one structured entry when it ends,
with the fields `UseCaseKind` (`Command`, `Query`, `Consumer`), `UseCase` (a request's full type name; for a consumer
`<consumer's full name>.<method>(<event's name>)`, since an event may have several consumers), `Outcome` (`Succeeded`,
`Failed` for a failed Result, `Threw`), `ErrorCode` (a failed Result's `ApiError.Code`; the exception's full type name
when it threw; absent on success), `Status` (a failed Result's status, or the one the host answers a thrown exception
with; absent for any other exception) and `ElapsedMilliseconds` (from the container's
`TimeProvider`). The entry's fields name types and outcomes only, never a request's or an event's members. An exception
is attached to the entry only when it logs at Error because nothing answers it with a status; the host already logged
such an exception, message included, before this change. An exception the host answers with a status, and the caller's
own cancellation, are not attached: their message can quote the request (SQL Server's "The duplicate key value is
(...)", a guard's "got {value}"), so the entry keeps only their full type name as `ErrorCode`, and their level. A failed
Result whose error is not an `ApiError` has no status: it logs at Information, without `Status`. A Result nobody set
(`default(Result<T>)`, what an unassigned variable holds) is neither a success nor a failure, and the host answers it
with 500: it logs as `Failed` with `Status` 500 and the `ErrorCode` `unset-result`, at Error. The entry is written by
`UseCaseLog` (`src/BuildingBlocks/Messaging`), which both mediator packs own as one identical template; the consumers'
packs call it.

Levels (owner decision 1 and the decisions on N1 and N2):

| Case | Level |
|---|---|
| A command succeeded | Information |
| A query succeeded | Debug |
| A consumer run succeeded | Information (N1) |
| A failed Result, or an exception the host answers with a status: 401, 403 or 429 | Warning |
| The same, any other status below 500 | Information |
| The same, status 500 or above | Error |
| An exception the caller's own cancellation caused | Information (N2) |
| A consumer's exception, mapped to a status or not, unless its caller cancelled | Error |
| Any other exception | Error |

A consumer has no caller to answer with a status: its run failed, and is retried or given up on, whatever the exception
maps to. So it logs at Error (owner, 2026-12-26), with the mapped `Status` and without the exception, whose message
can quote the event.

An exception is rethrown unchanged after its entry is written (`throw;`, stack trace kept), so the host's exception
handlers, Wolverine's retries and the outbox's see it as before. Which exceptions the host answers with a status is a
role slot of `backend.mediator` (ADR-0008), `use-cases.exception-statuses`: the packs that own an exception handler
map their exception there (the result pack `GuardException` to 400, ef-core a unique-index violation to 409, marten
and kurrentdb a duplicate stream to 409, postgres a write lost to a concurrent one to 409), reading the same predicate
their handler reads. A second role slot, `use-cases.exception-status-probes`, takes from the same packs one exception
per arm, built without a database, which the mediators' gate throws to check the arm; SQL Server's `SqlException` has
no public constructor, so ef-core probes its arm on PostgreSQL only. A third,
`use-cases.exception-status-probe-parts`, holds the locals a probe builds before its case, since a case is a tuple
with no room for one and a nested creation may not be an argument (`ArgumentsHoldNoLongOrNestedCreation`).

### The Activity

Each run also starts one `Activity` on the source `<namespace>.UseCases`, named `<UseCaseKind> <type name>`, with the
tags `use_case.kind`, `use_case.type`, `use_case.outcome` and, on a failure, `error.type`; its status is `Error`
exactly when the entry's level is Error, so a 4xx leaves it `Unset` (the OpenTelemetry server-span convention). A
consumer run gets one too (N1). The service defaults' tracer listens to the source through
`service-defaults.activity-sources`.

### Where the entry is written

- **The mediators** wrap the handler's task in `LoggingDispatcher` (`UseCaseLog.RunAsync`), the `IDispatcher`
  `AddDispatcher()` registers around the mediator's own `Dispatcher`, which stays as ADR-0028 has it: the logger and
  `TimeProvider` come by constructor, and the registration falls back to no logger and the system's clock where the
  container has neither. `ConsumerEntry` is marked `[ResolvesAtRunTime]`: Wolverine's generated code creates it from
  the message's runtime, outside the container, so its clock comes from the runtime's services. A `TResult` that is a
  closed `Result<,>` is read through its `IsSuccess` and `Error`; with `backend.result-style.union`, a `Result<T>` is
  read by the case it holds, and the old `Result<T, ApiError>` a moved handler may still return (ADR-0016 C5) as
  before. Without `backend.result-style` every result is a success (ADR-0006: the branch renders valid code for an
  errors option that has no pack yet).
- **Wolverine's consumers**: `options.LogConsumers()` (`src/BuildingBlocks/Messaging/Wiring/ConsumerLogging.cs`), called
  by the host's and the edge's messaging, adds a handler policy that wraps the code Wolverine generates for every chain
  with a `*Consumer` handler, the discovery rule of the host's messaging, in a `ConsumerEntry`. A request's chain has no
  `*Consumer`, so with `backend.mediator.wolverine` a request is logged once, by the dispatcher. The wrap is generated
  code, not a Wolverine middleware: Wolverine generates a middleware's exception method as a catch that handles the
  exception, which would stop the retries, and places it around the code that starts the run. The generated code
  tells the run it threw from an exception filter that never catches, so the exception reaches Wolverine untouched and
  every retry is a run with its own entry. Where Wolverine combines several consumers of one event into one handler
  (its 6.x default, removed in 7.0), they share one run and one entry, named after all of them (accepted by the owner,
  2026-12-26: running them apart would change retries and delivery, not only logging).
- **In process** (`backend.bus.transport.none`): `IntegrationEventConsumers.DeliverAsync` runs each consumer's handler
  through `UseCaseLog.RunConsumerAsync`, inside the consumer's scope; a failure still fails the delivery, so the outbox
  keeps the message.

Two infrastructure entries held what the caller sent and no longer do. The host's own entry for a failed guard names
the parameter, not the guard's message ("…; got -1"); the caller still reads that in the answer. Wolverine's entry for
a request whose handler throws (`Invocation of {Message} failed!`) holds the whole request and any exception, a mapped
one included, so `DiscoverRequestHandlers()` switches it off for command and query handlers (`FailureLogLevel` is
`LogLevel.None`, which every log provider drops): the dispatcher logs them. The others are left as they are:
Wolverine's entry for a consumer's failed message, which names the event's type and id, and the outbox's
`LogDeliveryFailed` still log the exception a second time, as infrastructure, not as a use case.

### No personal data (owner decision 4, N3)

- **One classification**, `DataTaxonomy.PersonalData`, with `[PersonalData]`, in a new project
  `src/DataClassification` (namespace `<namespace>.DataClassification`), referenced wherever the kernel is (N3: the
  kernel stays dependency-free). It was `src/Compliance` until 2026-12-27 (owner, #1093), in no release: a namespace
  `<namespace>.Compliance` hides an alias `Compliance` that a project gives its own module of that name.
  Positional records take `[property: PersonalData]`. The generated members that hold personal data carry it:
  `EmailMessage.To` and `SmtpCredentials.UserName` (email smtp) and `CurrentUser.Name` (base, `/me`).
- **A classified member stays out of its type's text** (owner, 2026-12-26): `ToString()` of `EmailMessage`,
  `CurrentUser` and `SmtpCredentials` leaves it out, since the redaction sees members, not a text already made. No rule
  checks a project's own types.
- **Erased in every environment.** `AddServiceDefaults()` enables redaction on logging and gives the classification the
  `ErasingRedactor`, with no environment branch.
- **The redaction-aware logging generator.** A classification on a `[LoggerMessage]` parameter or on a
  `[LogProperties]` member takes effect only with `Microsoft.Extensions.Telemetry.Abstractions`' generator, which
  replaces the default one in every project that references the package and in every project that references one of
  them. The root `Directory.Build.props` references it in every project but the AppHost, the kernel, the
  classifications, the contracts and the domains, none of which logs.

### Gates

- Both mediators: `UseCasesAreLoggedOnce`, an architecture rule that sends its own requests through the real
  dispatcher (on Wolverine started in process for `wolverine`) and checks one entry at its level and one Activity per
  request, with the name, `use_case.kind`, `use_case.outcome`, `error.type` and status its outcome has, that an
  exception reaches the caller as itself, attached only at Error, that no entry of any logger holds the request itself,
  and that every exception of
  `use-cases.exception-status-probes` logs at its status's level, with its type as `ErrorCode`, with a
  `Status` and not attached.
- `backend.bus.library.wolverine`: `ConsumersAreLoggedOnce`, which starts Wolverine in process with a consumer of its
  own and the host's `LogConsumers()`, and checks one entry and one Activity per run, with the same metadata, the
  exception attached and Wolverine's retry intact; with `backend.mediator.wolverine`, that a request is logged once.
  Because the probe calls `LogConsumers()` itself, the rule also parses `src/` and fails on every configuration (each
  `UseWolverine` or `AddWolverine` call) that does not call it, itself or in a method of its file. A configuration that
  can run no consumer is left out (#1097): one that turns conventional discovery off and includes no type, no assembly
  and no handler, itself or in a method under `src/` it hands its options to.
- The base: `PersonalDataIsErasedFromLogs`, which logs a `[PersonalData]` parameter and a `[LogProperties]` member
  through a host built with `AddServiceDefaults()`, in Development and in Production, and fails when either value
  remains.
- `backend.bus.transport.none` adds no gate: `IntegrationEventConsumers` delivers only to consumers in an Application
  assembly, and a freshly generated project has no module to put a probe in; its existing ci-step gate keeps delivery
  covered, and the generator's own tests cover the entry (`UseCaseLoggingTests`).

### The placeholder rule (owner decision 2)

The base's architecture rule `LogPlaceholdersNameNoPersonalData` fails a `[LoggerMessage]` under `src/` with a
placeholder that names personal data or a credential: `{Email}`, `{Name}`, `{Address}`, `{Ip}`, `{UserName}`, `{Phone}`,
`{FirstName}`, `{LastName}`, `{Password}`, `{Token}`; case-insensitive; whole names only, so `{QueueName}` is allowed.
It does so whether or not the parameter carries `[PersonalData]`. Code a tool writes is exempt, and a message held in a
constant is not read. Existing projects may not meet the rule, so it is report-only until 0.15.0 (ADR-0021); what fabric
generates meets it from the start.

## Consequences

- A handler or consumer no longer logs its own start, end, duration, outcome or failure, and never catches an
  exception to log and rethrow it; what a module still logs is a business event, through `[LoggerMessage]`, with
  `[PersonalData]` on what names a person.
- Every project gains `src/DataClassification` and the four `Microsoft.Extensions.Compliance`/`Telemetry` packages, and
  every project that logs gets the extended logging generator, with its own diagnostics.
- A Domain does not mark members `[PersonalData]` for now (owner, 2026-12-26): that needs a reference to
  `src/DataClassification`, which the domain-purity rules of the module styles refuse. Contracts and DTOs classify.
- The hand-rolled dispatcher now looks its handler up inside the logged run, so a request without a registered handler
  fails as a faulted task when it is awaited, not as an exception thrown by `SendAsync` or `QueryAsync` itself.
- A consumer that throws is logged at Error twice where Wolverine or the outbox also logs the failure, once as the use
  case and once as infrastructure.
