## Database: PostgreSQL

- Local PostgreSQL comes from Aspire (`dotnet run --project src/AppHost`); never install or point at one by hand.
- Names in the database are snake_case; schemas are per module.
- Open connections only from the host's one data source, `DatabaseDataSource.For(connectionString)`; never build an `NpgsqlDataSource` or an `NpgsqlConnection` from the connection string yourself, or the host holds a pool of its own for it.
- A write PostgreSQL refuses because a concurrent one won (SQLSTATE 40001, 40P01, 55P03) answers `409` with the code `concurrency-conflict`; never catch it yourself. Keep `builder.Services.AddConcurrencyConflictResponses();` and `app.UseExceptionHandler();` in every host's `Program.cs`: the architecture rule `LostConcurrentWritesAnswer409` sends each host requests that throw those errors behind its own middleware and fails otherwise. Classify a PostgreSQL error with `PostgresErrors`, never by walking the exception yourself.
