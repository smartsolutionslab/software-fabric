## Result style: union

- `Result<T>` (`src/Kernel`) is a union of the value and an `ApiError`; a Domain method's is `Result<T, TError>`, a union of the value and a `DomainError` (or a module's union of them). There is no wrapper for either case, and a handler's signature names no error type.
- Return either case as it is and let it convert: `return invoice.ToDto();`, `return InvoiceFailures.NotFound(id);`. A command that returns nothing returns `Result<Unit>` with `return Unit.Value;`.
- Pass a failure on with a pattern: `if (paid is DomainError error) return InvoiceFailures.From(error);`, `if (found is ApiError error) return error;`.
- To branch on a result, `switch` on its cases: `result switch { InvoiceDto dto => ..., ApiError error => ... }`; leaving one out does not compile (CS8509). Never add a discard arm (`_ =>`) to such a switch: it hides the case the compiler would name. Where the value's type could hold an error too (`object`, a type parameter), put the `ApiError` arm first, or the error is taken for a value.
- A module's errors are sealed records, grouped in a static class:
  - Application: `<Name>Failures`, returning `ApiError`: `public static ApiError NotFound(InvoiceId id) => new InvoiceNotFound(id);`. It also maps the domain's errors: `public static ApiError From(DomainError error) => error switch { InvoiceAlreadyPaid => ApiError.From(error, HttpStatusCode.Conflict), ... };`.
  - Domain: `<Name>Errors`, returning `DomainError`: `public static DomainError AlreadyPaid(InvoiceId id) => new InvoiceAlreadyPaid(id);`.
- When a domain operation fails in a fixed set of ways, declare them as a union of their records beside them, `public union InvoiceError(` with `InvoiceAlreadyPaid,` and `InvoiceOverdue);` on the two lines below it, one case per line, return `Result<..., InvoiceError>`, and map it in `<Name>Failures.From(InvoiceError error)` with a `switch` that has no discard arm. A new error then fails the build until it is mapped.
- In a test, assert on the case a result holds, its `Value` (an `object?`): that it is of the value's type, or assignable to `ApiError`.
