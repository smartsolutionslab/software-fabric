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

A `default` result holds neither case: nobody set it. The body of the union refuses to match one: `result is ApiError`, `is not ApiError`, a pattern on the value's type and a `switch` throw `InvalidOperationException`, "The result was never set". A result made from a null value or error holds neither case either and is refused the same way. Without that, `is ApiError` answered false and the code went on as after a success, which hid every substitute a test had forgotten to tell what to answer. `HasValue` and `TryGetValue` are there for the compiler, which matches patterns with them; write the pattern.

## Consequences

- A handler names only what it returns, and the error type appears once, in `Result<T>`.
- A `switch` on a result that misses a case does not compile (CS8509).
- A value-type success boxes: `Result<Guid>`, which every create returns, allocates once per request (accepted by the owner, ADR-0022 of the generator).
- A result nobody set throws where it is matched or serialized; only patterns that ask for no case answer for it, on a `Result<T>`: `is null` and `is { }` are true, `is not null` is false. Until fabric 0.14.0, `IsSuccess` and `IsFailure` of a `Result<T, TError>` still answer false and true for one, as in `typed-outcomes`, and reading its `Error` or `Value` throws.
- A test asserts on the case a result holds, its `Value`, an `object?`.
- Until fabric 0.14.0, the old `typed-outcomes` API stays for a project moved to the union, so that its code can be rewritten step by step: `src/Kernel/ResultTransition.cs`, `src/BuildingBlocks/Http/Wiring/ResultTransitionHttpExtensions.cs`, with gRPC `src/BuildingBlocks/Grpc/Wiring/ResultTransitionGrpcExtensions.cs`, and the members of `Result<T, TError>`, which is a `[Union]` struct written by hand for that long, with a typed `Value`; from 0.14.0 on it is a union declaration like `Result<T>`. New code uses none of it. The `Value` of a `Result<T>` is the union's own, an `object?`.
- Code moved from `typed-outcomes`: `Success(x)` and `Failure(e)` now return `x` and `e` themselves, not an outcome. As an argument of a method or constructor with several overloads, such a call may choose another one than before: `: this(Success(answer))` can call the same constructor again (CS0516), and an overload for `object` or for the value is taken without a compile error. Look at these calls after the change, and cast to say which is meant: `(Result<InvoiceDto>)invoice`.
- `OldResultApiIsReplaced` lists the old uses in the modules' compiled code, a handler's `Result<T, ApiError>` among them, without failing until fabric 0.14.0, which removes the API. It names the type that holds each, not a line; a use only inside an expression tree is not counted. It reads no tests: there the compiler names them once the API is gone. `HandlersReturnResults` accepts a `Result<T, ApiError>` for that long.
- The option is experimental until the nightly matrix passes every combination containing it, coverage included.
