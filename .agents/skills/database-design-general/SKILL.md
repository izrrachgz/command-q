---
name: database-design-general
description: >
  Engine-agnostic database design and SQL authoring skill for tables, indexes,
  views, queries, routines, and jobs. Use for schema evolution, index and query
  design, concurrency, migrations, and work spanning multiple database engines.
---

# Database Design & Authoring (General)

Use this skill whenever designing, reviewing, or modifying **tables, indexes,
stored procedures, views, queries, scheduled jobs, or functions**.

Design for schema evolution, portability, and the expected workload. Account for
cardinality, write amplification, lock contention, replica lag, tenant growth,
and recovery.

## Engine Skill Routing

Read the target engine's skill before choosing dialect-specific DDL, types,
lock modes, `EXPLAIN` flags, or migration steps.

| Target engine | Skill |
| :--- | :--- |
| SQL Server / Azure SQL | [database-mssql](../database-mssql/SKILL.md) |
| PostgreSQL | [database-postgres](../database-postgres/SKILL.md) |
| MySQL / MariaDB | [database-mysql](../database-mysql/SKILL.md) |
| SQLite | [database-sqlite](../database-sqlite/SKILL.md) |

- If the target engine is unknown, inspect the schema, provider configuration, or deployment settings. Ask if the choice matters and the evidence leaves it unresolved.
- For **multi-engine repos**, define the logical contract here, verify caveats in *every* target engine skill, and isolate dialect-only artifacts behind explicit capability boundaries.
- Apply engine-specific guidance when it differs from this guide. For engines outside the table, use the target version's documentation.

---

## Core Workflow

1. **Inspect first.** Read existing schemas, constraints, naming patterns, migration history, and callers before proposing changes.
2. **Define the contract and growth envelope.** State what each row represents, ownership, nullability, mutability, idempotency, and PII sensitivity. Compare current and projected rows, QPS, and tenants. Use 1x/10x/100x scenarios when sizing a high-growth design.
3. **Load the engine skill.** Confirm exact types, lock levels, index mechanics, and online DDL behavior.
4. **Design for safety and observability.** Use least-privilege roles, bound lock and statement waits where supported, and identify a rollback or forward-fix path.
5. **Verify.** Match plan checks and constraint tests to the change. For a backfill, verify batch bounds and throttling.

---

## Naming, Collation & Metadata Conventions

- **Repo consistency first:** Follow the repo's established convention (typically `snake_case`). Use prefixes (`ix_`, `ux_`, `fk_`, `vw_`, `mv_`, `usp_`, `fn_`, `job_`) only when they match repo standards.
- **Entity clarity.** Name tables for the entities or collections they represent, such as `orders` and `order_items`. Keep names stable across refactors or bridge renames with compatibility views.
- **Collation & encoding:** Match character set and collation explicitly across join/FK keys to avoid implicit conversions and index bypasses.
- **Auditability:** Include UTC timestamps, actor/correlation metadata where ownership matters, and keep keys/columns safe for future archival or sharding.

---

## Object Design Standards

### 1. Tables
- **Key and index locality.** Pick explicit primary keys. For high-write B-trees, evaluate narrow sequential keys or time-ordered UUIDs such as UUIDv7. Verify whether the engine's comparison order and stored representation preserve time order. Measure page splits and insert contention before changing existing keys. Plan partition and tenant keys before volume forces rewrites.
- **Strict invariants.** Use database constraints such as `NOT NULL`, `UNIQUE`, and `CHECK` to enforce shared invariants across writers.
- **Type discipline.** Use appropriately sized exact types. Use fixed-precision decimals or integer minor units for money. Store instants in UTC using suitable engine types and explicit precision. Keep semi-structured JSON/BLOB payloads off hot filter and join columns and version their internal schema.
- **Lifecycle and compliance.** Plan tenant scoping, PII and retention classification, and archival or expiration requirements.

### 2. Indexes
- **Workload vs. write cost:** Justify every index by a concrete read/join/sort/uniqueness query **and** weigh WAL/redo/storage/write amplification under peak load.
- **Composite design.** Evaluate equality, range, and sort requirements together. Verify actual usage and ordering before removing overlapping or apparently unused indexes.
- **Specialization:** Use partial/filtered, covering, or expression indexes only when backed by query plans and engine skill rules.
- **Online lifecycle:** Never create/drop heavy indexes on large tables without checking online/concurrent build flags, lock queues, and replica lag in the engine skill.

### 3. Queries
- **Contract-safe projections:** Never use `SELECT *` in application queries, views, or persisted definitions.
- **Scale & pagination:** Parameterize all inputs. Prefer keyset/cursor pagination over deep `OFFSET`. Favor set-based SQL over row-by-row loops.
- **Plan resilience.** Look for N+1 patterns, implicit type or collation casts, and expressions that prevent the intended index from being used. Keep result sets bounded. Compare estimated and actual plans with representative data and parameters. Use a safe fixture for plan commands that execute writes or side effects.
- **Observability:** Attach lightweight app/route correlation tags where supported so slow queries trace back to callers.

### 4. Views
- **Explicit API contracts:** Name every column explicitly, avoid `SELECT *`, and document freshness/staleness SLAs (especially for materialized views).
- **Shallow composition.** Avoid deep view stacking over heavy aggregations. Use stable contracts so the underlying query can evolve or be materialized.
- **Mutability clarity:** Explicitly note whether updates/triggers are supported or forbidden.

### 5. Stored Procedures
- **Cohesive, idempotent boundaries.** Keep mutations transactional and safe under retries or replays. Use explicit input and output contracts.
- **Locking and transaction hygiene.** Keep transactions short and move external HTTP, queue, and file I/O outside them. Acquire locks in a consistent order to reduce deadlocks. Choose isolation and optimistic or pessimistic concurrency based on the invariants and contention. Retry transient conflicts only at a safe transaction boundary.
- **Portability:** Document side effects, temp-object scope, and migration paths if logic later moves to application code or another engine.

### 6. Functions
- **Purity & index safety:** Separate deterministic/pure helpers from side-effecting routines. Avoid hidden I/O or per-row calls in `WHERE`/`JOIN` predicates that break index seeks.
- **Explicit contracts:** Define return types, null handling, and determinism/parallelism guarantees. Design signatures so optional parameters can evolve safely.

### 7. Scheduled Jobs / DB Jobs
- **Idempotent, resumable, bounded:** Track checkpoints/watermarks and process in throttled chunks with configurable batch sizes to avoid lock storms and replica lag.
- **Operational resilience.** Choose job and statement timeouts, overlap protection, retry backoff, and failure reporting based on how the job runs. Document manual replay for jobs that need it.
- **Separation of concerns:** Keep maintenance (stats, vacuum/reorg, partitioning, purging) separate from business workflows.

---

## Concurrency, Operations & Migration Guardrails

- **Hot-row contention.** Measure waits on shared counters and other hot rows. Consider sharded counters or native sequences and queues where their semantics fit.
- **Connections and replicas.** Check connection pool limits, timeouts, and session-state behavior. Pace large reads and backfills with lock, log growth, and replica lag budgets. Consider replica freshness and failover behavior when routing reads.
- **Expand-and-contract DDL:** Prefer additive columns, dual-writes/throttled backfills, and phased cutovers over destructive renames, type shrinking, or table-rewriting locks.
- **Role separation and sensitive data.** Give runtime, migration, and read-only actors distinct privileges as needed. Verify tenant boundaries with the runtime role. Account for encryption at rest, PII retention, indexes, and logs. Preserve an audit trail for destructive operations.
- **Recovery.** For high-impact changes, verify backup and restore readiness and point-in-time recovery where available. Define how to resume or recover a partially completed migration.
- **Review.** Surface material risks from dynamic SQL, privilege changes, cross-database joins, PII schema changes, and partitioning or sharding.

## Pre-Finalize Checklist

- [ ] Target engine identified and its dedicated skill read.
- [ ] Growth envelope (rows/QPS/tenants), concurrency/isolation, and retention/PII stated.
- [ ] Persisted query projections are explicit, inputs are parameterized, and money uses an exact type. Check pagination and transaction boundaries where relevant.
- [ ] For a migration, check lock, backfill, and replica-lag impact. Include a rollback or forward-fix path.
- [ ] Include verification appropriate to the design or change.
