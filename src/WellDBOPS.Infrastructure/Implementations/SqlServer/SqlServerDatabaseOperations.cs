using Microsoft.Data.SqlClient;
using System.Data.Common;
using WellDBOPS.Infrastructure.ValueObjects;

namespace WellDBOPS.Infrastructure.Implementations;

public sealed partial class SqlServerDatabaseOperations : DatabaseOperations
{
    protected override DbConnection Connect(string connectionString, string? database = null)
    {
        var options = new SqlConnectionStringBuilder(connectionString) { Pooling = false };
        if (database != null) options.InitialCatalog = database;
        return new SqlConnection(options.ConnectionString);
    }

    protected override string CountExpression => "COUNT_BIG(*)";

    protected override string Quote(string name)
    {
        if (name.Length > 128 || name.Contains('\0')) throw new ArgumentException("SQL Server 标识符无效。");
        return "[" + name.Replace("]", "]]") + "]";
    }

    protected override async Task RenameDatabaseAsync(string connectionString, string source, string target)
    {
        await using var db = Connect(connectionString, "master");
        await db.OpenAsync();
        if (await ScalarAsync(db, "SELECT 1 FROM sys.databases WHERE name=@p0 AND database_id>4", source) == null)
            throw new InvalidOperationException("找不到可重命名的用户数据库。");
        await ExecuteAsync(db, $"ALTER DATABASE {Quote(source)} MODIFY NAME = {Quote(target)}");
    }

    protected override Task RenameTableAsync(DbConnection db, TableIdentifier table, string target)
    {
        _ = Quote(target);
        return ExecuteAsync(db, "EXEC sys.sp_rename @p0, @p1, 'OBJECT'", Qualified(table), target);
    }

    public override async Task<IReadOnlyList<DatabaseDefinition>> GetDatabasesAsync(string connectionString)
    {
        await using var db = Connect(connectionString);
        await db.OpenAsync();
        return await QueryAsync(db, """
            SELECT name,collation_name FROM sys.databases WHERE HAS_DBACCESS(name)=1 ORDER BY name
            """, r => new DatabaseDefinition(r.GetString(0), null, Text(r, 1), null));
    }

    protected override async Task<IReadOnlyList<TableIdentifier>> ListTablesAsync(DbConnection db, string database) =>
        await QueryAsync(db, """
            SELECT SCHEMA_NAME(schema_id),name FROM sys.tables WHERE is_ms_shipped=0 ORDER BY 1,2
            """, r => new TableIdentifier(database, r.GetString(0), r.GetString(1)));

    protected override async Task<TableDefinition> DescribeAsync(DbConnection db, TableIdentifier table)
    {
        var name = Qualified(table);
        var columns = await QueryAsync(db, """
            SELECT c.name,t.name + CASE
              WHEN t.name IN ('varchar','nvarchar','varbinary','char','nchar','binary') THEN
                '(' + CASE WHEN c.max_length=-1 THEN 'max' ELSE CONVERT(varchar(10),
                  c.max_length / CASE WHEN t.name IN ('nvarchar','nchar') THEN 2 ELSE 1 END) END + ')'
              WHEN t.name IN ('decimal','numeric') THEN CONCAT('(',c.precision,',',c.scale,')')
              WHEN t.name IN ('datetime2','datetimeoffset','time') THEN CONCAT('(',c.scale,')')
              ELSE '' END, c.is_nullable,OBJECT_DEFINITION(c.default_object_id),
              CASE WHEN EXISTS (SELECT 1 FROM sys.indexes i JOIN sys.index_columns k
                ON k.object_id=i.object_id AND k.index_id=i.index_id WHERE i.is_primary_key=1
                AND k.object_id=c.object_id AND k.column_id=c.column_id) THEN 1 ELSE 0 END,c.is_identity
            FROM sys.columns c JOIN sys.types t ON t.user_type_id=c.user_type_id
            WHERE c.object_id=OBJECT_ID(@p0,'U') ORDER BY c.column_id
            """, Column, name);
        var indexes = await IndexesAsync(db, """
            SELECT i.name,c.name,i.is_unique,i.is_primary_key FROM sys.indexes i
            JOIN sys.index_columns k ON k.object_id=i.object_id AND k.index_id=i.index_id
            JOIN sys.columns c ON c.object_id=k.object_id AND c.column_id=k.column_id
            WHERE i.object_id=OBJECT_ID(@p0,'U') AND k.key_ordinal>0 ORDER BY i.index_id,k.key_ordinal
            """, name);
        var rows = await ScalarAsync(db, """
            SELECT SUM(rows) FROM sys.partitions WHERE object_id=OBJECT_ID(@p0,'U') AND index_id IN (0,1)
            """, name);
        return new(table, columns, indexes, (long?)rows, false, null);
    }

    protected override async Task ExecuteScriptAsync(DbConnection db, string sql)
    {
        foreach (var batch in Batches(sql)) await ExecuteAsync(db, batch);
    }

    // 仅把独占一行且位于引号和注释外的 GO 视作批次分隔符。
    private static IEnumerable<string> Batches(string sql)
    {
        using var reader = new StringReader(sql);
        var batch = new System.Text.StringBuilder();
        var end = '\0';
        var depth = 0;
        while (reader.ReadLine() is { } line)
        {
            if (depth == 0 && end == '\0' && line.Split("--", 2)[0].Trim().Equals("GO", StringComparison.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrWhiteSpace(batch.ToString())) yield return batch.ToString();
                batch.Clear();
                continue;
            }
            batch.AppendLine(line);
            for (var i = 0; i < line.Length; i++)
            {
                var c = line[i];
                var next = i + 1 < line.Length ? line[i + 1] : '\0';
                if (end != '\0')
                {
                    if (c == end && next == end) i++;
                    else if (c == end) end = '\0';
                }
                else if (c == '/' && next == '*') { depth++; i++; }
                else if (depth > 0)
                {
                    if (c == '*' && next == '/') { depth--; i++; }
                }
                else if (c == '-' && next == '-') break;
                else if (c is '\'' or '"') end = c;
                else if (c == '[') end = ']';
            }
        }
        if (!string.IsNullOrWhiteSpace(batch.ToString())) yield return batch.ToString();
    }
}
