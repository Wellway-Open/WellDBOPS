using WellDBOPS.Infrastructure.ValueObjects;

namespace WellDBOPS.Infrastructure.Interfaces;

/// <summary>数据库运维操作。</summary>
public interface IDatabaseOperations
{
    /// <summary>
    /// 将现有数据库重命名为原库名加本地时间戳（yyyyMMddHHmmss），保留数据并腾出原库名。
    /// 此操作不创建独立副本。若目标库名已存在，操作应失败，不覆盖已有数据库。
    /// </summary>
    /// <param name="connectionString">数据库连接字符串。</param>
    /// <param name="databaseName">要归档的数据库原名。</param>
    /// <returns>重命名后的完整数据库名，例如 Business20261223211816。</returns>
    Task<string> BackupDatabaseAsync(string connectionString, string databaseName);

    /// <summary>
    /// 将指定数据库中的表重命名为原表名加本地时间戳（yyyyMMddHHmmss），保留数据并腾出原表名。
    /// 此操作不创建独立副本。若目标表名已存在，操作应失败，不覆盖已有表。
    /// </summary>
    /// <param name="connectionString">数据库连接字符串。</param>
    /// <param name="databaseName">表所在的数据库名。</param>
    /// <param name="tableName">要归档的表原名。</param>
    /// <returns>重命名后的完整表名，例如 Orders20261223211816。</returns>
    Task<string> BackupTableAsync(string connectionString, string databaseName, string tableName);

    /// <summary>将归档数据库改回原名，仅更改名称。</summary>
    /// <remarks>
    /// 实现层须确认归档名由指定原名和有效的 14 位时间戳（yyyyMMddHHmmss）组成。
    /// 归档库不存在、名称不匹配或原名已被占用时应失败，不覆盖已有数据库。
    /// </remarks>
    /// <param name="connectionString">数据库连接字符串。</param>
    /// <param name="archivedDatabaseName">归档后的完整库名。</param>
    /// <param name="originalDatabaseName">归档前的完整库名，保留末尾数字。</param>
    Task RestoreDatabaseNameAsync(
        string connectionString, string archivedDatabaseName, string originalDatabaseName);

    /// <summary>在原数据库和架构内将归档表改回原名，保留表结构和数据。</summary>
    /// <remarks>
    /// 实现层须确认归档表名由指定原表名和有效的 14 位时间戳（yyyyMMddHHmmss）组成。
    /// 归档表不存在、名称不匹配或原名已被占用时应失败，不覆盖已有表。
    /// </remarks>
    /// <param name="connectionString">数据库连接字符串。</param>
    /// <param name="archivedTable">归档表的完整标识，包含库名、架构名和归档表名。</param>
    /// <param name="originalTableName">归档前的表名，保留末尾数字，不含库名和架构名。</param>
    Task RestoreTableNameAsync(
        string connectionString, TableIdentifier archivedTable, string originalTableName);

    /// <summary>
    /// 执行 SQL 文件中的脚本，用于创建数据库、创建表等操作。
    /// 可在原库或原表重命名后使用脚本按原名新建数据库或表。
    /// </summary>
    /// <param name="connectionString">数据库连接字符串。建库时应连接到可用的初始数据库或服务器。</param>
    /// <param name="sqlFilePath">要执行的 SQL 文件路径。</param>
    Task ExecuteSqlFileAsync(string connectionString, string sqlFilePath);

    /// <summary>列出当前连接账号可见的数据库及其基本定义，不加载表结构。</summary>
    Task<IReadOnlyList<DatabaseDefinition>> GetDatabasesAsync(string connectionString);

    /// <summary>列出指定数据库中可见的表，保留架构名以区分同名表，不统计行数。</summary>
    Task<IReadOnlyList<TableIdentifier>> GetTablesAsync(string connectionString, string databaseName);

    /// <summary>查询单张表的字段、索引和行数，不读取业务记录内容。</summary>
    /// <param name="connectionString">数据库连接字符串。</param>
    /// <param name="table">从表列表中选取的完整表标识。</param>
    /// <param name="exactRowCount">默认使用估算值。要求精确统计时，无法统计应报错，不以估算值替代。</param>
    Task<TableDefinition> GetTableDefinitionAsync(
        string connectionString, TableIdentifier table, bool exactRowCount = false);
}
