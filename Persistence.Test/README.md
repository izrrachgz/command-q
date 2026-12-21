# Persistence.Test

`Persistence.Test` contains isolated tests for provider-neutral behavior in [`CommandQ.Persistence`](../Persistence/README.md).

## Scope

- Search-term and sortable-column query composition.
- Safe fallback behavior for invalid or absent sort input.
- UTC date-range normalization across supported `DatabaseEngine` values.
- SQLite persistence values produced for provider-aware filters.

These tests intentionally avoid an external database. Add provider integration tests only when the behavior cannot be verified through query construction or an isolated local fixture.

## Run

```powershell
dotnet test .\Persistence.Test\Persistence.Test.csproj
```

## Native PostgreSQL bulk inserts

Set `COMMANDQ_TEST_PG_BULK` to a disposable PostgreSQL database connection for a non-superuser, non-BYPASSRLS login with permission to create tables in its schema. The tests create uniquely named tables, force RLS, exercise scoped and runner-owned transactions, and clean up their tables. Without the environment variable, the native cases are skipped.

The runtime login for COMMANDQ_TEST_PG_BULK must also have TEMP privilege. To verify
fallback when TEMP is denied, set COMMANDQ_TEST_PG_BULK_NO_TEMP to a separate
disposable database where the runtime role has schema CREATE but lacks database
TEMP privilege (including privileges inherited from PUBLIC). Native tests verify
the staging threshold, explicit staging-table cleanup, prepared capability query
reuse, cancellation and repeated inserts in the same transaction.
