# Result style: union

**Status:** Accepted (generated)

## Decision

A result is a C# 15 union declaration with no wrapper cases. The Kernel declares two:

```csharp
// Application and Api
public union Result<T>(
    T,
    ApiError)
    where T : notnull { ... }

// Domain
public union Result<T, TError>(
    T,
    TError)
    where T : notnull
    where TError : notnull { ... }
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

A `default` result holds neither case: nobody set it. The body of each union refuses to match one: `result is ApiError`, `is not ApiError`, a pattern on the value's type and a `switch` throw `InvalidOperationException`, "The result was never set". A result made from a null value or error holds neither case either and is refused the same way. Without that, `is ApiError` answered false and the code went on as after a success, which hid every substitute a test had forgotten to tell what to answer. `HasValue` and `TryGetValue` are there for the compiler, which matches patterns with them; write the pattern.

## Consequences

- A handler names only what it returns, and the error type appears once, in `Result<T>`.
- A `switch` on a result that misses a case does not compile (CS8509).
- A value-type success boxes: `Result<Guid>`, which every create returns, allocates once per request (accepted by the owner, ADR-0022 of the generator).
- A result nobody set throws where it is matched or serialized; only patterns that ask for no case answer for it: `is null` and `is { }` are true, `is not null` is false.
- A test asserts on the case a result holds, its `Value`, an `object?`.
- The option is experimental until the nightly matrix passes every combination containing it, coverage included.
