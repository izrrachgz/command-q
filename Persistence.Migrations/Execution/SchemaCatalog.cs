namespace Persistence.Migrations.Execution;

// Stable schema metadata only. Data row counts, statistics and sequence values
// change during normal operation and must not participate in the checksum.
internal static class SchemaCatalog
{
    public static readonly string[] Sqlite =
    [
        "SELECT type, name, tbl_name, sql FROM sqlite_master WHERE name NOT LIKE 'sqlite_%' ORDER BY type, name"
    ];

    public static readonly string[] Postgres =
    [
        """
        SELECT n.nspname,c.relname,c.relkind,c.relrowsecurity,c.relforcerowsecurity,a.attname,
            pg_catalog.format_type(a.atttypid,a.atttypmod),a.attnotnull,a.attidentity,a.attgenerated,
            pg_get_expr(d.adbin,d.adrelid)
        FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
        JOIN pg_attribute a ON a.attrelid=c.oid AND a.attnum>0 AND NOT a.attisdropped
        LEFT JOIN pg_attrdef d ON d.adrelid=c.oid AND d.adnum=a.attnum
        WHERE c.relkind IN ('r','p','v','m') AND n.nspname NOT IN ('information_schema','pg_catalog')
        AND n.nspname NOT LIKE 'pg_%' ORDER BY n.nspname,c.relname,a.attnum
        """,
        """
        SELECT n.nspname,t.relname,i.relname,pg_get_indexdef(i.oid),x.indisvalid,x.indisready
        FROM pg_index x JOIN pg_class i ON i.oid=x.indexrelid JOIN pg_class t ON t.oid=x.indrelid
        JOIN pg_namespace n ON n.oid=t.relnamespace
        WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname NOT LIKE 'pg_%'
        ORDER BY n.nspname,t.relname,i.relname
        """,
        """
        SELECT n.nspname,c.relname,k.conname,pg_get_constraintdef(k.oid),k.convalidated
        FROM pg_constraint k JOIN pg_class c ON c.oid=k.conrelid JOIN pg_namespace n ON n.oid=c.relnamespace
        WHERE n.nspname NOT IN ('pg_catalog','information_schema') AND n.nspname NOT LIKE 'pg_%'
        ORDER BY n.nspname,c.relname,k.conname
        """,
        """
        SELECT schemaname,tablename,policyname,permissive,roles::text,cmd,qual,with_check FROM pg_policies
        WHERE schemaname NOT LIKE 'pg_%' ORDER BY schemaname,tablename,policyname
        """
    ];

    public static readonly string[] SqlServer =
    [
        """
        SELECT SCHEMA_NAME(t.schema_id),t.name,c.name,TYPE_NAME(c.user_type_id),c.max_length,c.precision,c.scale,
            c.is_nullable,c.is_identity,c.is_computed,d.definition,cc.definition
        FROM sys.tables t JOIN sys.columns c ON c.object_id=t.object_id
        LEFT JOIN sys.default_constraints d ON d.object_id=c.default_object_id
        LEFT JOIN sys.computed_columns cc ON cc.object_id=c.object_id AND cc.column_id=c.column_id
        WHERE t.is_ms_shipped=0 ORDER BY SCHEMA_NAME(t.schema_id),t.name,c.column_id
        """,
        """
        SELECT SCHEMA_NAME(t.schema_id),t.name,i.name,i.type,i.is_unique,i.is_primary_key,i.is_unique_constraint,
            i.is_disabled,i.filter_definition,ic.key_ordinal,ic.is_descending_key,ic.is_included_column,c.name
        FROM sys.tables t JOIN sys.indexes i ON i.object_id=t.object_id
        JOIN sys.index_columns ic ON ic.object_id=i.object_id AND ic.index_id=i.index_id
        JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id
        WHERE t.is_ms_shipped=0 AND i.index_id>0 ORDER BY SCHEMA_NAME(t.schema_id),t.name,i.name,ic.index_column_id
        """,
        """
        SELECT SCHEMA_NAME(t.schema_id),t.name,k.name,k.definition,k.is_disabled,k.is_not_trusted
        FROM sys.check_constraints k JOIN sys.tables t ON t.object_id=k.parent_object_id
        ORDER BY SCHEMA_NAME(t.schema_id),t.name,k.name
        """,
        """
        SELECT SCHEMA_NAME(t.schema_id),t.name,k.name,c.name,SCHEMA_NAME(r.schema_id),r.name,rc.name,
            k.delete_referential_action,k.update_referential_action,k.is_disabled,k.is_not_trusted
        FROM sys.foreign_keys k JOIN sys.foreign_key_columns fc ON fc.constraint_object_id=k.object_id
        JOIN sys.tables t ON t.object_id=fc.parent_object_id JOIN sys.tables r ON r.object_id=fc.referenced_object_id
        JOIN sys.columns c ON c.object_id=t.object_id AND c.column_id=fc.parent_column_id
        JOIN sys.columns rc ON rc.object_id=r.object_id AND rc.column_id=fc.referenced_column_id
        ORDER BY SCHEMA_NAME(t.schema_id),t.name,k.name,fc.constraint_column_id
        """,
        """
        SELECT SCHEMA_NAME(p.schema_id),p.name,p.is_enabled,OBJECT_SCHEMA_NAME(pr.target_object_id),
            OBJECT_NAME(pr.target_object_id),pr.predicate_definition,pr.predicate_type,pr.operation
        FROM sys.security_policies p JOIN sys.security_predicates pr ON pr.object_id=p.object_id
        ORDER BY SCHEMA_NAME(p.schema_id),p.name,pr.security_predicate_id
        """
    ];

    public static readonly string[] MySql =
    [
        """
        SELECT TABLE_NAME,COLUMN_NAME,COLUMN_TYPE,IS_NULLABLE,COLUMN_DEFAULT,EXTRA,GENERATION_EXPRESSION,COLLATION_NAME
        FROM information_schema.COLUMNS WHERE TABLE_SCHEMA=DATABASE() ORDER BY TABLE_NAME,ORDINAL_POSITION
        """,
        """
        SELECT TABLE_NAME,INDEX_NAME,NON_UNIQUE,SEQ_IN_INDEX,COLUMN_NAME,COLLATION,SUB_PART,INDEX_TYPE,IS_VISIBLE,EXPRESSION
        FROM information_schema.STATISTICS WHERE TABLE_SCHEMA=DATABASE() ORDER BY TABLE_NAME,INDEX_NAME,SEQ_IN_INDEX
        """,
        """
        SELECT TABLE_NAME,CONSTRAINT_NAME,CONSTRAINT_TYPE,ENFORCED FROM information_schema.TABLE_CONSTRAINTS
        WHERE TABLE_SCHEMA=DATABASE() ORDER BY TABLE_NAME,CONSTRAINT_NAME
        """,
        """
        SELECT TABLE_NAME,CONSTRAINT_NAME,COLUMN_NAME,REFERENCED_TABLE_NAME,REFERENCED_COLUMN_NAME
        FROM information_schema.KEY_COLUMN_USAGE WHERE TABLE_SCHEMA=DATABASE()
        ORDER BY TABLE_NAME,CONSTRAINT_NAME,ORDINAL_POSITION
        """,
        """
        SELECT CONSTRAINT_NAME,CHECK_CLAUSE FROM information_schema.CHECK_CONSTRAINTS
        WHERE CONSTRAINT_SCHEMA=DATABASE() ORDER BY CONSTRAINT_NAME
        """,
        """
        SELECT TABLE_NAME,CONSTRAINT_NAME,UPDATE_RULE,DELETE_RULE FROM information_schema.REFERENTIAL_CONSTRAINTS
        WHERE CONSTRAINT_SCHEMA=DATABASE() ORDER BY TABLE_NAME,CONSTRAINT_NAME
        """
    ];
}
