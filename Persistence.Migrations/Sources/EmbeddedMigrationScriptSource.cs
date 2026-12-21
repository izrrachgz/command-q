using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Globalization;
using Common.Enumerations;
using Persistence.Migrations.Models;

namespace Persistence.Migrations.Sources;

/// <summary>Discovers conventionally named, application-owned embedded SQL scripts.</summary>
public sealed class EmbeddedMigrationScriptSource(Assembly assembly, string resourceRoot = "Migrations")
{
    public async Task<IReadOnlyList<MigrationScript>> GetScriptsAsync(DatabaseEngine engine, CancellationToken cancellationToken = default)
    {
        string prefix = $"{assembly.GetName().Name}.{resourceRoot}.{engine}.";
        var scripts = new List<MigrationScript>();
        foreach (string resourceName in assembly.GetManifestResourceNames().Where(name => name.StartsWith(prefix, StringComparison.Ordinal)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            string name = resourceName[prefix.Length..];
            if (!name.StartsWith("migration-", StringComparison.Ordinal) || !name.EndsWith(".sql", StringComparison.Ordinal) ||
                !long.TryParse(name.AsSpan(10, name.Length - 14), NumberStyles.None, CultureInfo.InvariantCulture, out long id) ||
                id <= 0 || name != $"migration-{id}.sql")
            {
                throw new InvalidOperationException($"Invalid migration resource '{resourceName}'. Expected migration-N.sql.");
            }

            await using Stream stream = assembly.GetManifestResourceStream(resourceName)
                ?? throw new InvalidOperationException($"Missing migration resource '{resourceName}'.");
            using var reader = new StreamReader(stream, Encoding.UTF8);
            string content = (await reader.ReadToEndAsync(cancellationToken)).ReplaceLineEndings("\n");
            if (string.IsNullOrWhiteSpace(content)) throw new InvalidOperationException($"Empty migration '{name}'.");
            string checksum = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content)));
            scripts.Add(new MigrationScript(id, name, content, checksum));
        }

        scripts.Sort((left, right) => left.MigrationId.CompareTo(right.MigrationId));
        if (scripts.Count == 0) throw new InvalidOperationException($"No migrations found for '{engine}' in '{prefix}'.");
        for (int index = 0; index < scripts.Count; index++)
        {
            if (scripts[index].MigrationId != index + 1)
                throw new InvalidOperationException($"Expected migration ID {index + 1} for '{engine}'.");
        }
        return scripts;
    }
}
