using System.Reflection;
using Persistence.Migrations.Configuration;
using Persistence.Migrations.Sources;

namespace Persistence.Migrations.DependencyInjection;

/// <summary>Registers the script source and history table for a named database.</summary>
public sealed class MigrationBuilder
{
    internal MigrationBuilder(string owner, Func<IServiceProvider, MigrationConnection> connectionFactory)
    {
        Owner = owner;
        ConnectionFactory = connectionFactory;
    }

    internal string Owner { get; }
    internal Func<IServiceProvider, MigrationConnection> ConnectionFactory { get; }
    internal EmbeddedMigrationScriptSource? Source { get; private set; }
    internal string? HistoryTable { get; private set; }

    public MigrationBuilder AddEmbeddedScripts<TAssemblyMarker>(string resourceRoot = "Migrations")
    {
        return AddEmbeddedScripts(typeof(TAssemblyMarker).Assembly, resourceRoot);
    }

    public MigrationBuilder AddEmbeddedScripts(Assembly assembly, string resourceRoot = "Migrations")
    {
        Source = new EmbeddedMigrationScriptSource(assembly, resourceRoot);
        return this;
    }

    public MigrationBuilder UseHistoryTable(string tableName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tableName);
        if (tableName.Length > 63 || !char.IsAsciiLetter(tableName[0]) ||
            tableName.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '_') ||
            tableName.Equals("MigrationDatabaseOwner", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Invalid migration history table name.", nameof(tableName));
        }
        HistoryTable = tableName;
        return this;
    }
}
