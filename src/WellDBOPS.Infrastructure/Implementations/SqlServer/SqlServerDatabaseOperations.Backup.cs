using Microsoft.Data.SqlClient;
using Microsoft.SqlServer.Management.Common;
using WellDBOPS.Infrastructure.ValueObjects;
using Smo = Microsoft.SqlServer.Management.Smo;

namespace WellDBOPS.Infrastructure.Implementations;

public sealed partial class SqlServerDatabaseOperations
{
    protected override string MaintenanceDatabase => "master";

    protected override bool IsSystemDatabase(string name) =>
        name.ToLowerInvariant() is "master" or "model" or "msdb" or "tempdb" or "distribution";

    protected override async Task WriteBackupAsync(
        string connection, string database, TableIdentifier? table, string file)
    {
        if (table != null)
        {
            await SaveTableAsync(connection, table, file);
            return;
        }
        await using var db = (SqlConnection)Connect(connection, database);
        await db.OpenAsync();
        await SaveDatabaseAsync(db, database, file);
    }

    private async Task SaveDatabaseAsync(SqlConnection db, string database, string file)
    {
        await using var cmd = Command(db, $"BACKUP DATABASE {Quote(database)} TO DISK=@p0 WITH COPY_ONLY", file);
        cmd.CommandTimeout = 0;
        await cmd.ExecuteNonQueryAsync();
    }

    // SQL Server 原生 .bak 的最小单位是数据库，单表先写入独立的临时库。
    private async Task SaveTableAsync(string connection, TableIdentifier table, string file)
    {
        var instance = "WdoTable" + Guid.NewGuid().ToString("N");
        await BackupTool.RunAsync("SqlLocalDB.exe", ["create", instance]);
        try
        {
            var local = $@"Server=(localdb)\{instance};Integrated Security=true;Pooling=false;TrustServerCertificate=true";
            await using var destination = new SqlConnection(local);
            await destination.OpenAsync();
            await CreateTableDatabaseAsync(destination, file);
            await CopyTableAsync(connection, table, destination);
            await SaveDatabaseAsync(destination, "TableBackup", file);
        }
        finally
        {
            try { await BackupTool.RunAsync("SqlLocalDB.exe", ["stop", instance]); }
            finally { await BackupTool.RunAsync("SqlLocalDB.exe", ["delete", instance]); }
        }
    }

    private static async Task CreateTableDatabaseAsync(SqlConnection db, string file)
    {
        var path = file.Replace("'", "''");
        await ExecuteAsync(db, $"""
            CREATE DATABASE [TableBackup] ON (NAME=N'DataFile', FILENAME=N'{path}.mdf')
            LOG ON (NAME=N'LogFile', FILENAME=N'{path}.ldf')
            """);
        await db.ChangeDatabaseAsync("TableBackup");
    }

    private async Task CopyTableAsync(string connection, TableIdentifier table, SqlConnection destination)
    {
        if (table.SchemaName != "dbo")
            await ExecuteAsync(destination, $"CREATE SCHEMA {Quote(table.SchemaName!)}");
        await using var metadata = (SqlConnection)Connect(connection, table.DatabaseName);
        var server = new Smo.Server(new ServerConnection(metadata));
        var original = server.Databases[table.DatabaseName].Tables[table.TableName, table.SchemaName];
        var options = new Smo.ScriptingOptions
        {
            SchemaQualify = true, DriAll = true, DriIncludeSystemNames = true, Indexes = true,
            Triggers = true, ExtendedProperties = true, NoFileGroup = true, AnsiPadding = true
        };
        foreach (var batch in original.Script(options).Cast<string>())
            await ExecuteAsync(destination, batch);
        await CopyRowsAsync(connection, table, destination);
    }

    private async Task CopyRowsAsync(string connection, TableIdentifier table, SqlConnection destination)
    {
        await using var source = (SqlConnection)Connect(connection, table.DatabaseName);
        await source.OpenAsync();
        var name = Qualified(table);
        var columns = await QueryAsync(source, """
            SELECT name FROM sys.columns WHERE object_id=OBJECT_ID(@p0) AND is_computed=0 ORDER BY column_id
            """, r => r.GetString(0), name);
        await using var cmd = Command(source, $"SELECT {string.Join(",", columns.Select(Quote))} FROM {name}");
        cmd.CommandTimeout = 0;
        await using var rows = await cmd.ExecuteReaderAsync(System.Data.CommandBehavior.SequentialAccess);
        var flags = SqlBulkCopyOptions.KeepIdentity | SqlBulkCopyOptions.KeepNulls;
        using var bulk = new SqlBulkCopy(destination, flags, null)
        {
            DestinationTableName = name, BulkCopyTimeout = 0, EnableStreaming = true
        };
        foreach (var column in columns) bulk.ColumnMappings.Add(column, column);
        await bulk.WriteToServerAsync(rows);
    }
}
