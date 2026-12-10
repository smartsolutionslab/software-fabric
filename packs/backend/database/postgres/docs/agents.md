## Database: PostgreSQL

- Local PostgreSQL comes from Aspire (`dotnet run --project src/AppHost`); never install or point at one by hand.
- Names in the database are snake_case; schemas are per module.
- To serialise work on one key across hosts (a person, an import), hold a PostgreSQL advisory lock in the transaction that does the work: `await context.Database.HoldAdvisoryLockAsync("<module>.<what>:<id>", timeout, cancellationToken)` (`src/BuildingBlocks/Persistence/AdvisoryLocks.cs`) after `BeginTransactionAsync`. The lock ends with the transaction; a wait past the timeout throws lock_not_available (55P03). Never write `pg_advisory_lock` or `lock_timeout` SQL yourself, least of all by concatenating a key into it.
- Open connections only from the host's one data source, `DatabaseDataSource.For(connectionString)`; never build an `NpgsqlDataSource` or an `NpgsqlConnection` from the connection string yourself, or the host holds a pool of its own for it.
