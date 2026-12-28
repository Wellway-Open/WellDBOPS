using System.Data.Common;
using Microsoft.Data.Sqlite;
using WellDBOPS.Core.Abstractions;

namespace WellDBOPS.Providers.Sqlite;

public sealed class SqliteProvider : IDatabaseProvider
{
    public string Id => "sqlite";
    public string DisplayName => "SQLite";
    public string ConnectionStringExample => "Data Source=C:\\Data\\demo.db";

    public DbConnection CreateConnection(string connectionString)
    {
        var builder = new SqliteConnectionStringBuilder(connectionString);
        ArgumentException.ThrowIfNullOrWhiteSpace(builder.DataSource);

        // 连接已有文件时避免因路径误输而静默创建空库，保留显式 Mode 和内存库语义。
        if (!builder.ShouldSerialize("Mode") && builder.DataSource != ":memory:")
            builder.Mode = SqliteOpenMode.ReadWrite;

        // 单会话下默认在断开时释放文件句柄。
        if (!builder.ShouldSerialize("Pooling"))
            builder.Pooling = false;

        return new SqliteConnection(builder.ConnectionString);
    }
}
