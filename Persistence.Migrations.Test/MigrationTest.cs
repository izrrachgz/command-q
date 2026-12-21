using Common.Enumerations;
using Microsoft.Extensions.DependencyInjection;
using Persistence.Migrations.Configuration;
using Persistence.Migrations.Extensions;
using System.Data.SQLite;

namespace Persistence.Migrations.Test;

public sealed class MigrationTest : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"commandq-migrations-{Guid.NewGuid():N}.db");
    private string ConnectionString => $"Data Source={_path};Version=3;Pooling=False;Foreign Keys=True;";

    [Fact]
    public async Task RepeatedExecutionVerifiesHistoryAndRejectsSchemaDrift()
    {
        var token = TestContext.Current.CancellationToken;
        await using var services = CreateServices("Back");
        await services.RunMigrationsAsync("Back", token);
        await services.RunMigrationsAsync("Back", token);
        await services.VerifyMigrationsAsync("Back", token);

        await using var connection = new SQLiteConnection(ConnectionString);
        await connection.OpenAsync(token);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM TestMigrationRecord WHERE Status = 'Applied' AND LENGTH(Checksum) = 64";
        Assert.Equal(2L, Convert.ToInt64(await command.ExecuteScalarAsync(token)));
        command.CommandText = "DROP INDEX IX_Probe_Value";
        await command.ExecuteNonQueryAsync(token);
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => services.RunMigrationsAsync("Back", token));
        Assert.Contains("schema drift", failure.Message);
    }

    [Fact]
    public async Task DatabaseOwnerIsExclusive()
    {
        var token = TestContext.Current.CancellationToken;
        await using var first = CreateServices("Back");
        await using var second = CreateServices("Captcha");
        await first.RunMigrationsAsync("Back", token);
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => second.RunMigrationsAsync("Captcha", token));
        Assert.Contains("ownership mismatch", failure.Message);
    }

    [Fact]
    public async Task FailureRollsBackSchemaAndHistory()
    {
        var token = TestContext.Current.CancellationToken;
        await using var broken = CreateServices("Back", "Broken");
        await Assert.ThrowsAnyAsync<Exception>(() => broken.RunMigrationsAsync("Back", token));
        await using var services = CreateServices("Back");
        await services.RunMigrationsAsync("Back", token);
        await services.VerifyMigrationsAsync("Back", token);
    }

    [Fact]
    public async Task ConcurrentMigratorsApplyEachScriptOnce()
    {
        var token = TestContext.Current.CancellationToken;
        await using var first = CreateServices("Back");
        await using var second = CreateServices("Back");
        await Task.WhenAll(first.RunMigrationsAsync("Back", token), second.RunMigrationsAsync("Back", token));
        await first.VerifyMigrationsAsync("Back", token);
    }

    [Theory]
    [InlineData("UPDATE TestMigrationRecord SET Checksum='invalid' WHERE MigrationId=1", "history mismatch")]
    [InlineData("DELETE FROM TestMigrationRecord", "history is empty")]
    [InlineData("DELETE FROM TestMigrationRecord WHERE MigrationId=1", "history mismatch")]
    [InlineData("UPDATE TestMigrationRecord SET Status='Applying' WHERE MigrationId=1", "was interrupted")]
    [InlineData("INSERT INTO TestMigrationRecord SELECT 3, Name, Checksum, AppliedUtc, DurationMs, Status, SchemaChecksum FROM TestMigrationRecord WHERE MigrationId=1", "ahead of")]
    public async Task InvalidHistoryFailsClosed(string sql, string expected)
    {
        var token = TestContext.Current.CancellationToken;
        await using var services = CreateServices("Back");
        await services.RunMigrationsAsync("Back", token);
        await using var connection = new SQLiteConnection(ConnectionString);
        await connection.OpenAsync(token);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(token);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => services.RunMigrationsAsync("Back", token));
        Assert.Contains(expected, error.Message);
    }

    [Fact]
    public async Task CancellationAbortsBeforeDatabaseInitialization()
    {
        await using var services = CreateServices("Back");
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => services.RunMigrationsAsync("Back", cancelled.Token));
        Assert.False(File.Exists(_path));
    }

    private ServiceProvider CreateServices(string owner, string source = "Migrations")
    {
        var services = new ServiceCollection();
        services.AddSingleton(typeof(Microsoft.Extensions.Logging.ILogger<>), typeof(Microsoft.Extensions.Logging.Abstractions.NullLogger<>));
        services.AddCommandQMigrations(owner, _ => new MigrationConnection(DatabaseEngine.SqLite, ConnectionString))
            .AddEmbeddedScripts<MigrationTest>(source).UseHistoryTable("TestMigrationRecord");
        return services.BuildServiceProvider();
    }

    public void Dispose()
    {
        if (File.Exists(_path)) File.Delete(_path);
    }
}
