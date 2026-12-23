using Microsoft.Data.Sqlite;
using System.Data.Common;
using WellDBOPS.Infrastructure.ValueObjects;

namespace WellDBOPS.Infrastructure.Implementations;

public sealed class SqliteDatabaseOperations : DatabaseOperations
{
    protected override string Quote(string name) => "\"" + name.Replace("\"", "\"\"") + "\"";

    protected override string BackupTarget(string connection, string path)
    {
        var target = Path.GetFullPath(path);
        var source = FilePath(new SqliteConnectionStringBuilder(connection));
        if (new[] { "", "-wal", "-shm", "-journal" }.Any(s =>
            target.Equals(source + s, StringComparison.OrdinalIgnoreCase)))
            throw new IOException("不能覆盖 SQLite 源文件或日志文件。");
        return target;
    }

    protected override async Task WriteBackupAsync(
        string connection, string database, TableIdentifier? table, string file)
    {
        var options = new SqliteConnectionStringBuilder(connection) { Mode = SqliteOpenMode.ReadOnly };
        await using var source = (SqliteConnection)Connect(options.ConnectionString, database);
        await source.OpenAsync();
        var destination = new SqliteConnectionStringBuilder
        {
            DataSource = new Uri(file).AbsoluteUri, Pooling = false
        };
        await using var output = new SqliteConnection(destination.ConnectionString);
        await output.OpenAsync();
        if (table == null) source.BackupDatabase(output);
        else await CopyTableAsync(output, source.DataSource, table.TableName);
        await ExecuteAsync(output, "PRAGMA main.journal_mode=DELETE");
    }

    private async Task CopyTableAsync(SqliteConnection db, string path, string name)
    {
        await ExecuteAsync(db, "ATTACH DATABASE @p0 AS src", new Uri(path).AbsoluteUri + "?mode=ro");
        var ddl = await QueryAsync(db, """
            SELECT sql FROM src.sqlite_schema WHERE tbl_name=@p0 AND sql IS NOT NULL
            AND type IN ('table','index','trigger') ORDER BY CASE type WHEN 'table' THEN 0 WHEN 'index' THEN 1 ELSE 2 END
            """, r => r.GetString(0), name);
        await ExecuteAsync(db, ddl.First());
        var columns = await WritableColumnsAsync(db, name);
        var table = Quote(name);
        await ExecuteAsync(db, $"INSERT INTO main.{table} ({columns}) SELECT {columns} FROM src.{table}");
        if (await ScalarAsync(db, "SELECT 1 FROM main.sqlite_schema WHERE name='sqlite_sequence'") != null)
            await ExecuteAsync(db, """
                DELETE FROM main.sqlite_sequence WHERE name=@p0;
                INSERT INTO main.sqlite_sequence SELECT name,seq FROM src.sqlite_sequence WHERE name=@p0;
                """, name);
        foreach (var definition in ddl.Skip(1)) await ExecuteAsync(db, definition);
        await ExecuteAsync(db, "DETACH DATABASE src");
    }

    private async Task<string> WritableColumnsAsync(SqliteConnection db, string name)
    {
        var columns = await QueryAsync(db, "SELECT name, hidden FROM pragma_table_xinfo(@p0,'src') ORDER BY cid",
            r => (Name: r.GetString(0), Hidden: r.GetInt32(1)), name);
        var writable = columns.Where(c => c.Hidden == 0).Select(c => c.Name).ToList();
        if (await ScalarAsync(db, "SELECT wr FROM pragma_table_list WHERE schema='src' AND name=@p0", name) is 0L)
        {
            var rowId = new[] { "rowid", "_rowid_", "oid" }.FirstOrDefault(alias =>
                !columns.Any(c => c.Name.Equals(alias, StringComparison.OrdinalIgnoreCase)));
            if (rowId != null) writable.Insert(0, rowId);
        }
        return string.Join(",", writable.Select(Quote));
    }

    protected override Task DeleteAsync(string connection, string database, TableIdentifier? table)
    {
        if (table != null) return base.DeleteAsync(connection, database, table);
        File.Delete(FilePath(new SqliteConnectionStringBuilder(connection)));
        return Task.CompletedTask;
    }

    private static string FilePath(SqliteConnectionStringBuilder options)
    {
        var source = options.DataSource;
        if (string.IsNullOrWhiteSpace(source) || source == ":memory:" ||
            options.Mode == SqliteOpenMode.Memory || source.StartsWith("file:", StringComparison.OrdinalIgnoreCase)
            || source.StartsWith("|DataDirectory|", StringComparison.OrdinalIgnoreCase))
            throw new NotSupportedException("请指定普通 SQLite 数据库文件路径。");
        return Path.GetFullPath(source);
    }

    protected override DbConnection Connect(string connectionString, string? database = null)
    {
        var options = new SqliteConnectionStringBuilder(connectionString) { Pooling = false };
        options.DataSource = FilePath(options);
        if (database != null && Path.GetFileName(options.DataSource) != database)
            throw new ArgumentException("数据库名必须与连接中的文件名一致（含扩展名）。");
        if (database != null && options.Mode == SqliteOpenMode.ReadWriteCreate)
            options.Mode = SqliteOpenMode.ReadWrite;
        return new SqliteConnection(options.ConnectionString);
    }

    protected override async Task RenameDatabaseAsync(string connectionString, string source, string target)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("文件改名限 Windows 离线数据库。");
        if (target.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || target is "." or ".." ||
            target.EndsWith('.') || target.EndsWith(' '))
            throw new ArgumentException("目标文件名无效。");
        await using var db = Connect(connectionString, source);
        var path = db.DataSource;
        var destination = Path.Combine(Path.GetDirectoryName(path)!, target);
        await db.OpenAsync();
        await ScalarAsync(db, "PRAGMA schema_version");
        await db.CloseAsync();
        if (new SqliteConnectionStringBuilder(connectionString).Mode == SqliteOpenMode.ReadOnly ||
            File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidOperationException("只读连接或链接文件不可改名。");

        // Windows 下持有拒绝并发读写的句柄，允许同一目录内移动文件。
        using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Delete);
        foreach (var suffix in new[] { "-wal", "-shm", "-journal" })
            if (File.Exists(path + suffix) || File.Exists(destination + suffix))
                throw new IOException("检测到 SQLite 日志或共享内存文件，请确认数据库已安全关闭。");
        File.Move(path, destination, overwrite: false);
    }

    public override async Task<IReadOnlyList<DatabaseDefinition>> GetDatabasesAsync(string connectionString)
    {
        var name = Path.GetFileName(FilePath(new SqliteConnectionStringBuilder(connectionString)));
        await using var db = Connect(connectionString, name);
        await db.OpenAsync();
        return [new(name, (string?)await ScalarAsync(db, "PRAGMA encoding"), null, null)];
    }

    protected override async Task<IReadOnlyList<TableIdentifier>> ListTablesAsync(DbConnection db, string database) =>
        await QueryAsync(db, """
            SELECT name FROM pragma_table_list WHERE schema='main' AND type IN ('table','virtual')
              AND name NOT GLOB 'sqlite_*' ORDER BY name
            """, r => new TableIdentifier(database, null, r.GetString(0)));

    protected override async Task<TableDefinition> DescribeAsync(DbConnection db, TableIdentifier table)
    {
        var name = table.TableName;
        var ddl = (string?)await ScalarAsync(db, "SELECT sql FROM sqlite_schema WHERE name=@p0 AND type='table'", name);
        var columns = await QueryAsync(db, """
            SELECT name, type, NOT "notnull", dflt_value, pk>0, 0
            FROM pragma_table_xinfo(@p0) WHERE hidden<>1 ORDER BY cid
            """, Column, name);
        var indexes = await IndexesAsync(db, """
            SELECT i.name, coalesce(x.name,'<expression>'), i."unique", i.origin='pk'
            FROM pragma_index_list(@p0) i JOIN pragma_index_xinfo(i.name) x
            WHERE x."key"=1 ORDER BY i.seq,x.seqno
            """, name);
        if (!indexes.Any(i => i.IsPrimaryKey))
        {
            var pk = columns.FindIndex(c => c.IsPrimaryKey && c.DataType.Equals("INTEGER", StringComparison.OrdinalIgnoreCase));
            if (pk >= 0) columns[pk] = columns[pk] with { IsNullable = false, IsAutoIncrement = true };
        }
        long? estimate = null;
        if (await ScalarAsync(db, "SELECT 1 FROM sqlite_schema WHERE name='sqlite_stat1'") != null)
        {
            var stat = (string?)await ScalarAsync(db, """
                SELECT s.stat FROM sqlite_stat1 s LEFT JOIN pragma_index_list(@p0) i ON i.name=s.idx
                WHERE s.tbl=@p0 AND (s.idx IS NULL OR i.partial=0) LIMIT 1
                """, name);
            if (long.TryParse(stat?.Split(' ')[0], out var rows)) estimate = rows;
        }
        return new(table, columns, indexes, estimate, false, ddl);
    }
}
