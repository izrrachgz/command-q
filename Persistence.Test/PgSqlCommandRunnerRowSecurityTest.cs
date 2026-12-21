using Npgsql;
using Common.Models.Response;
using Persistence.Repository.Command;
using Microsoft.Extensions.Logging.Abstractions;

namespace Persistence.Test;

public sealed class PgSqlCommandRunnerRowSecurityTest
{
    private const string FixtureVariable = "COMMANDQ_TEST_PG_BULK";
    private static readonly string[] Columns = ["Id", "OwnerId", "CreatedUtc", "Payload"];
    private static readonly DateTime CreatedUtc = new(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc);

    public static bool HasFixture => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(FixtureVariable));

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
