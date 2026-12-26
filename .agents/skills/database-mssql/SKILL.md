---
name: database-mssql
description: >
  SQL Server and Azure SQL schema design, T-SQL query-plan triage, locking,
  and migrations. Use for SARGability, index and partition strategy, TempDB,
  Query Store, and production DDL.
---

# Database Design & Authoring (MSSQL / SQL Server)

Apply the shared workflow in [database-design-general](../database-design-general/SKILL.md) when authoring or reviewing T-SQL tables, indexes, routines, views, queries, or jobs.

## Guardrails

- **Environment parity.** Check product, version, edition or service tier, and compatibility level. SQL Server on-premises, on VMs, or in Linux containers, Azure SQL Database, and Managed Instance differ in job scheduling, linked servers, cross-database queries, and TempDB resources.
- **Implicit conversions.** Match parameter and column data types, lengths, Unicode handling (`NVARCHAR` vs. `VARCHAR`), and collations. Look for conversions on indexed columns in actual plans and verify their effect on seeks and estimates.
- **Read consistency.** Avoid using `NOLOCK` as a generic blocking remedy. Require explicit acceptance of inconsistent results for dirty reads. Consider Read Committed Snapshot Isolation (RCSI) as a database-level change, with checks for version-store load and existing locking assumptions.

## Object Design Standards

### Tables & Keys

- Choose clustered keys deliberately. Narrow, stable `INT` or `BIGINT` identity keys and appropriately generated sequential keys can reduce page splits. Random GUIDs can increase page splits and fragmentation, and sequential inserts can contend on the last page. Verify insert and read costs with representative workloads. SQL Server's native `uniqueidentifier` ordering does not follow UUIDv7 timestamp order. Evaluate `NEWSEQUENTIALID()` where its default-generation semantics fit, or consider a separate clustering key. [GUID ordering](https://learn.microsoft.com/en-us/sql/connect/ado-net/sql/compare-guid-uniqueidentifier-values)
- Use `DATETIME2` with explicit precision for UTC instants or `DATETIMEOFFSET` where the source offset matters. Prefer explicit `DECIMAL(p,s)` for exact monetary calculations.
- For sliding-window retention, plan aligned indexes and partition boundaries. Verify `SWITCH` prerequisites for the source and target and any filegroup requirements.

### Indexes

- Consider covering nonclustered indexes with `INCLUDE` and filtered indexes for sparse or hot subsets. Check the required session `SET` options for filtered indexes and indexed views.
- Measure page splits, page density, space, and TempDB use before changing fill factor or rebuilding. Verify edition, tier, and index support for `ONLINE = ON` and `RESUMABLE = ON`. Run resumable operations outside an explicit transaction. Use `SORT_IN_TEMPDB = ON` only for compatible nonresumable operations with adequate TempDB capacity. [ALTER INDEX](https://learn.microsoft.com/en-us/sql/t-sql/statements/alter-index-transact-sql)

### Queries & Stored Procedures

- Verify plan behavior across representative parameter values. Use Query Store to identify regressions and evaluate plan forcing, Automatic Tuning, or `RECOMPILE` for measured skew.
- Keep transactions tight. Use `SET XACT_ABORT ON` and `TRY...CATCH` with explicit error and rollback handling for transactional procedures. For queue claims, use an atomic claim and verify `UPDLOCK` and `READPAST` against isolation and RCSI settings. `READPAST` skips row locks, can still block on page locks, and can require `READCOMMITTEDLOCK` under RCSI. [Table hints](https://learn.microsoft.com/en-us/sql/t-sql/queries/hints-transact-sql-table)
- Evaluate inline table-valued functions for set-oriented logic. Check multi-statement TVF estimates and scalar UDF inlining eligibility in actual plans.

### Views & Jobs

- Document `SCHEMABINDING` and indexed-view requirements. Check cardinality and repeated work in `CROSS APPLY` chains over large sets.
- Use SQL Server Agent, elastic jobs, or an external scheduler supported by the target. Use bounded `TOP (@BatchSize)` batches, stable progress criteria, explicit retry and logging, and resource limits appropriate to the service.

## Verification & Rollout

- Compare actual execution plans, `SET STATISTICS IO, TIME ON`, and Query Store data under representative parameter values. Verify lock timeouts and escalation behavior for DDL.
- Use the project's versioned scripts or DACPAC/SSDT workflow. Where supported, evaluate `WAIT_AT_LOW_PRIORITY` and define retry, rollback, or forward-fix steps.
