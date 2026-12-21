using Npgsql;
using Common.Models.Response;
using Persistence.Repository.Command;
using Microsoft.Extensions.Logging.Abstractions;

namespace Persistence.Test;

public sealed class PgSqlCommandRunnerRowSecurityTest
{
    private const string FixtureVariable = "COMMANDQ_TEST_PG_BULK";
    private const string NoTempFixtureVariable = "COMMANDQ_TEST_PG_BULK_NO_TEMP";
    private static readonly string[] Columns = ["Id", "OwnerId", "CreatedUtc", "Payload"];
    private static readonly DateTime CreatedUtc = new(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc);

    public static bool HasFixture => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(FixtureVariable));
    public static bool HasNoTempFixture => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(NoTempFixtureVariable));

    [Theory(Skip = "Requires a disposable PostgreSQL runtime fixture.", SkipUnless = nameof(HasFixture))]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Scoped_Bulk_Insert_Should_Apply_Account_Or_System_Policy(bool systemScope)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var runner = CreateRunner();
        await using var connection = (NpgsqlConnection)await runner.GetConnection(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        string table = await CreateTable(connection, transaction, cancellationToken);
        await Execute(connection, transaction, $"""
            ALTER TABLE "{table}" ENABLE ROW LEVEL SECURITY;
            ALTER TABLE "{table}" FORCE ROW LEVEL SECURITY;
            CREATE POLICY owner_policy ON "{table}" USING (
                current_setting('fixture.bypass', true) = 'true'
                OR "OwnerId" = NULLIF(current_setting('fixture.owner', true), '')::int
            );
            SELECT set_config('fixture.owner', '1', true), set_config('fixture.bypass', '{(systemScope ? "true" : "false")}', true);
            """, cancellationToken);
        Assert.True(await Scalar<bool>(connection, transaction, $"SELECT row_security_active('\"{table}\"')", cancellationToken));

        var rows = Enumerable.Range(1, 1001)
            .Select(id => Row(id, systemScope && id % 2 == 0 ? 2 : 1))
            .ToArray();
        BasicResponse result = await runner.BulkInsert(table, Columns, rows, transaction, cancellationToken);

        Assert.True(result.Success, result.Message);
        Assert.Equal(1001L, await Scalar<long>(connection, transaction, $"SELECT count(*) FROM \"{table}\"", cancellationToken));
        Assert.Equal(CreatedUtc, await Scalar<DateTime>(connection, transaction,
            $"SELECT \"CreatedUtc\" FROM \"{table}\" WHERE \"Id\" = 1", cancellationToken));
        Assert.Equal(500L, await Scalar<long>(connection, transaction,
            $"SELECT count(*) FROM \"{table}\" WHERE \"Payload\" IS NULL", cancellationToken));
        await transaction.RollbackAsync(cancellationToken);
    }

    [Theory(Skip = "Requires a disposable PostgreSQL runtime fixture.", SkipUnless = nameof(HasFixture))]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Runner_Owned_Bulk_Insert_Should_Be_Atomic_And_Enforce_Rls(bool protectedTable)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var runner = CreateRunner();
        await using var connection = (NpgsqlConnection)await runner.GetConnection(cancellationToken);
        string table = await CreateTable(connection, null, cancellationToken);
        try
        {
            if (protectedTable)
                await Execute(connection, null, $"""
                    ALTER TABLE "{table}" ENABLE ROW LEVEL SECURITY;
                    ALTER TABLE "{table}" FORCE ROW LEVEL SECURITY;
                    CREATE POLICY owner_policy ON "{table}" USING ("OwnerId" = 1);
                    """, cancellationToken);

            var permitted = await runner.BulkInsert(table, Columns, [Row(1, 1)], cancellationToken);
            Assert.True(permitted.Success, permitted.Message);
            var rejected = Enumerable.Range(2, 1001).Select(id => Row(id, id == 1002 ? 2 : 1)).ToArray();
            if (!protectedTable)
                rejected[^1]["Id"] = 1;

            var failed = await runner.BulkInsert(table, Columns, rejected, cancellationToken);
            Assert.False(failed.Success);
            Assert.Equal(1L, await Scalar<long>(connection, null, $"SELECT count(*) FROM \"{table}\"", cancellationToken));
        }
        finally
        {
            await Execute(connection, null, $"DROP TABLE \"{table}\"", CancellationToken.None);
        }
    }

    [Theory(Skip = "Requires a disposable PostgreSQL runtime fixture with TEMP privilege.", SkipUnless = nameof(HasFixture))]
    [InlineData(100, false)]
    [InlineData(1000, true)]
    [InlineData(1001, true)]
    public Task Bulk_Insert_Should_Select_The_Expected_Path_And_Release_Staging(int rowCount, bool staged) =>
        VerifyBulkPath(FixtureVariable, rowCount, staged);

    [Fact(Skip = "Requires a disposable PostgreSQL runtime fixture without TEMP privilege.", SkipUnless = nameof(HasNoTempFixture))]
    public Task Large_Bulk_Insert_Should_Fall_Back_When_Temporary_Tables_Are_Forbidden() =>
        VerifyBulkPath(NoTempFixtureVariable, 3001, staged: false);

    private static async Task VerifyBulkPath(string fixtureVariable, int rowCount, bool staged)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var runner = new PgSqlCommandRunner(Environment.GetEnvironmentVariable(fixtureVariable)!, NullLogger<PgSqlCommandRunner>.Instance);
        await using var connection = (NpgsqlConnection)await runner.GetConnection(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        string table = await CreateTable(connection, transaction, cancellationToken);
        string observer = $"{table}_observe";
        await Execute(connection, transaction, $"""
            ALTER TABLE "{table}" ENABLE ROW LEVEL SECURITY;
            ALTER TABLE "{table}" FORCE ROW LEVEL SECURITY;
            CREATE POLICY owner_policy ON "{table}" USING ("OwnerId" = 1);
            CREATE FUNCTION "{observer}"() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                PERFORM set_config('fixture.staging_tables', (SELECT count(*) FROM pg_class
                    WHERE relnamespace = pg_my_temp_schema() AND relkind = 'r')::text, true);
                PERFORM set_config('fixture.prepared_insert', (current_setting('fixture.prepared_insert')::boolean OR EXISTS(
                    SELECT 1 FROM pg_prepared_statements WHERE statement LIKE 'INSERT INTO "{table}"%'))::text, true);
                PERFORM set_config('fixture.insert_statements', (current_setting('fixture.insert_statements')::int + 1)::text, true);
                RETURN NULL;
            END
            $$;
            CREATE TRIGGER observe_insert AFTER INSERT ON "{table}" FOR EACH STATEMENT EXECUTE FUNCTION "{observer}"();
            """, cancellationToken);
        const string tempTableCount = "SELECT count(*) FROM pg_class WHERE relnamespace = pg_my_temp_schema() AND relkind = 'r'";
        long initialTempTables = await Scalar<long>(connection, transaction, tempTableCount, cancellationToken);
        bool hasTempPrivilege = await Scalar<bool>(connection, transaction,
            "SELECT has_database_privilege(current_database(), 'TEMP')", cancellationToken);
        Assert.Equal(fixtureVariable == FixtureVariable, hasTempPrivilege);

        // Repeat in the same transaction to verify the staging relation is dropped promptly.
        for (int iteration = 0; iteration < 2; iteration++)
        {
            await Execute(connection, transaction, "SELECT set_config('fixture.insert_statements', '0', true), set_config('fixture.prepared_insert', 'false', true)", cancellationToken);
            var rows = Enumerable.Range(iteration * rowCount + 1, rowCount).Select(id => Row(id, 1)).ToArray();
            var result = await runner.BulkInsert(table, Columns, rows, transaction, cancellationToken);

            Assert.True(result.Success, result.Message);
            Assert.Equal(initialTempTables + (staged ? 1 : 0), await Scalar<long>(connection, transaction,
                "SELECT current_setting('fixture.staging_tables')::bigint", cancellationToken));
            Assert.Equal(staged ? 1 : (rowCount + 999) / 1000, await Scalar<int>(connection, transaction,
                "SELECT current_setting('fixture.insert_statements')::int", cancellationToken));
            Assert.Equal(!hasTempPrivilege && rowCount >= 3000, await Scalar<bool>(connection, transaction,
                "SELECT current_setting('fixture.prepared_insert')::boolean", cancellationToken));
            Assert.Equal(0L, await Scalar<long>(connection, transaction,
                $"SELECT count(*) FROM pg_prepared_statements WHERE statement LIKE 'INSERT INTO \"{table}\"%'", cancellationToken));
            Assert.Equal(initialTempTables, await Scalar<long>(connection, transaction, tempTableCount, cancellationToken));
        }

        Assert.Equal(2L * rowCount, await Scalar<long>(connection, transaction, $"SELECT count(*) FROM \"{table}\"", cancellationToken));
        Assert.Equal(1L, await Scalar<long>(connection, transaction,
            "SELECT count(*) FROM pg_prepared_statements WHERE strpos(statement, 'pg_catalog.row_security_active') > 0", cancellationToken));
        await transaction.RollbackAsync(cancellationToken);
    }


    [Fact(Skip = "Requires a disposable PostgreSQL runtime fixture with TEMP privilege.", SkipUnless = nameof(HasFixture))]
    public async Task Cancelled_Staged_Insert_Should_Release_Resources_When_Caller_Rolls_Back()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var runner = CreateRunner();
        await using var connection = (NpgsqlConnection)await runner.GetConnection(cancellationToken);
        string table = await CreateTable(connection, null, cancellationToken);
        try
        {
            await using (var transaction = await connection.BeginTransactionAsync(cancellationToken))
            {
                await Execute(connection, transaction, $"""
                    ALTER TABLE "{table}" ENABLE ROW LEVEL SECURITY;
                    ALTER TABLE "{table}" FORCE ROW LEVEL SECURITY;
                    CREATE POLICY owner_policy ON "{table}" USING ("OwnerId" = 1);
                    CREATE FUNCTION "{table}_wait"() RETURNS trigger LANGUAGE plpgsql AS $$
                    BEGIN
                        PERFORM pg_sleep(10);
                        RETURN NULL;
                    END
                    $$;
                    CREATE TRIGGER wait_for_cancellation BEFORE INSERT ON "{table}" FOR EACH STATEMENT
                        EXECUTE FUNCTION "{table}_wait"();
                    """, cancellationToken);

                using var cancelled = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                cancelled.CancelAfter(TimeSpan.FromMilliseconds(250));
                var rows = Enumerable.Range(1, 1000).Select(id => Row(id, 1)).ToArray();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                    runner.BulkInsert(table, Columns, rows, transaction, cancelled.Token));
                await transaction.RollbackAsync(cancellationToken);
            }

            Assert.Equal(0L, await Scalar<long>(connection, null, $"SELECT count(*) FROM \"{table}\"", cancellationToken));
            Assert.Equal(0L, await Scalar<long>(connection, null,
                "SELECT count(*) FROM pg_class WHERE relnamespace = pg_my_temp_schema() AND relkind = 'r'", cancellationToken));
        }
        finally
        {
            await Execute(connection, null, $"DROP TABLE \"{table}\"", CancellationToken.None);
        }
    }


    [Fact(Skip = "Requires a disposable PostgreSQL runtime fixture without TEMP privilege.", SkipUnless = nameof(HasNoTempFixture))]
    public async Task Rejected_Prepared_Batch_Should_Release_The_Plan_And_Allow_Caller_Rollback()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var runner = new PgSqlCommandRunner(Environment.GetEnvironmentVariable(NoTempFixtureVariable)!, NullLogger<PgSqlCommandRunner>.Instance);
        await using var connection = (NpgsqlConnection)await runner.GetConnection(cancellationToken);
        string table = await CreateTable(connection, null, cancellationToken);
        try
        {
            await using (var transaction = await connection.BeginTransactionAsync(cancellationToken))
            {
                await Execute(connection, transaction, $"""
                    ALTER TABLE "{table}" ENABLE ROW LEVEL SECURITY;
                    ALTER TABLE "{table}" FORCE ROW LEVEL SECURITY;
                    CREATE POLICY owner_policy ON "{table}" USING ("OwnerId" = 1);
                    """, cancellationToken);
                var rows = Enumerable.Range(1, 3001).Select(id => Row(id, id == 2000 ? 2 : 1)).ToArray();

                var result = await runner.BulkInsert(table, Columns, rows, transaction, cancellationToken);

                Assert.False(result.Success);
                await transaction.RollbackAsync(cancellationToken);
            }

            Assert.Equal(0L, await Scalar<long>(connection, null, $"SELECT count(*) FROM \"{table}\"", cancellationToken));
            Assert.Equal(0L, await Scalar<long>(connection, null,
                $"SELECT count(*) FROM pg_prepared_statements WHERE statement LIKE 'INSERT INTO \"{table}\"%'", cancellationToken));
        }
        finally
        {
            await Execute(connection, null, $"DROP TABLE \"{table}\"", CancellationToken.None);
        }
    }


    private static PgSqlCommandRunner CreateRunner() =>
        new(Environment.GetEnvironmentVariable(FixtureVariable)!, NullLogger<PgSqlCommandRunner>.Instance);

    private static Dictionary<string, object?> Row(int id, int account) => new()
    {
        ["Id"] = id,
        ["OwnerId"] = account,
        ["CreatedUtc"] = CreatedUtc,
        ["Payload"] = id % 2 == 0 ? null : "A 'quoted' value"
    };

    private static async Task<string> CreateTable(NpgsqlConnection connection, NpgsqlTransaction? transaction, CancellationToken cancellationToken)
    {
        string table = $"BulkRls_{Guid.NewGuid():N}";
        await Execute(connection, transaction, $"""
            CREATE TABLE "{table}" (
                "Id" int GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                "OwnerId" int NOT NULL,
                "CreatedUtc" timestamptz NOT NULL,
                "Payload" text
            )
            """, cancellationToken);
        return table;
    }

    private static async Task Execute(NpgsqlConnection connection, NpgsqlTransaction? transaction, string sql, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<T> Scalar<T>(NpgsqlConnection connection, NpgsqlTransaction? transaction, string sql, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        return (T)(await command.ExecuteScalarAsync(cancellationToken))!;
    }
}
