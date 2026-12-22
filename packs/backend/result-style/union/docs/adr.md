# Result style: union

**Status:** Accepted (generated)

## Decision

A result is a C# 15 union declaration with no wrapper cases. The Kernel declares two:

```csharp
// Application and Api
public union Result<T>(
    T,
    ApiError)
    where T : notnull;

// Domain
public union Result<T, TError>(
    T,
    TError)
    where T : notnull
    where TError : notnull;
```

`Result<T>` is what a handler, a consumer and an endpoint deal in: its failure is always an `ApiError`, so the error type is not repeated in every signature. `Result<T, TError>` is the Domain's, whose errors are `DomainError`s or a module's union of them, never an `ApiError`.

A case converts into the result implicitly and is matched as itself. There is no `Success(...)`, no `Failure(...)` and no outcome type:

```csharp
if (await invoices.FindAsync(id, cancellationToken) is not { } invoice) return InvoiceFailures.NotFound(id);
return invoice.ToDto();

if (paid is DomainError error) return ApiError.From(error, HttpStatusCode.Conflict);   // passes the failure on

result switch { InvoiceDto dto => ..., ApiError error => ... }                         // a missing case is CS8509
```

A command that returns nothing returns `Result<Unit>` and `Unit.Value`; its endpoint answers `204` through `ToNoContentHttpResult()`. An `ApiError` is a problem answer: `error.ToProblem()` is the `ProblemHttpResult` with its status and `code`, which converts into `Results<..., ProblemHttpResult>`.

Errors are sealed records deriving from the abstract `ApiError(Code, Message, Status)`. A union declaration's case is an `object`, so an error converts into a result whatever record it is: a module's `<Name>Failures` factories may return the base or the record.

## Consequences

- A handler names only what it returns, and the error type appears once, in `Result<T>`.
- A `switch` on a result that misses a case does not compile (CS8509).
- A value-type success boxes: `Result<Guid>`, which every create returns, allocates once per request (accepted by the owner, ADR-0022 of the generator).
- A test asserts on the case a result holds, its `Value`, an `object?`.
- `src/Kernel/ResultTransition.cs` keeps part of the old `typed-outcomes` API, so that a project moved to the union can be rewritten step by step. It is removed in fabric 0.14.0, and new code uses none of it. A result's `Value` is the union's own, an `object?`, not the typed one of `typed-outcomes`.
- The option is experimental until the nightly matrix passes every combination containing it, coverage included.
