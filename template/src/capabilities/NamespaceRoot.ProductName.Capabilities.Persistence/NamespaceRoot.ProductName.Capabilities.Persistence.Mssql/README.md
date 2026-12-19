# Persistence (SQL Server)

`Capabilities.Persistence.Mssql` owns what the kernel's persistence core delegates to the database
provider: the migration lock, the schema guard, the short-id generator, the case-insensitive search
and the outbox statistics dialect, all in SQL Server terms.

### What is inside

- `SqlServerMigrationLock` - one migration of a schema at a time, whatever service runs it.
- `SqlServerSchemaGuard` - the schema belongs to the service that names it, and the service refuses
  to start on a schema another service owns.
- `SqlServerShortIdGenerator<TContext>` - the short id an entity gets from the database.
- `SqlServerCaseInsensitiveSearch` - the case-insensitive search the specifications ask for, with
  the collation the provider needs.
- `SqlServerOutboxStatsDialect` - the outbox statistics in the provider's SQL.
- `SqlServerErrors` / `SqlServerErrorClassifier` - the provider's error codes and `IDbErrorClassifier`
  implementation, so the kernel does not read them itself.
- `SqlServerPersistence` - provider name, design-time connection string, `UseSqlServerDatabase`,
  `DescribeTarget`, `EnsureExclusiveSchema` and `AddSqlServerPersistence<TContext>()`.

What is deliberately not here: the generic `DbContextBase` and `MigrationRunner`, which stay
provider-neutral in `NamespaceRoot.ProductName.Common.Infrastructure` and depend only on
`Capabilities.Persistence.Abstractions`.

---

Part of [DotNetSolutionKit](https://dotskit.sawking.tech/), MIT License, Copyright (c) 2025 Vladimir Savkin.
