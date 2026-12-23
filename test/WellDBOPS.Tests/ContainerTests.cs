using MySql.Data.MySqlClient;
using WellDBOPS.Infrastructure.Implementations;
using WellDBOPS.Infrastructure.ValueObjects;
using Xunit;

namespace WellDBOPS.Tests;

public sealed class ContainerTests
{
    [RequiresConnection("WDO_TEST_PG")]
    [Trait("Category", "Containers")]
    public Task PostgreSqlRoundTrip() => RoundTrip(true);

    [RequiresConnection("WDO_TEST_MYSQL")]
    [Trait("Category", "Containers")]
    public Task MySqlRoundTrip() => RoundTrip(false);

    [RequiresConnection("WDO_TEST_MYSQL")]
    [Trait("Category", "Containers")]
    public async Task MySqlScriptsCanPrepareFromSessionVariablesWithOrWithoutDatabase()
    {
        var ops = new MySqlDatabaseOperations();
        var options = new MySqlConnectionStringBuilder(Environment.GetEnvironmentVariable("WDO_TEST_MYSQL")!)
        {
            Database = "",
            AllowUserVariables = false
        };
        var file = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(file, """
                SET @work_order_checks_ddl = 'SELECT 1';
                PREPARE stmt FROM @work_order_checks_ddl;
                EXECUTE stmt;
                DEALLOCATE PREPARE stmt;
                """);
            await ops.ExecuteSqlFileAsync(options.ConnectionString, file);
            options.Database = "information_schema";
            await ops.ExecuteSqlFileAsync(options.ConnectionString, file);
        }
        finally { File.Delete(file); }
    }

    private sealed class RequiresConnectionAttribute : FactAttribute
    {
        public RequiresConnectionAttribute(string variable)
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(variable)))
                Skip = $"未设置隔离测试连接 {variable}。";
        }
    }

    private static async Task RoundTrip(bool postgres)
    {
        var cs = Environment.GetEnvironmentVariable(postgres ? "WDO_TEST_PG" : "WDO_TEST_MYSQL")!;
        DatabaseOperations ops = postgres ? new PostgreSqlDatabaseOperations() : new MySqlDatabaseOperations();
        var folder = Directory.CreateTempSubdirectory("WdoContainer-");
        try
        {
            var file = Path.Combine(folder.FullName, "setup.sql");
            var table = await CreateOrdersAsync(ops, cs, file);
            var extension = postgres ? ".dump" : ".sql";
            await CheckBackupsAsync(ops, cs, table, folder.FullName, extension);
            await CheckLegacyNamesAsync(ops, cs, table, file);
            if (Environment.GetEnvironmentVariable("WDO_DISPOSABLE_DELETE_TEST") == "1")
                await DeleteAndRestoreAsync(ops, cs, table, folder.FullName, extension);
        }
        finally { folder.Delete(recursive: true); }
    }

    private static async Task<TableIdentifier> CreateOrdersAsync(DatabaseOperations ops, string cs, string file)
    {
        var database = "wdo" + Guid.NewGuid().ToString("N") + "2024";
        for (int attempt = 0; ; attempt++)
        {
            try { await ops.GetDatabasesAsync(cs); break; }
            catch (Exception) when (attempt < 30) { await Task.Delay(1000); }
        }
        await File.WriteAllTextAsync(file, $"CREATE DATABASE {database}");
        await ops.ExecuteSqlFileAsync(cs, file);
        Assert.Contains(await ops.GetDatabasesAsync(cs), d => d.Name == database);
        var identity = ops is PostgreSqlDatabaseOperations ? "GENERATED ALWAYS AS IDENTITY" : "AUTO_INCREMENT";
        await File.WriteAllTextAsync(file, $"""
            CREATE TABLE orders9 (id INT {identity} PRIMARY KEY, cost DECIMAL(10,2) NOT NULL DEFAULT 1);
            INSERT INTO orders9(cost) VALUES (7),(8);
            """);
        var target = cs + ";Database=" + database;
        await ops.ExecuteSqlFileAsync(target, file);
        return Assert.Single(await ops.GetTablesAsync(cs, database));
    }

    private static async Task CheckBackupsAsync(DatabaseOperations ops, string cs, TableIdentifier table,
        string folder, string extension)
    {
        var database = table.DatabaseName;
        var definition = await ops.GetTableDefinitionAsync(cs, table);
        Assert.True(definition.Columns[0].IsAutoIncrement);
        Assert.True(definition.Columns[0].IsPrimaryKey);
        Assert.True(Assert.Single(definition.Indexes).IsPrimaryKey);
        var tableFile = Path.Combine(folder, "orders9" + extension);
        var dbFile = Path.Combine(folder, database + extension);
        Assert.Equal(tableFile, await ops.BackupTableAsync(cs, database, table.TableName, tableFile));
        Assert.Equal(dbFile, await ops.BackupDatabaseAsync(cs, database, dbFile));
        Assert.True(new FileInfo(tableFile).Length > 0);
        Assert.True(new FileInfo(dbFile).Length > 0);
        Assert.Equal(table, Assert.Single(await ops.GetTablesAsync(cs, database)));
        Assert.Equal(2L, (await ops.GetTableDefinitionAsync(cs, table, true)).RowCount);
    }

    private static async Task CheckLegacyNamesAsync(DatabaseOperations ops, string cs, TableIdentifier table, string file)
    {
        var target = cs + ";Database=" + table.DatabaseName;
        const string archived = "orders920261223211816";
        await File.WriteAllTextAsync(file, $"ALTER TABLE orders9 RENAME TO {archived}; CREATE TABLE orders9 (id INT);");
        await ops.ExecuteSqlFileAsync(target, file);
        var archivedTable = table with { TableName = archived };
        await Assert.ThrowsAnyAsync<System.Data.Common.DbException>(() =>
            ops.RestoreTableNameAsync(cs, archivedTable, table.TableName));
        Assert.Equal(0L, (await ops.GetTableDefinitionAsync(cs, table, true)).RowCount);
        Assert.Equal(2L, (await ops.GetTableDefinitionAsync(cs, archivedTable, true)).RowCount);
        await File.WriteAllTextAsync(file, "ALTER TABLE orders9 RENAME TO replacement9;");
        await ops.ExecuteSqlFileAsync(target, file);
        await ops.RestoreTableNameAsync(cs, table with { TableName = archived }, table.TableName);
        if (ops is not PostgreSqlDatabaseOperations) return;
        var renamed = table.DatabaseName + "20261223211816";
        await File.WriteAllTextAsync(file, $"ALTER DATABASE {table.DatabaseName} RENAME TO {renamed};");
        await ops.ExecuteSqlFileAsync(cs, file);
        await ops.RestoreDatabaseNameAsync(cs, renamed, table.DatabaseName);
    }

    private static async Task DeleteAndRestoreAsync(DatabaseOperations ops, string cs,
        TableIdentifier table, string folder, string extension)
    {
        var db = table.DatabaseName;
        var result = await ops.BackupAndDeleteTableAsync(cs, table, Path.Combine(folder, "table" + extension));
        Assert.True(result.Status == DeletionStatus.Deleted, result.Detail);
        Assert.Equal("replacement9", Assert.Single(await ops.GetTablesAsync(cs, db)).TableName);
        if (ops is MySqlDatabaseOperations)
        {
            await ops.ExecuteSqlFileAsync(cs + ";Database=" + db, result.BackupFilePath);
            Assert.Equal(2L, (await ops.GetTableDefinitionAsync(cs, table, true)).RowCount);
        }
        var whole = await ops.BackupAndDeleteDatabaseAsync(cs, db, Path.Combine(folder, "db" + extension));
        Assert.True(whole.Status == DeletionStatus.Deleted, whole.Detail);
        Assert.DoesNotContain(await ops.GetDatabasesAsync(cs), d => d.Name == db);
        if (ops is not MySqlDatabaseOperations) return;
        await ops.ExecuteSqlFileAsync(cs, whole.BackupFilePath);
        Assert.Equal(2L, (await ops.GetTableDefinitionAsync(cs, table, true)).RowCount);
    }
}
