# ADR-0022: Result style `union`, where `Result<T>` is a C# 15 union declaration

**Status:** Accepted (owner, 2026-12-09, on #919): the proposal is accepted as written. The points it left open were
answered by the owner the same day (#919, amendment below): O1 and O2 are decided, O3 is a fact the nightly matrix
establishes, and the option is delivered in parts (D7). Amended (owner, 2026-12-22, #921): in 0.13.0 only,
`Result<T, TError>` deviates from D2 and D8, see the notes there.
**Date:** 2026-12-09

## Context

`backend.result-style` has two options. `minimal` is a sealed class with `Success`, `Failure` and `Match`.
`typed-outcomes` (#558, #832) is a `readonly struct` that is also a C# 15 union of `SuccessOutcome<TValue>` and
`FailureOutcome<TError>`, so a `switch` on a result that misses a case does not compile (CS8509). Using it still means
writing the outcome wrappers.

Measured in a project generated with `typed-outcomes` (eight modules, #919):

- About 600 signatures name `Result<,>`, 400 of them with `ApiError`.
- A result is switched on 13 times.
- It is unwrapped by hand (`IsFailure` / `IsSuccess`, `.Error`) about 350 times.
- `Result<X, Y>.Success` / `.Failure` is spelled out about 80 times.
- The Kernel needs `SuccessOutcome`, `FailureOutcome`, `Outcome`, the `IUnionMembers` plumbing, a `#pragma`, and the
  implicit operators added for #817, where code coverage rewrote the constrained calls to the union's static abstract
  `Create` members into IL the runtime refused.

At an endpoint it reads:

```csharp
return Result<Unit, ApiError>.Failure(InvoiceFailures.NotFound(id)).ToNoContentHttpResult();
```

## Decision

**D1. A third option, `backend.result-style: union`,** beside `typed-outcomes` and `minimal`. Like them, it is active
only with `backend.errors: result`. It starts `tier: experimental` (ADR-0003): it is generated, and becomes `supported`
only when the nightly matrix passes every combination that contains it, coverage included.

**D2. The result is a union declaration with no wrapper cases.** The Kernel declares two:

```csharp
public union Result<T>(T, ApiError) where T : notnull;                                 // Application and Api
public union Result<T, TError>(T, TError) where T : notnull where TError : notnull;   // Domain
```

`Result<T>` is what a handler, a consumer and an endpoint deal in: its failure is always an `ApiError`, so the error
type is not repeated in 400 signatures. `Result<T, TError>` is the Domain's, whose errors are `DomainError`s or a
module's union of them (ADR-0007), never an `ApiError`.

(Deviation for one release, owner, 2026-12-22, ADR-0016 C5 O1: in 0.13.0, `Result<T, TError>` is a `[Union]` struct
written by hand instead of this declaration, so that code moved from `typed-outcomes` keeps its typed `.Value`. From
0.14.0 on it is the declaration above again. `Result<T>` is this declaration in every release.)

**D3. A case converts into the result implicitly, and is matched as itself.** There is no `Success(...)`, no
`Failure(...)` and no outcome type:

```csharp
if (await invoices.FindAsync(id, cancellationToken) is not { } invoice) return InvoiceFailures.NotFound(id);
return invoice.ToDto();

if (paid is ApiError error) return error;               // passes the failure on into another result type

result switch { InvoiceDto dto => ..., ApiError error => ... }   // a missing case is CS8509
```

**D4. An `ApiError` is a problem answer.** `ApiError.ToProblem()` returns the `ProblemHttpResult` with the error's
status and its `code`, which converts into `Results<..., ProblemHttpResult>`; an endpoint returns
`InvoiceFailures.NotFound(id).ToProblem()`. `ToHttpResult` becomes a generic extension block over `Result<T>` that
switches on `T` and `ApiError`.

**D5. What was verified** with SDK 11.0.100, `LangVersion latest` and `TreatWarningsAsErrors` before the proposal was
accepted: a generic union declaration; implicit conversion from either case; `is ApiError` passing the failure on; an
exhaustive switch without a discard (CS8509 on a missing case); a generic extension block that switches on `ApiError`
and `T`, the shape `ToHttpResult` needs; a union with a body; and `ApiError.ToProblem()` returning a
`ProblemHttpResult` inside `Results<Ok<T>, ProblemHttpResult>`, with the status and `code` in the answer.

**D6. Every pack that reads the result style branches on it** (ADR-0006), and no other pack names the option:

- `backend/errors/result`: `ToHttpResult`, `ToProblem`, `ErrorResponses`;
- the mediator packs;
- `backend/llm/agents/agent-framework`: `DispatcherTool` unwraps results;
- the module-style packs: the Domain's results;
- the architecture rules on results;
- every `agents-md` section that shows a result.

## Amendment (owner, 2026-12-09): what the proposal left open

The proposal named three points open (#919, "Open in the ADR"). The owner answered them on #919 before any pack
changed:

- **O1. A command that returns nothing returns `Result<Unit>`.** `Unit` stays as it is
  (`readonly record struct Unit { Value }`): the handler returns `Unit.Value`, and the endpoint answers `204 No
  Content` through `ToNoContentHttpResult()`, an extension of `Result<Unit>` beside `ToHttpResult`. No third case
  and no non-generic `Result` are added.
- **O2. `Result<Guid>` and `Result<int>` box their value, and that is accepted.** A union declaration stores its case
  as `object`, so every value-type success allocates once, every create's `Result<Guid>` among them. Non-boxing
  members (`IUnionMembers` with `TryGetValue`) are what the proposal removes, and their static abstract `Create` is
  where #817's coverage failure came from.
- **O3. Whether compiler-generated unions avoid #817's `InvalidProgramException` under coverage** is not a choice. The
  nightly matrix establishes it: the option stays `experimental` until every combination containing it passes there,
  coverage included (D1).

**D7. The option is delivered in parts.** The first part adds `backend.result-style: union` as `experimental`, with the
Kernel, `backend/errors/result`, the mediators, the module styles, the base's module use cases (`CanManage`,
`AskTheModel`), the architecture rules on results and every `agents-md` section that shows a result. The packs it
does not branch yet (`backend/llm/agents/agent-framework`, `backend/mcp/server`, `backend/api-protocols/grpc`,
`frontend/dashboards/user-editable`, `frontend/dashboards/generative`, `frontend/agent-ui/ag-ui`) are refused beside it
by catalog conflicts on the option, one per choice, each removed by the follow-up issue that branches its pack.
All six follow-ups have landed (#973, #974, #976, #977, #978, and #1004 for generative dashboards): the option has
no conflict left and is fully delivered. It stays `experimental` until the nightly matrix passes it (O3).

A conflict rather than an `#error` in each pack: both fail loudly (ADR-0006, rule 2), but an `#error` fails only when the
generated project builds, and the pairwise matrix would keep generating such combinations. With the packs as they are,
ten of its twelve combinations containing `union` combine it with one of them, so the nightly run would fail on them
and hold up every other option whose pairs they cover. A conflict refuses the choice set at generation, naming it, and
keeps those pairs out of the matrix until they can pass.

**D8. What part one renders.** The Kernel declares the two unions, each in a file of its own (`Result.cs` and
`Result{T,TError}.cs`, SA1649), and keeps `ApiError`, `ApiError.From`, `DomainFailure`, `DomainError` and `Unit`;
there is no `Outcome`, `SuccessOutcome`, `FailureOutcome` or `using static`. `ToHttpResult` and `ToCreatedHttpResult`
are an extension block over `Result<T>`, `ToNoContentHttpResult` one over `Result<Unit>` and `ToProblem` one over
`ApiError` (`src/BuildingBlocks/Http/Wiring/ResultHttpExtensions.cs`). The rule `HandlersReturnResults` accepts
`Result<T>` and names a handler that returns the Domain's `Result<T, TError>` instead. The DDD style's
`DomainErrorsCarryNoHttp` counts a Domain method that returns `Result<T>` as returning an `ApiError`, which that union
holds although no type argument names it. A test reads a result's case from its `Value`, the union's `object?`:
`created.Value.ShouldBeOfType<Guid>()`. (In 0.13.0 only, the `Value` of the Domain's `Result<T, TError>` is the
success's, typed, and throws on a failure: ADR-0016 C5 O1. A test reads that failure from `Error`, or with `is`.) The
mediator packs (hand-rolled and Wolverine) are generic in a request's result, `ICommand<TResult>` and
`IQuery<TResult>`, and name no result type, so they render the same for every result style and need no branch.

## Consequences

- A handler names only what it returns, and the error type appears once, in `Result<T>`. The 80 spelled-out
  `Result<X, Y>.Success/Failure` and most of the 350 hand unwraps go.
- A missing case is a build error wherever a result is switched on, as with `typed-outcomes`.
- The Kernel loses `SuccessOutcome`, `FailureOutcome`, `Outcome` and the `IUnionMembers` plumbing for this option.
- Some code has to change: `typed-outcomes` and `minimal` projects keep their option, and moving to `union` rewrites every
  result in a project. Whether `fabric change` offers the move is not part of this decision.
- A value-type success allocates (O2).
- Until the follow-ups of D7 landed, `union` could not be combined with agent-framework, the MCP server, gRPC, the
  dashboards or AG-UI. Since #1004 it combines with every choice.
