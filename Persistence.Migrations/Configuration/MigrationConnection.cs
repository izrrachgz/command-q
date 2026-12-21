using Common.Enumerations;
using System.Data.Common;
using Microsoft.Extensions.Configuration;

namespace Persistence.Migrations.Configuration;

/// <summary>Connection settings for one independently owned database.</summary>
public sealed class MigrationConnection(DatabaseEngine engine, string connectionString)
{
    public DatabaseEngine Engine { get; } = engine;
    public string ConnectionString { get; } = connectionString;

    public static MigrationConnection FromConfiguration(
        IConfiguration section, string defaultConnectionString, string contentRootPath)
    {
        var engine = section.GetValue("Engine", DatabaseEngine.SqLite);
        string connection = section["ConnectionString"] ?? defaultConnectionString;
        if (engine == DatabaseEngine.SqLite)
        {
            var builder = new DbConnectionStringBuilder { ConnectionString = connection };
            if (builder.TryGetValue("Data Source", out object? value) && value is string path &&
                !string.IsNullOrWhiteSpace(path) && path != ":memory:")
            {
                string fullPath = Path.GetFullPath(path, contentRootPath);
                Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
                builder["Data Source"] = fullPath;
                connection = builder.ConnectionString;
            }
        }

        return new MigrationConnection(engine, connection);
    }
}
