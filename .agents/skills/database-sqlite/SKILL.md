---
name: database-sqlite
description: >
  SQLite schema, pragmas, query plans, single-writer concurrency, and atomic
  table-rebuild migrations. Use for embedded storage, WAL, strict typing,
  foreign keys, and file-level backup or maintenance.
---

# Database Design & Authoring (SQLite)

Apply the shared workflow in [database-design-general](../database-design-general/SKILL.md) when authoring or reviewing SQLite tables, indexes, views, triggers, queries, or maintenance jobs.

## Guardrails

- **Database and connection settings.** Choose the journal mode for the deployment. If using WAL, set and verify `PRAGMA journal_mode = WAL` during initialization. It persists for the database file. Set or verify `foreign_keys = ON`, a bounded `busy_timeout`, and the intended `synchronous` level per connection, respecting driver behavior. Under WAL, `NORMAL` trades power-loss durability of recent commits for fewer syncs. Use `FULL` when that durability is required. [Write-ahead logging](https://sqlite.org/wal.html)
- **Single writer.** Keep write transactions short, handle busy errors with bounded waits, and monitor long readers that can prevent WAL checkpoints from finishing.
- **Embedded capabilities.** Verify the actual SQLite library bundled by the app. Plan around database-level write serialization, supported SQL features, and filesystem locking. WAL requires cooperating processes on the same host.

## Object Design Standards

### Tables & Keys

- Use `STRICT` tables where version and type compatibility permit, and use explicit `CHECK` constraints for domain invariants. Use `INTEGER PRIMARY KEY` when rowid aliasing is intended. Evaluate `WITHOUT ROWID` against actual key sizes and access patterns.
- Store money in integer minor units or use an exact decimal representation with explicit comparison and arithmetic rules. Choose canonical ISO-8601 UTC text or epoch integers for timestamps and use consistent precision and units.
- Separate large binary payloads from hot access paths where measured scan, cache, or checkpoint costs justify it.

### Indexes & Queries

- Consider covering, partial, and expression indexes for hot lookups. Use `EXPLAIN QUERY PLAN` to check search strategy and temporary sorts.
- Bind parameters, bound result sets, and use stable keyset pagination where deep `OFFSET` scans are costly.

### Views, Triggers & Functions

- Keep views simple and read-focused. Document trigger side effects and test cascading or recursive writes where relevant.
- Verify built-in functions, compiled features and modules such as JSON, FTS5, and R-Tree, and registered UDFs in the deployed runtime. Verify determinism where required for indexed expressions.

### Migrations & Jobs

- Use a supported `ALTER TABLE` operation when it safely covers the change. Otherwise follow SQLite's atomic rebuild procedure. On the migration connection, record FK enforcement and disable it before starting the transaction if required. Capture dependent indexes, triggers, and views. Create the new table under a temporary name, copy and verify the data, drop the old table, rename the new table, and recreate dependencies. Run `PRAGMA foreign_key_check` before committing when FK enforcement was originally on. Roll back on errors and restore the original enforcement outside the transaction. Verify that the migration runner permits the required connection and transaction boundaries. [Generalized ALTER TABLE procedure](https://sqlite.org/lang_altertable.html)
- Schedule manual WAL checkpointing and `VACUUM` when workload and space justify them. Check the busy result and checkpoint progress. Use `PRAGMA optimize` according to the bundled version's guidance and incremental vacuum only when configured.

## Verification & Rollout

- Rehearse on a consistent fixture or staging backup. Check both `PRAGMA integrity_check` and `PRAGMA foreign_key_check`. For live files, use SQLite's backup API or another supported consistent snapshot procedure. Rehearse restoring the file and coordinating open connections before cutover. [SQLite backup API](https://sqlite.org/backup.html)
