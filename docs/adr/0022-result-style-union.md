# ADR-0022: Result style `union`, where `Result<T>` is a C# 15 union declaration

**Status:** Accepted (owner, 2026-12-09, on #919): the proposal is accepted as written. Three points the proposal
leaves open (O1 to O3, below) are not decided here; they wait on the owner, and the option's packs are not written
until they are.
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

## Open: decided by the owner before the packs are written

These are open in the proposal (#919, "Open in the ADR"). This ADR does not decide them. They are on #919 as
`needs:decision`, and the answers are added here as an amendment before the packs that depend on them change.

- **O1. What `Unit` becomes for a command that returns nothing.** `Result<T>` needs a `T`; today's
  `Unit` (`readonly record struct Unit { Value }`) would make it `Result<Unit>`.
- **O2. `Result<int>` boxes the value.** A union declaration stores its value as `object`, so every value-type
  success boxes, `Result<Guid>` among them, which every create returns. The question is whether to accept it or to
  require non-boxing members, as `typed-outcomes` has.
- **O3. Whether compiler-generated unions avoid #817's `InvalidProgramException` under coverage.** This is a fact to
  establish, not a choice. The nightly matrix must prove it, coverage included, before the option is `supported`.

## Consequences

- A handler names only what it returns, and the error type appears once, in `Result<T>`. The 80 spelled-out
  `Result<X, Y>.Success/Failure` and most of the 350 hand unwraps go.
- A missing case is a build error wherever a result is switched on, as with `typed-outcomes`.
- The Kernel loses `SuccessOutcome`, `FailureOutcome`, `Outcome` and the `IUnionMembers` plumbing for this option.
- Some code has to change: `typed-outcomes` and `minimal` projects keep their option, and moving to `union` rewrites every
  result in a project. Whether `fabric change` offers the move is not part of this decision.
- Until O1 and O2 are answered, the option has no pack, and `backend.result-style: union` is not in the catalog.
