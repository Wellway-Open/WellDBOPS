using System.Globalization;
using System.IO;
using Microsoft.Win32;
using WellDBOPS.Infrastructure.Implementations;
using WellDBOPS.Infrastructure.Interfaces;
using WellDBOPS.Infrastructure.ValueObjects;

namespace WellDBOPS;

internal sealed record BackupFile(string Engine, string Extension, string Requirements)
{
    internal static BackupFile For(IDatabaseOperations provider) => provider switch
    {
        MySqlDatabaseOperations => new("MySQL", ".sql", "使用本机 Docker 的 mysql:8.4 镜像导出 SQL。"),
        PostgreSqlDatabaseOperations => new("PostgreSQL", ".dump", "使用本机 Docker 和对应主版本的 PostgreSQL 镜像。"),
        SqlServerDatabaseOperations => new("SQL Server", ".bak", "备份目录需对 SQL Server 可写，单表备份使用 LocalDB。"),
        SqliteDatabaseOperations => new("SQLite", ".db", "保存为独立的 SQLite 文件。"),
        _ => throw new NotSupportedException("当前数据库不支持文件备份。")
    };

    internal string? UnavailableReason(string database, TableIdentifier? table, IReadOnlyList<TableIdentifier> tables)
    {
        if (Engine == "MySQL" && database.ToLowerInvariant() is "mysql" or "sys" or "information_schema" or "performance_schema")
            return "仅支持备份 MySQL 用户数据库及其表。";
        if (table == null)
            return Engine == "SQL Server" && database.Equals("tempdb", StringComparison.OrdinalIgnoreCase)
                ? "SQL Server 不支持备份整个 tempdb。" : null;
        if (table.DatabaseName != database || !tables.Contains(table))
            return "所选表或架构已变化，请刷新后重新选择。";
        if (tables.Count(t => t.TableName == table.TableName) > 1)
            return "多个架构中存在同名表，无法单独备份。请选择整库备份。";
        return null;
    }

    internal string? DeletionRestriction(string database, TableIdentifier? table)
    {
        var name = database.ToLowerInvariant();
        if (Engine == "SQL Server" && name is "master" or "model" or "tempdb" or "msdb" or "distribution" ||
            Engine == "PostgreSQL" && (name is "postgres" or "template0" or "template1" ||
                table?.SchemaName == "information_schema" || table?.SchemaName?.StartsWith("pg_") == true))
            return "禁止删除系统库、维护库、模板库及其中的表。";
        return null;
    }

    internal SaveFileDialog CreateDialog(string database, TableIdentifier? table, DateTime now, bool delete = false)
    {
        var parts = new[] { database, table?.SchemaName, table?.TableName }.OfType<string>().ToArray();
        var timestamp = now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
        return new SaveFileDialog
        {
            Title = delete
                ? $"选择备份位置，保存后删除{(table == null ? "整库" : "原表")} · {string.Join(".", parts)}"
                : table == null ? $"保存数据库备份 · {database}" : $"保存表备份 · {string.Join(".", parts)}",
            FileName = $"备份_{string.Join("_", parts.Select(SafePart))}_{timestamp}{Extension}",
            DefaultExt = Extension,
            Filter = $"{Engine} 备份文件 (*{Extension})|*{Extension}",
            AddExtension = true,
            CheckPathExists = true,
            // 前端和后端都拒绝覆盖，不显示允许替换已有文件的确认框。
            OverwritePrompt = false
        };
    }

    private static string SafePart(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var part = new string(value.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim(' ', '.');
        if (part.Length == 0) return "_";
        if (part.Length > 60) part = part[..(char.IsHighSurrogate(part[59]) ? 59 : 60)];
        return part;
    }
}
