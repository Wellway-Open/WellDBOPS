using System.Text;
using Npgsql;
using System.Data.Common;
using WellDBOPS.Infrastructure.ValueObjects;

namespace WellDBOPS.Infrastructure.Implementations;

public sealed partial class PostgreSqlDatabaseOperations : DatabaseOperations
{
    protected override DbConnection Connect(string connectionString, string? database = null)
    {
        var options = new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false };
        if (database != null) options.Database = database;
        return new NpgsqlConnection(options.ConnectionString);
    }

    protected override string Quote(string name)
    {
        if (Encoding.UTF8.GetByteCount(name) > 63 || name.Contains('\0'))
            throw new ArgumentException("PostgreSQL 标识符无效或超过 63 字节。");
        return new NpgsqlCommandBuilder().QuoteIdentifier(name);
    }

    protected override async Task RenameDatabaseAsync(string connectionString, string source, string target)
    {
        if (source is "template0" or "template1" or "postgres")
            throw new InvalidOperationException("禁止重命名维护库或模板库。");
        await using var db = Connect(connectionString, "postgres");
        await db.OpenAsync();
        await ExecuteAsync(db, $"ALTER DATABASE {Quote(source)} RENAME TO {Quote(target)}");
    }

    public override async Task<IReadOnlyList<DatabaseDefinition>> GetDatabasesAsync(string connectionString)
    {
        await using var db = Connect(connectionString);
        await db.OpenAsync();
        return await QueryAsync(db, """
            SELECT datname, pg_encoding_to_char(encoding), datcollate FROM pg_database
            WHERE datallowconn AND NOT datistemplate AND has_database_privilege(oid,'CONNECT') ORDER BY datname
            """, r => new DatabaseDefinition(r.GetString(0), Text(r, 1), Text(r, 2), null));
    }

    protected override async Task<IReadOnlyList<TableIdentifier>> ListTablesAsync(DbConnection db, string database) =>
        await QueryAsync(db, """
            SELECT table_schema, table_name FROM information_schema.tables
            WHERE table_type='BASE TABLE' AND table_schema NOT IN ('pg_catalog','information_schema')
            ORDER BY table_schema,table_name
            """, r => new TableIdentifier(database, r.GetString(0), r.GetString(1)));

    protected override async Task<TableDefinition> DescribeAsync(DbConnection db, TableIdentifier table)
    {
        var relation = Qualified(table);
        var columns = await QueryAsync(db, """
            SELECT a.attname, format_type(a.atttypid,a.atttypmod), NOT a.attnotnull,
                   pg_get_expr(d.adbin,d.adrelid),
                   EXISTS (SELECT FROM pg_index i WHERE i.indrelid=a.attrelid AND i.indisprimary
                           AND a.attnum=ANY(i.indkey)),
                   a.attidentity<>'' OR pg_get_serial_sequence(@p0,a.attname) IS NOT NULL
            FROM pg_attribute a LEFT JOIN pg_attrdef d ON d.adrelid=a.attrelid AND d.adnum=a.attnum
            WHERE a.attrelid=to_regclass(@p0) AND a.attnum>0 AND NOT a.attisdropped ORDER BY a.attnum
            """, Column, relation);
        var indexes = await IndexesAsync(db, """
            SELECT c.relname, pg_get_indexdef(i.indexrelid,k.n,true), i.indisunique,i.indisprimary
            FROM pg_index i JOIN pg_class c ON c.oid=i.indexrelid
            CROSS JOIN LATERAL generate_series(1,i.indnkeyatts) k(n)
            WHERE i.indrelid=to_regclass(@p0) ORDER BY c.relname,k.n
            """, relation);
        var estimate = await ScalarAsync(db, """
            SELECT reltuples::bigint FROM pg_class WHERE oid=to_regclass(@p0) AND reltuples>=0
            """, relation);
        return new(table, columns, indexes, (long?)estimate, false, null);
    }
}
