using MySql.Data.MySqlClient;
using System.Data.Common;
using WellDBOPS.Infrastructure.ValueObjects;

namespace WellDBOPS.Infrastructure.Implementations;

public sealed partial class MySqlDatabaseOperations : DatabaseOperations
{
    protected override DbConnection Connect(string connectionString, string? database = null)
    {
        var options = new MySqlConnectionStringBuilder(connectionString);
        if (database != null) options.Database = database;
        return new MySqlConnection(options.ConnectionString);
    }

    protected override DbConnection ConnectForScript(string connectionString)
    {
        // 脚本中的 @变量由 MySQL 会话解析，避免驱动将其视为未绑定的命令参数。
        var options = new MySqlConnectionStringBuilder(connectionString) { AllowUserVariables = true };
        return new MySqlConnection(options.ConnectionString);
    }

    protected override string Quote(string name) => "`" + name.Replace("`", "``") + "`";

    protected override Task RenameDatabaseAsync(string connectionString, string source, string target) =>
        throw new NotSupportedException("MySQL 不支持原子重命名整个数据库。未移动任何表。");

    public override async Task<IReadOnlyList<DatabaseDefinition>> GetDatabasesAsync(string connectionString)
    {
        await using var db = Connect(connectionString);
        await db.OpenAsync();
        return await QueryAsync(db, """
            SELECT SCHEMA_NAME, DEFAULT_CHARACTER_SET_NAME, DEFAULT_COLLATION_NAME
            FROM information_schema.SCHEMATA ORDER BY SCHEMA_NAME
            """, r => new DatabaseDefinition(r.GetString(0), Text(r, 1), Text(r, 2), null));
    }

    protected override async Task<IReadOnlyList<TableIdentifier>> ListTablesAsync(DbConnection db, string database) =>
        await QueryAsync(db, """
            SELECT TABLE_NAME FROM information_schema.TABLES
            WHERE TABLE_SCHEMA=DATABASE() AND TABLE_TYPE='BASE TABLE' ORDER BY TABLE_NAME
            """, r => new TableIdentifier(database, null, r.GetString(0)));

    protected override async Task<TableDefinition> DescribeAsync(DbConnection db, TableIdentifier table)
    {
        var name = table.TableName;
        var columns = await QueryAsync(db, """
            SELECT COLUMN_NAME,COLUMN_TYPE,IS_NULLABLE='YES',COLUMN_DEFAULT,
                   COLUMN_KEY='PRI',EXTRA LIKE '%auto_increment%'
            FROM information_schema.COLUMNS WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME=@p0
            ORDER BY ORDINAL_POSITION
            """, Column, name);
        var indexes = await IndexesAsync(db, """
            SELECT INDEX_NAME,COALESCE(COLUMN_NAME,'<expression>'),NON_UNIQUE=0,INDEX_NAME='PRIMARY'
            FROM information_schema.STATISTICS WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME=@p0
            ORDER BY INDEX_NAME,SEQ_IN_INDEX
            """, name);
        var rows = await ScalarAsync(db, """
            SELECT TABLE_ROWS FROM information_schema.TABLES WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME=@p0
            """, name);
        var ddl = await QueryAsync(db, $"SHOW CREATE TABLE {Quote(name)}", r => r.GetString(1));
        return new(table, columns, indexes, rows == null ? null : Convert.ToInt64(rows), false, ddl.Single());
    }
}
