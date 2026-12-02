using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using Persistence.Repository.Command;

namespace Persistence.Test;

public sealed class CommandConnectionTest
{
    [Fact]
    public async Task Open_Should_Transfer_Connection_Ownership_After_Success()
    {
        var connection = new TrackingConnection();
        using var opened = await CommandConnection.OpenAsync(string.Empty, _ => connection, TestContext.Current.CancellationToken);

        Assert.Same(connection, opened);
        Assert.False(connection.WasDisposed);
    }

    [Fact]
    public async Task Open_Should_Dispose_The_Connection_And_Preserve_The_Open_Failure()
    {
        var failure = new InvalidOperationException("Open failed.");
        var cleanupFailure = new IOException("Dispose failed.");
        using var connection = new TrackingConnection(failure, cleanupFailure);

        var actual = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            CommandConnection.OpenAsync(string.Empty, _ => connection, TestContext.Current.CancellationToken));

        Assert.Same(failure, actual);
        Assert.True(connection.WasDisposed);
        Assert.Contains(cleanupFailure, actual.Data.Values.Cast<object>());
    }

    [Fact]
    public async Task Open_Should_Dispose_The_Connection_When_Cancelled()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        using var connection = new TrackingConnection();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            CommandConnection.OpenAsync(string.Empty, _ => connection, cancellation.Token));

        Assert.True(connection.WasDisposed);
    }

    private sealed class TrackingConnection(Exception? openFailure = null, Exception? cleanupFailure = null) : DbConnection
    {
        [AllowNull]
        public override string ConnectionString { get; set; } = string.Empty;
        public override string Database => string.Empty;
        public override string DataSource => string.Empty;
        public override string ServerVersion => string.Empty;
        public override ConnectionState State => ConnectionState.Closed;
        public bool WasDisposed { get; private set; }

        public override Task OpenAsync(CancellationToken cancellationToken) =>
            cancellationToken.IsCancellationRequested ? Task.FromCanceled(cancellationToken) :
            openFailure is null ? Task.CompletedTask : Task.FromException(openFailure);

        public override ValueTask DisposeAsync()
        {
            Dispose();
            return cleanupFailure is null ? ValueTask.CompletedTask : ValueTask.FromException(cleanupFailure);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                WasDisposed = true;
            base.Dispose(disposing);
        }

        public override void Close() => throw new NotSupportedException();
        public override void Open() => throw new NotSupportedException();
        public override void ChangeDatabase(string databaseName) => throw new NotSupportedException();
        protected override DbCommand CreateDbCommand() => throw new NotSupportedException();
        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => throw new NotSupportedException();
    }
}
