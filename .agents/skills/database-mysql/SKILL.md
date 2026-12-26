---
name: database-mysql
description: >
  MySQL and MariaDB InnoDB design, query-plan triage, secondary indexing,
  metadata locks, replication, and online DDL. Use for schema changes and
  queries where collation, table copies, or replica lag matter.
---

# Database Design & Authoring (MySQL / MariaDB)

Apply the shared workflow in [database-design-general](../database-design-general/SKILL.md) when authoring or reviewing InnoDB tables, indexes, routines, views, queries, or events.

## Guardrails

- **InnoDB and online DDL.** Confirm MySQL or MariaDB, exact version, and storage engine. Specify `ENGINE=InnoDB` when creating an InnoDB table if needed to make its engine explicit. For an alter on a live table, verify supported `ALGORITHM` and `LOCK` combinations and specify limits that reject an unacceptable copy or lock. MySQL's `ALGORITHM=INSTANT` uses the default lock clause. [InnoDB online DDL](https://dev.mysql.com/doc/refman/8.4/en/innodb-online-ddl.html)
- **Charset and collation.** Use the repository's compatible `utf8mb4` collation for new schemas, consistent across comparable columns and FKs. Configure client encoding explicitly. Verify MySQL/MariaDB collation availability, comparison semantics, and effects on indexes and replication.
- **Metadata locks.** Even online DDL can wait on open transactions and block later queries behind a pending metadata lock. Check blockers and bound DDL lock waits. [Online DDL performance](https://dev.mysql.com/doc/refman/8.4/en/innodb-online-ddl-performance.html)

## Object Design Standards

### Tables & Keys

- InnoDB clusters storage by the primary key and includes its columns in secondary index entries. Keep primary keys narrow and stable. Consider `BIGINT UNSIGNED AUTO_INCREMENT` or sequential keys for high write rates. For time-ordered UUIDs, verify that connector encoding and database comparison preserve time order.
- Prefer `DATETIME(3)` or `DATETIME(6)` for UTC values under application control, or `TIMESTAMP` with explicit session time-zone handling and range checks. Use exact decimals or integer minor units for money. Verify `sql_mode`, including strict mode, across callers and replicas.
- Verify partitioning constraints on unique keys and foreign keys for the target engine and version. Check that workload filters actually prune partitions.

### Indexes

- Design composite B-trees around leftmost prefixes, covering reads, and sort/group requirements. Verify whether a shorter prefix index serves a distinct purpose before dropping it.
- Account for gap and next-key locks under `REPEATABLE READ`. Use tight indexed predicates and only consider `READ COMMITTED` after checking correctness and row-based binary logging requirements for the deployment.

### Queries, Routines & Views

- Inspect `EXPLAIN` and the available actual-plan command for the specific engine and version. Check rows examined, `Using filesort`, `Using temporary`, broad scans, and join buffering. Actual-plan commands can execute the statement. Bound large `IN` lists and mutations.
- Review nondeterministic functions and triggers against binary log format, write amplification, and idempotency. Declare routine characteristics accurately.
- Treat views as read contracts and verify the `DEFINER` account, `SQL SECURITY`, and permissions in each environment.

### Jobs & Replication

- Throttle deletes, backfills, and schema changes in bounded primary-key batches. Pace work against observed lock waits and replica apply lag.
- Use idempotency markers, bounded lock waits, and overlap protection for `EVENT SCHEDULER` or external jobs. If using `GET_LOCK()`, account for connection ownership and instance scope.

## Verification & Rollout

- Test the exact DDL on a version-matched clone with representative data and concurrent traffic. For changes that require a large table rewrite, evaluate compatibility and operational impact before choosing a tool such as gh-ost or pt-online-schema-change.
- Check `Threads_running`, `Innodb_row_lock_waits`, metadata lock waits, and replica lag after rollout. Verify recovery and cleanup for interrupted schema changes.
