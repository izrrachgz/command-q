using Microsoft.Extensions.Logging;

namespace Persistence.Migrations.Execution;

internal static partial class MigrationLog
{
    [LoggerMessage(EventId = 401000, Level = LogLevel.Information, Message = "Checking migrations for {Owner} ({Engine})")]
    public static partial void Checking(this ILogger logger, string owner, string engine);

    [LoggerMessage(EventId = 401001, Level = LogLevel.Information, Message = "Applying migration {MigrationId} for {Owner}")]
    public static partial void Applying(this ILogger logger, long migrationId, string owner);

    [LoggerMessage(EventId = 401003, Level = LogLevel.Information, Message = "Executed migration {MigrationId} for {Owner} in {DurationMs}ms")]
    public static partial void Executed(this ILogger logger, long migrationId, string owner, long durationMs);

    [LoggerMessage(EventId = 401002, Level = LogLevel.Information, Message = "Migration history and schema verified for {Owner} through {MigrationId}")]
    public static partial void Verified(this ILogger logger, string owner, long migrationId);
}
