using Common.Enumerations;

namespace Persistence.Migrations.Execution;

internal sealed class MigrationDialect(DatabaseEngine engine, string historyTable)
{
    public DatabaseEngine Engine => engine;
    private string Quote(string name) => engine switch
    {
        DatabaseEngine.MsSql => $"[{name}]",
        DatabaseEngine.MySql => $"`{name}`",
        _ => $"\"{name}\""
    };

    private string Table(string name) => engine == DatabaseEngine.MsSql ? $"dbo.{Quote(name)}" :
        engine == DatabaseEngine.PgSql ? $"public.{Quote(name)}" : Quote(name);
    private string OwnerTable => Table("MigrationDatabaseOwner");
    private string History => Table(historyTable);
    private string UtcType => engine switch
    {
        DatabaseEngine.PgSql => "TIMESTAMPTZ(6)",
        DatabaseEngine.MsSql => "DATETIME2(6)",
        DatabaseEngine.MySql => "DATETIME(6)",
        _ => "TEXT"
    };
    private string MySqlEngine => engine == DatabaseEngine.MySql ? " ENGINE=InnoDB" : string.Empty;

    public string CreateOwner => $"CREATE TABLE {OwnerTable} ({Quote("Id")} INT NOT NULL PRIMARY KEY, {Quote("Owner")} VARCHAR(128) NOT NULL){MySqlEngine}";
    public string InsertOwner => $"INSERT INTO {OwnerTable} ({Quote("Id")}, {Quote("Owner")}) VALUES (1, @owner)";
    public string ReadOwner => $"SELECT {Quote("Owner")} FROM {OwnerTable}";
    public string CreateHistory => $"""
        CREATE TABLE {History} (
            {Quote("MigrationId")} BIGINT NOT NULL PRIMARY KEY,
            {Quote("Name")} VARCHAR(256) NOT NULL,
            {Quote("Checksum")} VARCHAR(64) NOT NULL,
            {Quote("AppliedUtc")} {UtcType} NOT NULL,
            {Quote("DurationMs")} BIGINT NOT NULL,
            {Quote("Status")} VARCHAR(16) NOT NULL,
            {Quote("SchemaChecksum")} VARCHAR(64) NOT NULL
        ){MySqlEngine}
        """;
    public string InsertHistory => $"""
        INSERT INTO {History} ({Quote("MigrationId")}, {Quote("Name")}, {Quote("Checksum")}, {Quote("AppliedUtc")},
            {Quote("DurationMs")}, {Quote("Status")}, {Quote("SchemaChecksum")})
        VALUES (@id, @name, @checksum, @utc, @duration, @status, @schema)
        """;
    public string CompleteHistory => $"""
        UPDATE {History} SET {Quote("AppliedUtc")} = @utc, {Quote("DurationMs")} = @duration,
            {Quote("Status")} = 'Applied', {Quote("SchemaChecksum")} = @schema
        WHERE {Quote("MigrationId")} = @id
        """;
    public string ReadHistory => $"""
        SELECT {Quote("MigrationId")}, {Quote("Name")}, {Quote("Checksum")}, {Quote("Status")}, {Quote("SchemaChecksum")}
        FROM {History} ORDER BY {Quote("MigrationId")}
        """;

    public string? ConfigureSessionSql => engine switch
    {
        DatabaseEngine.PgSql => "SET search_path TO public; SET lock_timeout = '5s'; SET statement_timeout = '120s';",
        DatabaseEngine.MsSql => "SET LOCK_TIMEOUT 5000;",
        DatabaseEngine.MySql => "SET SESSION default_storage_engine = InnoDB; SET SESSION lock_wait_timeout = 5;",
        _ => null
    };

    public string? LockSql => engine switch
    {
        DatabaseEngine.PgSql => "SELECT pg_advisory_lock(572415881)",
        DatabaseEngine.MsSql => """
            DECLARE @result INT;
            EXEC @result = sys.sp_getapplock @Resource = 'CommandQ.Migrations', @LockMode = 'Exclusive',
                @LockOwner = 'Session', @LockTimeout = 60000, @DbPrincipal = 'public';
            SELECT @result;
            """,
        DatabaseEngine.MySql => "SELECT GET_LOCK(SHA2(CONCAT('CommandQ.Migrations:', DATABASE()), 256), 60)",
        _ => null
    };

    public string TableExists => engine switch
    {
        DatabaseEngine.PgSql => "SELECT COUNT(*) FROM pg_catalog.pg_tables WHERE schemaname = 'public' AND tablename = @table",
        DatabaseEngine.MsSql => "SELECT COUNT(*) FROM sys.tables WHERE schema_id = SCHEMA_ID('dbo') AND name = @table",
        DatabaseEngine.MySql => "SELECT COUNT(*) FROM information_schema.tables WHERE table_schema = DATABASE() AND table_name = @table",
        _ => "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = @table"
    };

    public string UserTableCount => engine switch
    {
        DatabaseEngine.PgSql => """
            SELECT COUNT(*) FROM pg_class c JOIN pg_namespace n ON c.relnamespace = n.oid
            WHERE c.relkind IN ('r','p','v','m') AND n.nspname NOT IN ('pg_catalog','information_schema')
            AND n.nspname NOT LIKE 'pg_%'
            AND NOT EXISTS (SELECT 1 FROM pg_depend d WHERE d.classid = 'pg_class'::regclass AND d.objid = c.oid AND d.deptype = 'e')
            """,
        DatabaseEngine.MsSql => "SELECT COUNT(*) FROM sys.objects WHERE type IN ('U','V') AND is_ms_shipped = 0",
        DatabaseEngine.MySql => "SELECT COUNT(*) FROM information_schema.tables WHERE table_schema = DATABASE()",
        _ => "SELECT COUNT(*) FROM sqlite_master WHERE type IN ('table','view') AND name NOT LIKE 'sqlite_%'"
    };

    public IReadOnlyList<string> SchemaQueries => engine switch
    {
        DatabaseEngine.PgSql => SchemaCatalog.Postgres,
        DatabaseEngine.MsSql => SchemaCatalog.SqlServer,
        DatabaseEngine.MySql => SchemaCatalog.MySql,
        _ => SchemaCatalog.Sqlite
    };
}
