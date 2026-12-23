using System.Data.Common;
using System.Globalization;
using WellDBOPS.Infrastructure.Interfaces;
using WellDBOPS.Infrastructure.ValueObjects;

namespace WellDBOPS.Infrastructure.Implementations;

public abstract class DatabaseOperations : IDatabaseOperations
{
    private const string Timestamp = "yyyyMMddHHmmss";

    protected abstract DbConnection Connect(string connectionString, string? database = null);
    protected abstract string Quote(string name);
    protected abstract Task RenameDatabaseAsync(string connectionString, string source, string target);
    protected abstract Task<IReadOnlyList<TableIdentifier>> ListTablesAsync(DbConnection db, string database);
    protected abstract Task<TableDefinition> DescribeAsync(DbConnection db, TableIdentifier table);
    public abstract Task<IReadOnlyList<DatabaseDefinition>> GetDatabasesAsync(string connectionString);

    protected virtual string Qualified(TableIdentifier table) =>
        table.SchemaName is null ? Quote(table.TableName) : $"{Quote(table.SchemaName)}.{Quote(table.TableName)}";

    protected virtual string CountExpression => "COUNT(*)";

    public async Task<IReadOnlyList<TableIdentifier>> GetTablesAsync(string connectionString, string databaseName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databaseName);
        await using var db = Connect(connectionString, databaseName);
        await db.OpenAsync();
        return await ListTablesAsync(db, databaseName);
    }

    public async Task<TableDefinition> GetTableDefinitionAsync(
        string connectionString, TableIdentifier table, bool exactRowCount = false)
    {
        await using var db = Connect(connectionString, table.DatabaseName);
        await db.OpenAsync();
        await RequireTableAsync(db, table);
        var definition = await DescribeAsync(db, table);
        if (!exactRowCount) return definition;

        var count = await ScalarAsync(db, $"SELECT {CountExpression} FROM {Qualified(table)}")
            ?? throw new InvalidOperationException("未能获取精确行数。");
        return definition with { RowCount = Convert.ToInt64(count), IsRowCountExact = true };
    }

    public Task<string> BackupDatabaseAsync(string connectionString, string databaseName, string backupFilePath) =>
        SaveAsync(connectionString, databaseName, null, backupFilePath);

    public async Task<string> BackupTableAsync(
        string connectionString, string databaseName, string tableName, string backupFilePath)
    {
        var table = await FindTableAsync(connectionString, databaseName, tableName);
        return await SaveAsync(connectionString, databaseName, table, backupFilePath);
    }

    private async Task<TableIdentifier> FindTableAsync(string connection, string database, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var tables = await GetTablesAsync(connection, database);
        var matches = tables.Where(t => t.TableName == name).ToArray();
        return matches.Length == 1 ? matches[0] : throw new InvalidOperationException("表不存在或跨架构同名。");
    }

    private async Task<string> SaveAsync(string connection, string database, TableIdentifier? table, string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(database);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var target = BackupTarget(connection, path);
        var staging = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(target)!, $".wdo-{Guid.NewGuid():N}"));
        var stage = Path.Combine(staging.FullName, "backup");
        try
        {
            await WriteBackupAsync(connection, database, table, stage);
            File.Move(stage, target, overwrite: false);
            return target;
        }
        finally
        {
            staging.Delete(recursive: true);
        }
    }

    protected virtual string BackupTarget(string connection, string path) => Path.GetFullPath(path);

    protected abstract Task WriteBackupAsync(
        string connection, string database, TableIdentifier? table, string file);

    public Task<BackupDeletionResult> BackupAndDeleteDatabaseAsync(
        string connectionString, string databaseName, string backupFilePath) =>
        BackupAndDeleteAsync(connectionString, databaseName, null, backupFilePath);

    public async Task<BackupDeletionResult> BackupAndDeleteTableAsync(
        string connectionString, TableIdentifier table, string backupFilePath)
    {
        if (await FindTableAsync(connectionString, table.DatabaseName, table.TableName) != table)
            throw new InvalidOperationException("所选表的架构不匹配。");
        return await BackupAndDeleteAsync(connectionString, table.DatabaseName, table, backupFilePath);
    }

    private async Task<BackupDeletionResult> BackupAndDeleteAsync(
        string connection, string database, TableIdentifier? table, string path)
    {
        if (IsSystemDatabase(database)) throw new InvalidOperationException("不能删除系统数据库或系统表。");
        var saved = await SaveAsync(connection, database, table, path);
        try
        {
            await DeleteAsync(connection, database, table);
            return new(saved, DeletionStatus.Deleted);
        }
        catch (Exception ex)
        {
            return new(saved, DeletionStatus.NotDeleted, ex.Message);
        }
    }

    protected virtual bool IsSystemDatabase(string name) => false;
    protected virtual string? MaintenanceDatabase => null;

    protected virtual async Task DeleteAsync(string connection, string database, TableIdentifier? table)
    {
        await using var db = Connect(connection, table == null ? MaintenanceDatabase : database);
        await db.OpenAsync();
        await ExecuteAsync(db, table == null ? $"DROP DATABASE {Quote(database)}" : $"DROP TABLE {Qualified(table)}");
    }

    public Task RestoreDatabaseNameAsync(string connectionString, string archivedDatabaseName, string originalDatabaseName)
    {
        ValidateArchive(archivedDatabaseName, originalDatabaseName);
        return RenameDatabaseAsync(connectionString, archivedDatabaseName, originalDatabaseName);
    }

    private static void ValidateArchive(string archived, string original)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(original);
        if (!archived.StartsWith(original, StringComparison.Ordinal) ||
            archived.Length != original.Length + Timestamp.Length ||
            !DateTime.TryParseExact(archived[original.Length..], Timestamp, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out _))
            throw new ArgumentException("归档名称与原名或时间戳不匹配。", nameof(archived));
    }

    public async Task RestoreTableNameAsync(string connectionString, TableIdentifier archivedTable, string originalTableName)
    {
        ValidateArchive(archivedTable.TableName, originalTableName);
        await using var db = Connect(connectionString, archivedTable.DatabaseName);
        await db.OpenAsync();
        await RequireTableAsync(db, archivedTable);
        await RenameTableAsync(db, archivedTable, originalTableName);
    }

    private async Task RequireTableAsync(DbConnection db, TableIdentifier table)
    {
        if (!(await ListTablesAsync(db, table.DatabaseName)).Contains(table))
            throw new InvalidOperationException("找不到指定架构中的表。");
    }

    // 由数据库的原子重命名语句检查目标冲突，避免先删除目标。
    protected virtual Task RenameTableAsync(DbConnection db, TableIdentifier table, string target) =>
        ExecuteAsync(db, $"ALTER TABLE {Qualified(table)} RENAME TO {Quote(target)}");

    public async Task ExecuteSqlFileAsync(string connectionString, string sqlFilePath)
    {
        var sql = await File.ReadAllTextAsync(sqlFilePath);
        if (string.IsNullOrWhiteSpace(sql)) throw new InvalidDataException("SQL 文件为空。");
        await using var db = ConnectForScript(connectionString);
        await db.OpenAsync();
        await ExecuteScriptAsync(db, sql);
    }

    protected virtual DbConnection ConnectForScript(string connectionString) => Connect(connectionString);

    protected virtual Task ExecuteScriptAsync(DbConnection db, string sql) => ExecuteAsync(db, sql);

    protected static DbCommand Command(DbConnection db, string sql, params object[] values)
    {
        var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        for (var i = 0; i < values.Length; i++)
        {
            var parameter = cmd.CreateParameter();
            parameter.ParameterName = $"@p{i}";
            parameter.Value = values[i];
            cmd.Parameters.Add(parameter);
        }
        return cmd;
    }

    protected static async Task ExecuteAsync(DbConnection db, string sql, params object[] values)
    {
        await using var cmd = Command(db, sql, values);
        await cmd.ExecuteNonQueryAsync();
    }

    protected static async Task<object?> ScalarAsync(DbConnection db, string sql, params object[] values)
    {
        await using var cmd = Command(db, sql, values);
        var result = await cmd.ExecuteScalarAsync();
        return result is DBNull ? null : result;
    }

    protected static async Task<List<T>> QueryAsync<T>(
        DbConnection db, string sql, Func<DbDataReader, T> read, params object[] values)
    {
        await using var cmd = Command(db, sql, values);
        await using var reader = await cmd.ExecuteReaderAsync();
        var rows = new List<T>();
        while (await reader.ReadAsync()) rows.Add(read(reader));
        return rows;
    }

    protected static string? Text(DbDataReader row, int index) =>
        row.IsDBNull(index) ? null : row.GetValue(index).ToString();

    protected static ColumnDefinition Column(DbDataReader r) => new(
        r.GetString(0), r.GetString(1), Convert.ToBoolean(r[2]), Text(r, 3),
        Convert.ToBoolean(r[4]), Convert.ToBoolean(r[5]));

    protected static async Task<IndexDefinition[]> IndexesAsync(DbConnection db, string sql, params object[] values)
    {
        var rows = await QueryAsync(db, sql, r => (Name: r.GetString(0), Key: r.GetString(1),
            Unique: Convert.ToBoolean(r[2]), Primary: Convert.ToBoolean(r[3])), values);
        return rows.GroupBy(x => x.Name).Select(g => new IndexDefinition(g.Key,
            g.Select(x => x.Key).ToArray(), g.First().Unique, g.First().Primary)).ToArray();
    }
}
