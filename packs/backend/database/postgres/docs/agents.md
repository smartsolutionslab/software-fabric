## Database: PostgreSQL

- Local PostgreSQL comes from Aspire (`dotnet run --project src/AppHost`); never install or point at one by hand.
- Names in the database are snake_case; schemas are per module.
- Open connections only from the host's one data source, `DatabaseDataSource.For(connectionString)`; never build an `NpgsqlDataSource` or an `NpgsqlConnection` from the connection string yourself, or the host holds a pool of its own for it.
