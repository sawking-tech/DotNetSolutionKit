# Capabilities

One directory per capability family, with a module for each flag that brings external integrations
or provider-specific code:

- `Capabilities.Persistence.Abstractions` — shared persistence contracts (`IDbErrorClassifier`,
  `IMigrationLock`, `IShortIdGenerator`, `IOutboxStatsDialect`, `MigrationLockKey`).
- `Capabilities.Persistence.Postgres` / `Capabilities.Persistence.Mssql` — relational database
  providers for `--database`.
- `Capabilities.Persistence.Mongo` — document storage for `--mongodb`.
- `Capabilities.Persistence.S3` (`.Abstractions`) — object storage for `--storage`.
- `Capabilities.Analytics.ClickHouse` (`.Abstractions`) — analytics storage for `--clickhouse`.
- `Capabilities.Messaging.RabbitMQ` — message bus and transactional outbox for `--messaging`.
- `Capabilities.Messaging.Notifications` (`.Abstractions`) — email delivery for `--notify email`.
- `Capabilities.Background.Hangfire` — background jobs for `--hangfire`.
- `Capabilities.Security.CredentialStore` (`.Abstractions`) — secret stores for `--infisical` /
  `--vault`.

Every module has the same skeleton as `src/framework`: its directory, the project named after it,
`.Abstractions` for contracts crossing the module boundary, `.Tests` when there is something to
test, a `README.md` when it owns a mechanism, and the versions it needs in
`src/package-versions/<module>.props`. A service references only the capabilities it uses, so it
carries only their packages. The folder is here even with none of them, so the build of an image
and its tag can count on it.
