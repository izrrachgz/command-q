using System.Data;
using System.Data.Common;
using System.Diagnostics;
using System.Globalization;
using Common.Enumerations;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Persistence.Migrations.Configuration;
using Persistence.Migrations.DependencyInjection;
using Persistence.Migrations.Models;
using Persistence.Repository;

namespace Persistence.Migrations.Execution;

internal sealed class MigrationRunner(
    MigrationBuilder registration, MigrationConnection settings, TimeProvider timeProvider, ILogger<MigrationRunner> logger)
{
    public async Task RunAsync(bool apply, CancellationToken cancellationToken)
    {
        var source = registration.Source ?? throw new InvalidOperationException("No migration scripts are registered.");
        string table = registration.HistoryTable ?? throw new InvalidOperationException("No migration history table is registered.");
        if (!Enum.IsDefined(settings.Engine) || string.IsNullOrWhiteSpace(settings.ConnectionString))
            throw new InvalidOperationException("Invalid migration database configuration.");

        IReadOnlyList<MigrationScript> scripts = await source.GetScriptsAsync(settings.Engine, cancellationToken);
        var connectionSettings = new DbConnectionStringBuilder { ConnectionString = settings.ConnectionString };
        // Session locks must never be returned to a pool, even after failed cleanup.
        connectionSettings["Pooling"] = false;
        using var repository = new WritableRepository(
            connectionSettings.ConnectionString, settings.Engine, NullLogger<WritableRepository>.Instance);
        if (repository.Db.Connection is not DbConnection connection)
            throw new InvalidOperationException("The migration provider must support DbConnection.");
        await connection.OpenAsync(cancellationToken);
        if (settings.Engine == DatabaseEngine.PgSql)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SET search_path TO public";
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        logger.Checking(registration.Owner, settings.Engine.ToString());

        var dialect = new MigrationDialect(settings.Engine, table);
        await using var session = new MigrationSession(connection, dialect);
        try
        {
            await session.AcquireAsync(cancellationToken);
            await EnsureOwnerAsync(session, apply, cancellationToken);
            var history = await ReadHistoryAsync(session, cancellationToken);
            ValidateHistory(scripts, history);

            if (history.Count == 0 && await session.CountUserTablesAsync(cancellationToken) > 2)
                throw new InvalidOperationException($"Migration history is empty but application tables exist for '{registration.Owner}'.");

            if (history.Count > 0)
            {
                string actualSchema = await session.ReadSchemaChecksumAsync(cancellationToken);
                if (actualSchema != history[^1].SchemaChecksum)
                    throw new InvalidOperationException($"Database schema drift detected for '{registration.Owner}' at migration {history[^1].Id}.");
            }

            if (!apply && history.Count != scripts.Count)
                throw new InvalidOperationException($"Pending migrations for '{registration.Owner}'.");

            foreach (MigrationScript script in scripts.Skip(history.Count))
            {
                logger.Applying(script.MigrationId, registration.Owner);
                long started = Stopwatch.GetTimestamp();
                // MySQL DDL implicitly commits. Record the attempt durably before executing it.
                await session.ExecuteAsync(dialect.InsertHistory, cancellationToken,
                    ("id", script.MigrationId), ("name", script.Name), ("checksum", script.Checksum),
                    ("utc", UtcValue()), ("duration", 0L), ("status", "Applying"), ("schema", string.Empty));
                await session.ExecuteAsync(script.Content, cancellationToken);
                string schemaChecksum = await session.ReadSchemaChecksumAsync(cancellationToken);
                long duration = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                await session.ExecuteAsync(dialect.CompleteHistory, cancellationToken,
                    ("id", script.MigrationId), ("utc", UtcValue()), ("duration", duration), ("schema", schemaChecksum));
                logger.Executed(script.MigrationId, registration.Owner, duration);
            }

            await session.CommitAsync(cancellationToken);
        }
        catch (Exception exception)
        {
            await session.RollbackPreservingOriginalAsync(exception);
            throw;
        }

        logger.Verified(registration.Owner, scripts[^1].MigrationId);
    }

    private object UtcValue()
    {
        DateTime utc = timeProvider.GetUtcNow().UtcDateTime;
        return settings.Engine == DatabaseEngine.SqLite
            ? utc.ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'", CultureInfo.InvariantCulture)
            : utc;
    }

    private async Task EnsureOwnerAsync(MigrationSession session, bool apply, CancellationToken cancellationToken)
    {
        MigrationDialect dialect = session.Dialect;
        bool hasOwner = await session.TableExistsAsync("MigrationDatabaseOwner", cancellationToken);
        if (!hasOwner)
        {
            if (!apply || await session.HasUserTablesAsync(cancellationToken))
                throw new InvalidOperationException($"Database for '{registration.Owner}' has no ownership record. Initialize a dedicated empty database.");
            await session.ExecuteAsync(dialect.CreateOwner, cancellationToken);
            await session.ExecuteAsync(dialect.InsertOwner, cancellationToken, ("owner", registration.Owner));
            await session.ExecuteAsync(dialect.CreateHistory, cancellationToken);
        }

        var owners = await session.ReadAsync(dialect.ReadOwner, cancellationToken, reader => reader.GetString(0));
        if (owners.Count != 1 || owners[0] != registration.Owner)
            throw new InvalidOperationException($"Database ownership mismatch for '{registration.Owner}'.");
        if (!await session.TableExistsAsync(registration.HistoryTable!, cancellationToken))
            throw new InvalidOperationException($"Migration history table missing for '{registration.Owner}'.");
    }

    private static Task<List<HistoryEntry>> ReadHistoryAsync(MigrationSession session, CancellationToken cancellationToken) =>
        session.ReadAsync(session.Dialect.ReadHistory, cancellationToken, reader => new HistoryEntry(
            Convert.ToInt64(reader.GetValue(0), CultureInfo.InvariantCulture),
            reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetString(4)));

    private static void ValidateHistory(IReadOnlyList<MigrationScript> scripts, List<HistoryEntry> history)
    {
        if (history.Count > scripts.Count) throw new InvalidOperationException("Database migration history is ahead of the available scripts.");
        for (int index = 0; index < history.Count; index++)
        {
            HistoryEntry entry = history[index];
            MigrationScript script = scripts[index];
            if (entry.Status != "Applied") throw new InvalidOperationException($"Migration {entry.Id} was interrupted. Database recovery is required.");
            if (entry.Id != script.MigrationId || entry.Name != script.Name || entry.Checksum != script.Checksum)
                throw new InvalidOperationException($"Migration history mismatch at ID {script.MigrationId}.");
        }
    }

    private sealed record HistoryEntry(long Id, string Name, string Checksum, string Status, string SchemaChecksum);
}
