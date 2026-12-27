{{~ union = project["backend.result-style"] == "union" ~}}
## Errors: Result values

- Handlers return {{ if union }}`Result<T>`{{ else }}`Result<TValue, TError>`{{ end }} (`src/Kernel`). Return a failure for anything a caller should expect; throw only for bugs and broken infrastructure.
- `ApiError` (code, message, `HttpStatusCode`) is what callers see, and it belongs to the module's Application project: each error has a stable `Code` (`billing.invoice-not-found`) and the right status.
- A rule the domain enforces fails with a `DomainError` (code and message, no HTTP) from the Domain project; the Application maps it with `ApiError.From(error, status)`, choosing the status there. {{ if union }}`if (paid is DomainError error) return ApiError.From(error, HttpStatusCode.Conflict);` passes it on.{{ else }}`Result.MapError(...)` does it in one call.{{ end }}
- An operation that succeeds with nothing to return yields `Unit.Value`{{ if union }}: a command returns `Result<Unit>`, and its endpoint answers `204` with `.ToNoContentHttpResult()`{{ end }}.
- A result is a union of {{ if union }}the value and the error{{ else }}`SuccessOutcome<TValue>` and `FailureOutcome<TError>`{{ end }}; a `switch` on it that misses a case does not compile. A closed set of a module's errors is a union too, `public union InvoiceError(` with `InvoiceAlreadyPaid,` and `InvoiceOverdue);` on the two lines below it, one case per line, mapped with a `switch` without a discard arm, so a new error fails the build until it is handled.
- Endpoints end with `.ToHttpResult()`{{ if union }} (`.ToCreatedHttpResult(location)` for a create, `.ToNoContentHttpResult()` for a command that returns nothing), and answer an error they find themselves with `error.ToProblem()`{{ end }}; do not build problem details by hand. Where the use case answers a value object, the endpoint answers its value: `.ToHttpResult(id => id.Value)`, `.ToCreatedHttpResult(id => id.Value, Location)`.
- A request the host cannot read or bind (a malformed or empty id, a page size out of range, a body that is not JSON) answers `400` problem details with the code `invalid-argument`, in every environment; never write that check or answer in an endpoint.
{{~ if project["backend.guards"] == "ensure-that" ~}}
- A guard or value-object factory that rejects a caller's input uses `Ensure.That`, whose failures throw `GuardException`; the host answers it with `400` problem details, code `invalid-argument`. That is a backstop for preconditions, not a way to report errors: a failure a caller should expect is a `Result`.
- A plain `ArgumentException` (thrown by hand or by a library) is a bug and answers `500` without details, like every other exception. Do not throw one for bad input.
{{~ else ~}}
- With the BCL guards a failed precondition is indistinguishable from a bug and answers `500` without details, like every other exception. A failure a caller should see as `4xx` is a `Result`.
{{~ end ~}}
