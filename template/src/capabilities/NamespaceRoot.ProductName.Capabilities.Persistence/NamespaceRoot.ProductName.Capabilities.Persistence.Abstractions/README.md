# Capabilities.Persistence.Abstractions

The persistence contracts shared by `Common.Infrastructure`, the database provider modules
(`Capabilities.Persistence.Postgres`, `Capabilities.Persistence.Mssql`), and the capabilities that
need provider-specific behavior without referencing a database driver directly:

- `IDbErrorClassifier` — classifies provider exceptions (for example, unique constraint violations)
  so `DbContextBase` can translate them without referencing Npgsql or Microsoft.Data.SqlClient.
- `IMigrationLock` — acquires and releases a session-scoped advisory lock around EF Core migrations
  on a dedicated connection.
- `IShortIdGenerator` — reads the next value from a database sequence for human-readable
  identifiers before the entity is created.
- `IOutboxStatsDialect` — provides the SQL and parameters for querying transactional outbox totals
  and recent samples in the active database dialect.
- `MigrationLockKey` — hashes a scope name into a stable 64-bit advisory-lock key shared by all
  replicas of a service.

This project references no external packages and carries no `.Tests` project of its own: it holds
only contract interfaces and the deterministic `MigrationLockKey` helper, which are exercised by the
persistence provider test suites (`Capabilities.Persistence.Postgres.Tests`,
`Capabilities.Persistence.Mssql.Tests`) and `Common.Tests`.
