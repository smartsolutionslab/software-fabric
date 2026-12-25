# ADR-0031: Strongly typed identities are named …Identifier

**Status:** Accepted (owner, 2026-12-09, on #931: the proposal accepted as written). "As built" records how the packs
implement it.
**Date:** 2026-12-24

## Context

Generated identities were named `<Thing>Id`: `SampleId`, `DashboardId`, and `IAggregateId` for the interface an
event-sourced aggregate's identity implements. `Id` is also what a raw value is called: the property an entity is found
by, a DTO's `Guid Id`, a route's `{id}`, a column. In `SampleId id` and `Guid sampleId` the name does not tell the type
from the value it wraps.

## Decision

A strongly typed identity is named after what it identifies, followed by `Identifier`: `SampleIdentifier`,
`InvoiceIdentifier`, `IAggregateIdentifier`. It reads as a type, not as a raw value.

**Only the types are renamed.** A property or parameter keeps its name (`SampleIdentifier Id`, `InvoiceIdentifier
InvoiceId`), and so do the members of DTOs, commands, queries, domain events and integration events, the routes, the
OpenAPI document and the client generated from it, the columns and the stored events. EF Core maps a property by the
property's name, and a value object is stored and serialised as its value, so no type's name reaches any of them.

## As built

- **The templates.** `SampleId` of the styles `ddd` and `event-sourced`, `IAggregateId` of `event-sourced`, and the
  dashboards module's `DashboardId` (in strict depth it is an `IValueObject<Guid>` too, so the rule below covers it) are
  renamed with every reference, and the agents' rules and pack ADRs use `InvoiceIdentifier`. `InvalidDashboardId` keeps
  its name: it is an error about the member `id`, not an identity. The type parameter `TId` keeps its name too.
- **The rule.** Strict depth, which writes `IValueObject<T>`, ships `IdentitiesAreNamedIdentifier`: no type of a module
  that is an `IValueObject<Guid>` has a name ending in `Id`, nested and generic types included. Light depth has no
  interface to know an identity by, so there the agents' rules say it and nothing checks it. The rule is
  `enforced-from: 0.15.0` (ADR-0021): a project of an earlier release has identities of its own, which one pull request
  need not rename.
- **Rules that know an id by its name.** The packs have one, `NoTenantIds` of `tenancy: none` and `schema-per-tenant`:
  it refuses a member `TenantIdentifier` as it does `TenantId`. No rule of the packs knows a person by its type's name.
  A rule written later that knows an id by a trailing `Id` or `Ids` knows it by `Identifier` or `Identifiers` too.
- **The upgrade.** Where the project did not touch the files, `fabric upgrade` replaces them without a conflict. It
  renames no type of the project's own. An upgrade from before 0.14.0 of a project with typed identities says so in its
  summary (ADR-0016 D1), and names the types of fabric's it renamed.
- **The sample stays removable.** The renamed sample files keep their `sample:` mark (ADR-0029): `fabric remove-sample`
  removes them from a project an older fabric generated once that is upgraded, and a sample removed under the old names
  does not return under the new ones.

## Consequences

- Code of the project's own that names a renamed type does not compile after the upgrade until it uses the new name:
  above all an event-sourced identity, `InvoiceId(Guid Value) : IAggregateId`, which now implements
  `IAggregateIdentifier`. The compiler names each place, and the summary says what each type is called now. No alias
  of the old name is generated: it would keep both names alive in a project that chose neither.
- When a project renames its own identities is its call, but a project with strict depth does it before it takes
  0.15.0, whose rule fails on the ones left.
- Renaming an identity needs no migration and no new event type. A migration that turns up after one means more than the
  type was renamed.
