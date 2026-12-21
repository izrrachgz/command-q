namespace Persistence.Migrations.Models;

public sealed record MigrationScript(long MigrationId, string Name, string Content, string Checksum);
