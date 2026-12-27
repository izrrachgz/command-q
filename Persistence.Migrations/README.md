# CommandQ.Persistence.Migrations

Shared SQL migrator for PostgreSQL, SQL Server, MySQL and SQLite. Applications own SQL scripts and startup policy. Register a stable database owner, connection factory and history table.

```csharp
services.AddCommandQMigrations("Back", provider => new MigrationConnection(engine, connectionString))
    .AddEmbeddedScripts<ApplicationMigrationAssembly>()
    .UseHistoryTable("CommandQMigrationRecord");

await services.RunMigrationsAsync("Back", cancellationToken);
```

Scripts are embedded under `Migrations/{DatabaseEngine}/migration-N.sql`, numbered consecutively from 1. The migrator owns the history and database ownership marker. Scripts must leave transaction ownership to the engine. History includes SHA-256 checksums (normalized line endings), execution UTC, elapsed milliseconds, state and schema metadata checksum. A verified current database can be checked with `VerifyMigrationsAsync`.

Use dedicated databases for every owner, including distinct Jobs consumers. An existing database with application tables and no owner marker is rejected. For prerelease stores, provision a new empty database before running rewritten baselines. The migrator uses database-level locking and a non-pooled connection. It propagates caller cancellation and reuses the Persistence bounded rollback cleanup on failures. SQL Server, PostgreSQL and SQLite use transactions; MySQL records incomplete attempts durably because its DDL may implicitly commit. Recover or rebuild an interrupted MySQL migration before retrying.

Migration connections use a five-second database lock wait on PostgreSQL, SQL Server, and MySQL. PostgreSQL also sets a two-minute server statement timeout. These settings apply to the dedicated migration connection. MySQL uses InnoDB as the session default for new tables. Create MySQL databases with the application's required `utf8mb4` collation so existing and newly created tables use compatible comparisons.

PostgreSQL scripts run inside the migration transaction. Schedule production operations that require autocommit, such as `CREATE INDEX CONCURRENTLY`, separately and account for schema fingerprint validation before rollout.

Schema checks cover table/column definitions, indexes, keys and constraints, and native RLS policy metadata where supported by the provider queries. Consumer-specific assertions (including runtime RLS permissions) remain application-owned. Schema metadata changes require a forward migration once a baseline is deployed.
