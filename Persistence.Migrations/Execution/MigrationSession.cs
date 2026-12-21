using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Common.Enumerations;
using Persistence.Repository.Command;

namespace Persistence.Migrations.Execution;

internal sealed class MigrationSession(DbConnection connection, MigrationDialect dialect) : IAsyncDisposable
{
    private DbTransaction? _transaction;
    public MigrationDialect Dialect { get; } = dialect;

    public async Task AcquireAsync(CancellationToken cancellationToken)
    {
        if (Dialect.LockSql is string lockSql)
        {
            object? result = await ScalarAsync(lockSql, cancellationToken);
            if (Dialect.Engine == DatabaseEngine.MySql && Convert.ToInt32(result, CultureInfo.InvariantCulture) != 1 ||
                Dialect.Engine == DatabaseEngine.MsSql && Convert.ToInt32(result, CultureInfo.InvariantCulture) < 0)
                throw new InvalidOperationException("Could not acquire database migration lock.");
        }

        if (Dialect.Engine != DatabaseEngine.MySql)
        {
            // SQLite serializable transactions acquire the write reservation before reading history.
            _transaction = await connection.BeginTransactionAsync(
                Dialect.Engine == DatabaseEngine.SqLite ? IsolationLevel.Serializable : IsolationLevel.ReadCommitted,
                cancellationToken);
        }
    }

    public async Task RollbackPreservingOriginalAsync(Exception exception)
    {
        if (_transaction is not null)
            await TransactionCleanup.RollbackPreservingOriginal(_transaction, exception);
    }

    public async Task CommitAsync(CancellationToken cancellationToken)
    {
        if (_transaction is not null) await _transaction.CommitAsync(cancellationToken);
    }

    public async Task<bool> TableExistsAsync(string table, CancellationToken cancellationToken) =>
        Convert.ToInt64(await ScalarAsync(Dialect.TableExists, cancellationToken, ("table", table)), CultureInfo.InvariantCulture) > 0;

    public async Task<long> CountUserTablesAsync(CancellationToken cancellationToken) =>
        Convert.ToInt64(await ScalarAsync(Dialect.UserTableCount, cancellationToken), CultureInfo.InvariantCulture);

    public async Task<bool> HasUserTablesAsync(CancellationToken cancellationToken) =>
        await CountUserTablesAsync(cancellationToken) > 0;

    public async Task ExecuteAsync(string sql, CancellationToken cancellationToken, params (string Name, object Value)[] parameters)
    {
        await using DbCommand command = CreateCommand(sql, parameters);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<List<T>> ReadAsync<T>(string sql, CancellationToken cancellationToken, Func<DbDataReader, T> read)
    {
        await using DbCommand command = CreateCommand(sql, []);
        await using DbDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        var rows = new List<T>();
        while (await reader.ReadAsync(cancellationToken)) rows.Add(read(reader));
        return rows;
    }

    public async Task<string> ReadSchemaChecksumAsync(CancellationToken cancellationToken)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (string sql in Dialect.SchemaQueries)
        {
            await using DbCommand command = CreateCommand(sql, []);
            await using DbDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                for (int index = 0; index < reader.FieldCount; index++)
                {
                    string? value = reader.IsDBNull(index) ? null : Convert.ToString(reader.GetValue(index), CultureInfo.InvariantCulture);
                    byte[] bytes = Encoding.UTF8.GetBytes(value ?? string.Empty);
                    hash.AppendData(BitConverter.GetBytes(value is null ? -1 : bytes.Length));
                    hash.AppendData(bytes);
                }
                hash.AppendData([0xff]);
            }
            hash.AppendData([0xfe]);
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private async Task<object?> ScalarAsync(string sql, CancellationToken cancellationToken, params (string Name, object Value)[] parameters)
    {
        await using DbCommand command = CreateCommand(sql, parameters);
        return await command.ExecuteScalarAsync(cancellationToken);
    }

    private DbCommand CreateCommand(string sql, (string Name, object Value)[] parameters)
    {
        DbCommand command = connection.CreateCommand();
        command.Transaction = _transaction;
        command.CommandText = sql;
        command.CommandTimeout = 120;
        foreach (var (name, value) in parameters)
        {
            DbParameter parameter = command.CreateParameter();
            parameter.ParameterName = "@" + name;
            parameter.Value = value;
            command.Parameters.Add(parameter);
        }
        return command;
    }

    public async ValueTask DisposeAsync()
    {
        // Disposing an uncommitted native transaction rolls it back. The non-pooled
        // connection is owned by the runner and closing it releases session locks.
        if (_transaction is not null) await _transaction.DisposeAsync();
    }
}
