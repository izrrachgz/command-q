using System.Data;
using System.Data.Common;

namespace Persistence.Repository.Command;

internal static class CommandConnection
{
    private const string DisposeExceptionKey = "CommandQ.Persistence.ConnectionDisposeException";

    public static async Task<IDbConnection> OpenAsync(
        string connectionString, Func<string, DbConnection> createConnection, CancellationToken cancellationToken)
    {
        var connection = createConnection(connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken);
            return connection;
        }
        catch (Exception openException)
        {
            try
            {
                await connection.DisposeAsync();
            }
            catch (Exception disposeException)
            {
                openException.Data[DisposeExceptionKey] = disposeException;
            }

            throw;
        }
    }
}
