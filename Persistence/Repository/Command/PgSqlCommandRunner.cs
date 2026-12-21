using Dapper;
using Npgsql;
using NpgsqlTypes;
using System.Data;
using System.Text;
using Npgsql.Schema;
using Common.Constants;
using Persistence.Logging;
using Persistence.Constants;
using Common.Models.Command;
using Common.Models.Response;
using Persistence.Abstractions;
using Microsoft.Extensions.Logging;
using System.Collections.ObjectModel;
using Persistence.Repository.Extensions;
using Microsoft.Extensions.Configuration;

namespace Persistence.Repository.Command
{
    /// <summary>
    /// Executes commands and bulk inserts against PostgreSQL.
    /// </summary>
    public sealed class PgSqlCommandRunner : ICommandRunner
    {
        /// <summary>
        /// Gets the logger used by this command runner.
        /// </summary>
        public ILogger Logger { get; set; }

        private const int StagedInsertThreshold = 1000;
        private const int InsertBatchSize = 1000;
        private const int InsertParameterLimit = 16000;

        private string ConnectionString { get; }

        /// <summary>
        /// Creates a PostgreSQL command runner for a specific connection string.
        /// </summary>
        public PgSqlCommandRunner(string connectionString, ILogger<PgSqlCommandRunner> logger)
        {
            Logger = logger;
            ConnectionString = connectionString;

            Logger.CommandRunnerCreated(nameof(PgSqlCommandRunner));
        }

        /// <summary>
        /// Creates a PostgreSQL command runner from the configured database connection.
        /// </summary>
        public PgSqlCommandRunner(IConfiguration configuration, ILogger<PgSqlCommandRunner> logger) : this(configuration.GetDatabaseConnection(), logger)
        { }

        /// <summary>
        /// Opens a PostgreSQL connection.
        /// </summary>
        public Task<IDbConnection> GetConnection(CancellationToken cancellationToken = default) =>
            CommandConnection.OpenAsync(ConnectionString, static value => new NpgsqlConnection(value), cancellationToken);

        /// <summary>
        /// Executes a batch of PostgreSQL commands concurrently.
        /// </summary>
        public async Task<List<List<object>>> ExecuteCommands(List<QueryCommand> commands, CancellationToken cancellationToken = default)
        {
            var tasks = commands
                .Select(command => ExecuteCommand(command, cancellationToken))
                .ToList();

            Logger.ExecutingCommandBatch(commands.Count);

            try
            {
                var results = await Task.WhenAll(tasks);
                return [.. results];
            }
            catch (OperationCanceledException)
            {
                Logger.CommandCancelled();
                throw;
            }
            catch (Exception e)
            {
                Logger.CommandFailed(e);
            }

            return [];
        }

        /// <summary>
        /// Executes a PostgreSQL query and maps its rows to the requested type.
        /// </summary>
        public async Task<List<object>> Execute(string query, Type type, Dictionary<string, object?>? parameters, CancellationToken cancellationToken = default)
        {
            List<object> results = [];

            try
            {
                await using var connection = (NpgsqlConnection)await GetConnection(cancellationToken);

                await using var cmd = connection.CreateCommand();

                cmd.CommandText = query;

                Logger.ExecutingQuery();

                if (parameters != null)
                {
                    foreach (var parameter in parameters)
                    {
                        object value = parameter.Value is null ? DBNull.Value : parameter.Value;
                        cmd.Parameters.AddWithValue(parameter.Key, value);

                        Logger.ParameterInQuery(parameter.Value?.GetType().Name ?? nameof(DBNull));
                    }
                }

                await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);

                if (reader.HasRows)
                    results = [.. reader.Parse(type)];
            }
            catch (OperationCanceledException)
            {
                Logger.CommandCancelled();
                throw;
            }
            catch (Exception e)
            {
                Logger.CommandFailed(e);
            }

            return results;
        }

        /// <summary>
        /// Inserts rows into PostgreSQL using binary import, staged import or policy-checked INSERT batches.
        /// </summary>
        public async Task<BasicResponse> BulkInsert(string table, string[] columns, Dictionary<string, object?>[] rows, CancellationToken cancellationToken = default)
        {
            await using var connection = (NpgsqlConnection)await GetConnection(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            try
            {
                BasicResponse result = await BulkInsertCore(table, columns, rows, transaction, reportSchemaFailure: true, cancellationToken);
                if (result.Success)
                    await transaction.CommitAsync(cancellationToken);
                else
                {
                    using var rollbackTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                    await transaction.RollbackAsync(rollbackTimeout.Token);
                }

                return result;
            }
            catch (OperationCanceledException exception)
            {
                await TransactionCleanup.RollbackPreservingOriginal(transaction, exception);
                Logger.CancellationRequested();
                throw;
            }
            catch (Exception exception)
            {
                await TransactionCleanup.RollbackPreservingOriginal(transaction, exception);
                Logger.CommandFailed(exception);
                return new(false, CommandConstants.ErrorDuringCopy);
            }
        }

        /// <summary>
        /// Inserts rows using the caller's PostgreSQL transaction and its session context.
        /// </summary>
        public async Task<BasicResponse> BulkInsert(
            string table,
            string[] columns,
            Dictionary<string, object?>[] rows,
            IDbTransaction transaction,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(transaction);
            if (transaction is not NpgsqlTransaction pgTransaction || pgTransaction.Connection is null)
                throw new ArgumentException("A live PostgreSQL transaction is required.", nameof(transaction));

            return await BulkInsertCore(table, columns, rows, pgTransaction, reportSchemaFailure: false, cancellationToken);
        }

        private async Task<BasicResponse> BulkInsertCore(
            string table,
            string[] columns,
            Dictionary<string, object?>[] rows,
            NpgsqlTransaction pgTransaction,
            bool reportSchemaFailure,
            CancellationToken cancellationToken)
        {
            NpgsqlConnection connection = pgTransaction.Connection!;
            Logger.SavingRecords(rows.Length);
            string quotedTable = QuoteIdentifier(table);
            string joinedColumns = string.Join(',', columns.Select(QuoteIdentifier));
            bool readingSchema = true;

            try
            {
                ReadOnlyCollection<NpgsqlDbColumn> schema;
                await using (var command = new NpgsqlCommand($"SELECT {joinedColumns} FROM {quotedTable} LIMIT 0", connection, pgTransaction))
                {
                    await using var reader = await command.ExecuteReaderAsync(cancellationToken);
                    schema = reader.GetColumnSchema();
                }
                readingSchema = false;

                // The metadata query holds a relation lock until the transaction ends.
                // PostgreSQL rejects COPY whenever RLS applies to the current role.
                bool rowSecurityActive;
                bool canCreateTemporaryTable;
                await using (var policyCommand = new NpgsqlCommand(
                    "SELECT pg_catalog.row_security_active(CAST($1 AS pg_catalog.regclass)), " +
                    "pg_catalog.has_database_privilege(pg_catalog.current_database(), 'TEMP')", connection, pgTransaction))
                {
                    // This statement has a fixed shape across all targets and pooled connections.
                    policyCommand.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = quotedTable });
                    await policyCommand.PrepareAsync(cancellationToken);
                    await using var reader = await policyCommand.ExecuteReaderAsync(cancellationToken);
                    await reader.ReadAsync(cancellationToken);
                    rowSecurityActive = reader.GetBoolean(0);
                    canCreateTemporaryTable = reader.GetBoolean(1);
                }

                var schemaByName = schema.ToDictionary(column => column.ColumnName!, StringComparer.Ordinal);
                var insertColumns = columns.Select(name => (Name: name, Type: schemaByName[name])).ToArray();

                if (!rowSecurityActive)
                    await WriteCopyRows(connection, quotedTable, joinedColumns, insertColumns, rows, cancellationToken);
                else if (rows.Length >= StagedInsertThreshold && canCreateTemporaryTable)
                    await InsertThroughStaging(connection, pgTransaction, quotedTable, joinedColumns, insertColumns, rows, cancellationToken);
                else
                    await InsertBatches(connection, pgTransaction, quotedTable, joinedColumns, insertColumns, rows, cancellationToken);

                return new(true, CommandConstants.CopyCompleted);
            }
            catch (OperationCanceledException)
            {
                Logger.CancellationRequested();
                throw;
            }
            catch (Exception exception)
            {
                Logger.CommandFailed(exception);
                if (readingSchema && reportSchemaFailure)
                {
                    Logger.CannotReadTableMetadata();
                    return new(false, CommandConstants.CannotReadSchema);
                }

                return new(false, CommandConstants.ErrorDuringCopy);
            }
        }

        private static async Task InsertThroughStaging(
            NpgsqlConnection connection,
            NpgsqlTransaction transaction,
            string quotedTable,
            string joinedColumns,
            (string Name, NpgsqlDbColumn Type)[] columns,
            Dictionary<string, object?>[] rows,
            CancellationToken cancellationToken)
        {
            string stageName = QuoteIdentifier($"commandq_bulk_{Guid.NewGuid():N}");
            string stageTable = $"pg_temp.{stageName}";

            // Copy only the selected column types. The target's constraints, identity
            // semantics and RLS checks are applied by the final INSERT.
            await using (var createStage = new NpgsqlCommand(
                $"CREATE TEMP TABLE {stageName} ON COMMIT DROP AS SELECT {joinedColumns} FROM {quotedTable} WITH NO DATA",
                connection, transaction))
            {
                await createStage.ExecuteNonQueryAsync(cancellationToken);
            }

            await WriteCopyRows(connection, stageTable, joinedColumns, columns, rows, cancellationToken);

            // Drop the staging relation immediately, even when the caller keeps
            // its transaction open. ON COMMIT DROP and rollback cover failures.
            await using var batch = new NpgsqlBatch(connection, transaction);
            batch.BatchCommands.Add(new NpgsqlBatchCommand(
                $"INSERT INTO {quotedTable} ({joinedColumns}) OVERRIDING SYSTEM VALUE SELECT {joinedColumns} FROM {stageTable}"));
            batch.BatchCommands.Add(new NpgsqlBatchCommand($"DROP TABLE {stageTable}"));
            await batch.ExecuteNonQueryAsync(cancellationToken);
        }

        private static async Task InsertBatches(
            NpgsqlConnection connection,
            NpgsqlTransaction transaction,
            string quotedTable,
            string joinedColumns,
            (string Name, NpgsqlDbColumn Type)[] columns,
            Dictionary<string, object?>[] rows,
            CancellationToken cancellationToken)
        {
            int batchCapacity = Math.Min(InsertBatchSize, Math.Max(1, InsertParameterLimit / columns.Length));
            string insertSql = $"INSERT INTO {quotedTable} ({joinedColumns}) OVERRIDING SYSTEM VALUE VALUES ";

            int offset = 0;
            while (offset < rows.Length)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int batchSize = Math.Min(batchCapacity, rows.Length - offset);
                int repetitions = (rows.Length - offset) / batchSize;
                await using var command = new NpgsqlCommand { Connection = connection, Transaction = transaction };
                var sql = new StringBuilder(insertSql);

                for (int rowIndex = 0; rowIndex < batchSize; rowIndex++)
                {
                    if (rowIndex > 0)
                        sql.Append(',');
                    sql.Append('(');

                    foreach (var column in columns)
                    {
                        sql.Append('$').Append(command.Parameters.Count + 1).Append(',');
                        var parameter = new NpgsqlParameter();
                        if (column.Type.NpgsqlDbType is { } dbType)
                            parameter.NpgsqlDbType = dbType;
                        else if (column.Type.DataTypeName is { } dataTypeName)
                            parameter.DataTypeName = dataTypeName;

                        command.Parameters.Add(parameter);
                    }

                    sql.Length--;
                    sql.Append(')');
                }

                command.CommandText = sql.ToString();
                bool prepare = repetitions >= 3;
                Exception? executionFailure = null;
                try
                {
                    for (int batchIndex = 0; batchIndex < repetitions; batchIndex++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        int parameterIndex = 0;
                        for (int rowIndex = 0; rowIndex < batchSize; rowIndex++)
                            foreach (var column in columns)
                                command.Parameters[parameterIndex++].Value = rows[offset + rowIndex][column.Name] ?? DBNull.Value;

                        if (prepare && batchIndex == 0)
                            await command.PrepareAsync(cancellationToken);

                        await command.ExecuteNonQueryAsync(cancellationToken);
                        offset += batchSize;
                    }
                }
                catch (Exception exception)
                {
                    executionFailure = exception;
                    throw;
                }
                finally
                {
                    // Generated SQL varies by table and batch shape. Reclaim its
                    // prepared statement instead of accumulating plans in the pool.
                    if (prepare && command.IsPrepared)
                    {
                        try
                        {
                            using var cleanupTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                            await command.UnprepareAsync(cleanupTimeout.Token);
                        }
                        catch (Exception cleanupException) when (executionFailure is not null)
                        {
                            executionFailure.Data["CommandQ.Persistence.UnprepareException"] = cleanupException;
                        }
                    }
                }
            }
        }

        private static async Task WriteCopyRows(
            NpgsqlConnection connection,
            string quotedTable,
            string joinedColumns,
            (string Name, NpgsqlDbColumn Type)[] columns,
            Dictionary<string, object?>[] rows,
            CancellationToken cancellationToken)
        {
            await using var writer = await connection.BeginBinaryImportAsync(
                $"COPY {quotedTable} ({joinedColumns}) FROM STDIN BINARY", cancellationToken);
            foreach (var row in rows)
            {
                await writer.StartRowAsync(cancellationToken);
                foreach (var column in columns)
                {
                    object? value = row[column.Name];
                    if (value is null)
                        await writer.WriteNullAsync(cancellationToken);
                    else if (column.Type.NpgsqlDbType is { } dbType)
                        await writer.WriteAsync(value, dbType, cancellationToken);
                    else if (string.Equals(column.Type.DataTypeName, "public.vector", StringComparison.Ordinal))
                        await writer.WriteAsync(value, "vector", cancellationToken);
                    else
                        await writer.WriteAsync(value, cancellationToken);
                }
            }

            await writer.CompleteAsync(cancellationToken);
        }

        private static string QuoteIdentifier(string identifier) => $"\"{identifier.Replace("\"", "\"\"")}\"";

        private async Task<List<object>> ExecuteCommand(QueryCommand command, CancellationToken cancellationToken)
        {
            using var linkedTokenSource = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                command.CancellationToken);
            return await Execute(
                command.Query,
                command.ReturnType,
                command.Parameters,
                linkedTokenSource.Token);
        }
    }
}
