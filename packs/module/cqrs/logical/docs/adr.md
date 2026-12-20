# CQRS: logical

**Status:** Accepted (generated)

## Decision

Writes and reads are separate use cases — commands under `Commands/`, queries under `Queries/` in the Application project — over the same database. A command changes state through the domain model and returns at most an identifier; a query reads with projections straight to DTOs and never loads an aggregate to change it.

A model becomes a DTO through extension methods: `To<Name>Dto()` in a `<Model>Mappings` static class beside the DTO, and, for an EF `Select`, `To<Name>DtoExpression()` returning an `Expression<Func<Model, Dto>>`, because EF cannot translate a method call to SQL. Handlers never build a DTO themselves; an architecture rule reads each handler's compiled code, its lambdas and state machines included, and fails the build when it constructs a `*Dto`.

No other type builds a DTO either: an endpoint, a consumer or an infrastructure adapter calls the mapping (the generator's ADR-0027). A second rule, `<Module>OnlyMappingsBuildDtos`, reads every type of the module outside its `*Mappings` classes the same way; it is report-only until fabric 0.13.0 (the generator's ADR-0021), since a project's own endpoints and adapters may build DTOs today, and the handlers' rule stays enforced beside it until then.

No separate read store; that is the physical variant.

## Consequences

- Queries can be optimised (projections, no tracking) without touching the write model.
- Every handler that returns the same DTO uses the same mapping, so copies cannot drift apart.
- The handlers' rule recognises a DTO by its name (`*Dto`) and looks only at code inside the handler type; a DTO built by another class the handler calls is that class's finding under the wider rule.
- A DTO's own constructors are not building one: a record copies itself for `with` and calls the constructor of the record it derives from.
- A struct DTO that is zero-initialised or built with an object initializer without a constructor call (`new TotalDto { Total = 1 }` on a struct with no constructor) is not seen: that compiles to `initobj`, which Release async state machines also emit to clear hoisted fields, so it cannot tell construction from cleanup. Give a struct DTO a constructor, or make it a record class.
