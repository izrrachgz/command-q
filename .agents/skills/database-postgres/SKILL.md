---
name: database-postgres
description: >
  PostgreSQL schema design, EXPLAIN and buffer analysis, lock-aware DDL,
  MVCC and autovacuum, partitioning, and role/RLS guardrails. Use for
  PostgreSQL queries, migrations, and multi-tenant workloads.
---

# Database Design & Authoring (PostgreSQL)

Apply the shared workflow in [database-design-general](../database-design-general/SKILL.md) when authoring or reviewing PostgreSQL tables, indexes, routines, views, queries, or scheduled jobs.

## Guardrails

- **Lock-aware DDL.** Set a bounded migration `lock_timeout` and choose a separate `statement_timeout` appropriate to the operation. Match session or transaction scope to the migration runner. Check lock modes and rewrites before changing hot tables.
- **MVCC and bloat.** Updates create new row versions. Check dead tuples, HOT-update eligibility, `fillfactor`, and whether autovacuum can keep up. Account for long-lived snapshots that delay cleanup.
- **Plan-backed tuning.** Use `EXPLAIN (ANALYZE, BUFFERS)` and add `WAL` when measuring writes on a supported version. `ANALYZE` executes the statement. Use a safe fixture for statements with mutations or other side effects. [EXPLAIN](https://www.postgresql.org/docs/current/sql-explain.html)

## Object Design Standards

### Tables & Keys

- Consider `BIGINT GENERATED ALWAYS AS IDENTITY` or time-ordered UUIDs such as UUIDv7 for high-growth primary keys. PostgreSQL can store application-generated UUIDv7 in `uuid`; native `uuidv7()` generation begins with PostgreSQL 18. Use `TIMESTAMPTZ` for instants and `NUMERIC` or integer minor units for money. [UUID functions](https://www.postgresql.org/docs/18/functions-uuid.html)
- Design declarative partitioning (`RANGE` by time or `HASH`/`LIST` by tenant) against pruning, partition-wise joins, and uniqueness requirements. Plan `ATTACH PARTITION` and `DETACH PARTITION CONCURRENTLY` around validation, locks, and version-specific restrictions. [ALTER TABLE](https://www.postgresql.org/docs/current/sql-altertable.html)
- Use `JSONB` for flexible attributes and keep relational keys, FKs, and common selective filters in typed columns. Choose a GIN operator class based on query operators. For example, `jsonb_path_ops` supports containment but omits key-existence operators.

### Indexes & Constraints

- For write-active tables, consider `CREATE INDEX CONCURRENTLY` outside a transaction block. Check restrictions for partitioned indexes and look for invalid indexes after a canceled or failed build. [CREATE INDEX](https://www.postgresql.org/docs/current/sql-createindex.html)
- Evaluate partial and covering `INCLUDE` indexes, BRIN for large ranges with strong physical correlation, and GIN/GiST for supported search operators.
- For eligible constraints such as foreign keys, use `NOT VALID` followed by `VALIDATE CONSTRAINT` to separate enforcement for new writes from validation of existing rows. Verify lock modes and restrictions for both steps.

### Queries, Functions & Views

- Compare correlated subqueries, lateral joins, and CTEs with actual plans. Use `MATERIALIZED` when an optimization boundary is intentional. Consider `CREATE STATISTICS` for correlated predicates with poor row estimates.
- Set function volatility accurately (`IMMUTABLE`, `STABLE`, or `VOLATILE`). Prefer `SECURITY INVOKER` by default. Audit `SECURITY DEFINER` with a fixed trusted `search_path` and narrowly scoped execute grants. Test RLS policies with the actual runtime role and check table ownership, `FORCE ROW LEVEL SECURITY`, and bypass privileges.
- Use materialized views when read staleness is acceptable. Concurrent refresh requires an already populated view and a qualifying unique index covering all rows.

### Pooling & Jobs

- For transaction pooling, verify PgBouncer, driver, and deployment support for prepared statements and session features. Scope settings such as tenant context to the transaction where appropriate.
- Batch backfills by stable keys and monitor replica lag. Use `FOR UPDATE SKIP LOCKED` for concurrent queue claims when skipping locked rows fits the claim semantics.

## Verification & Rollout

- Review `pg_stat_statements` where available, buffer and WAL activity, scan choices, and replication metrics using the workload and deployment baseline. Investigate estimated-to-actual row gaps before treating a sequential scan as a regression.
- Include cleanup for failed concurrent builds, unfinished partition detach operations, and partially applied changes. Use `DROP INDEX CONCURRENTLY` where supported and appropriate.
