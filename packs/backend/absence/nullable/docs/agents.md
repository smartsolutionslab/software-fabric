## Absence: nullable references

- A value that may be absent is a `T?`, and the compiler makes its readers check: `if (await store.FindAsync(id, cancellationToken) is not { } invoice) return ...;`. The architecture rule `AbsenceIsANullableReference` fails the build on an `Option<T>` declared or named under `src/`.
- Say what the absence means before you write it:

  | What "absent" means | How it is written |
  | --- | --- |
  | Technically missing: a lookup found nothing, an optional input, a nullable column | `T?`, read with `is not { } x` |
  | A state of the domain (pending or accepted, open or closed) | a type per state, or a union of them, never optional fields |
  | "Not given" differs from "given as null" (agent tool arguments, PATCH) | a small type of its own, only there |

- The Domain may hold a `T?` for an attribute that is truly optional (a middle name). A lifecycle is never a set of nullable fields: an assignment that is pending or accepted is two types, not one with an `AcceptedAt?` and an `AcceptedBy?`.
- Never write the null-forgiving operator `!` under `src/`, not `value!`, `null!` or `default!`: it switches the compiler's check off. Check the value (`is not { } value`, `?? throw new InvalidOperationException("what was expected")`), or make the member `required`. The architecture rule `NoNullForgivingOperatorInSrc` names each one; tests may use it.
- No value stands for "none": not `Guid.Empty` for "no caller", not `""` for "no name". Keep the `T?` and handle its absence where it is read. The architecture rule `NoSentinelStandsForAbsence` names a `?? Guid.Empty`, `?? string.Empty` or `?? ""`, the same written as `??=` or as `?:` on a null check (`name is null ? "" : name`), and a `Guid.Empty` used anywhere but in a comparison (`==`, `!=`, `Equals` or `CompareTo`, as the receiver or an argument), which is how a guard refuses it; parentheses or a cast around it hide nothing. It does not see other sentinels (`-1`, `"none"`, `DateTime.MinValue`); do not write those either.
