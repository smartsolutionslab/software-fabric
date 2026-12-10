# Database: PostgreSQL

**Status:** Accepted (generated)

## Decision

PostgreSQL, run by Aspire as a container with a data volume in development (`postgres` resource, `database` database). The host receives the connection string through Aspire's reference; EF Core uses Npgsql.

A host opens every connection to its database from one `NpgsqlDataSource`, `DatabaseDataSource.For(connectionString)` in `src/BuildingBlocks/Persistence`: EF Core, and wherever the project has them the outbox, the event store, the vector index and the read connection, share its one pool. Each building its own would hold a pool apiece, up to Maximum Pool Size (100) connections each against the one server, per replica. The data source's connections are named after the host's assembly (`application_name` in `pg_stat_activity`) unless the connection string names them, and it lives as long as the process. dotnet ef's design-time factory, which never connects, keeps the connection string.

## Consequences

- Use PostgreSQL features freely (jsonb, arrays, citext) where they earn their keep; this project does not pretend to be database-neutral.
