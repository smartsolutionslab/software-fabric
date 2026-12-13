# Database: PostgreSQL

**Status:** Accepted (generated)

## Decision

PostgreSQL, run by Aspire as a container with a data volume in development (`postgres` resource, `database` database). The host receives the connection string through Aspire's reference; EF Core uses Npgsql.

A host opens every connection to its database from one `NpgsqlDataSource`, `DatabaseDataSource.For(connectionString)` in `src/BuildingBlocks/Persistence`: EF Core, and wherever the project has them the outbox, the event store, the vector index and the read connection, share its one pool. Each building its own would hold a pool apiece, up to Maximum Pool Size (100) connections each against the one server, per replica. The data source's connections are named after the host's assembly (`application_name` in `pg_stat_activity`) unless the connection string names them, and it lives as long as the process. dotnet ef's design-time factory, which never connects, keeps the connection string.

PostgreSQL's errors are classified once, in `PostgresErrors` (`src/BuildingBlocks/Persistence`), by SQLSTATE, searched through every inner exception, since EF Core, Marten and Wolverine each wrap the provider's exception their own way. A write PostgreSQL refused because a concurrent one won, `40001` (serialization failure), `40P01` (deadlock) or `55P03` (lock not available), answers `409` problem details with the code `concurrency-conflict` (`ConcurrencyConflictExceptionHandler`, nested in `src/BuildingBlocks/Persistence/Wiring/ConcurrencyConflictResponses.cs`) instead of `500`: the refused write changed nothing, and sending it again may succeed, unlike `already-exists`. Nothing from the exception reaches the caller. The architecture rule `LostConcurrentWritesAnswer409` starts each host's web server and nothing else, in Development and in Production, sends it requests that throw each of the three errors, bare and wrapped, behind the host's whole pipeline, and fails unless the answer is `409` with that code: a host that drops the registration or the exception handler middleware fails it.

## Consequences

- Use PostgreSQL features freely (jsonb, arrays, citext) where they earn their keep; this project does not pretend to be database-neutral.
