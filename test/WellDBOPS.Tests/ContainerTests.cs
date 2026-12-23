using MySql.Data.MySqlClient;
using WellDBOPS.Infrastructure.Implementations;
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
        var variable = postgres ? "WDO_TEST_PG" : "WDO_TEST_MYSQL";
        var cs = Environment.GetEnvironmentVariable(variable)!;

        DatabaseOperations ops = postgres ? new PostgreSqlDatabaseOperations() : new MySqlDatabaseOperations();
        var database = "wdo" + Guid.NewGuid().ToString("N") + "2024";
        var file = Path.GetTempFileName();
        try
        {
            for (int attempt = 0; ; attempt++)
            {
                try { await ops.GetDatabasesAsync(cs); break; }
                catch (Exception) when (attempt < 30) { await Task.Delay(1000); }
            }
            await File.WriteAllTextAsync(file, $"CREATE DATABASE {database}");
            await ops.ExecuteSqlFileAsync(cs, file);
            Assert.Contains(await ops.GetDatabasesAsync(cs), d => d.Name == database);
            var identity = postgres ? "GENERATED ALWAYS AS IDENTITY" : "AUTO_INCREMENT";
            await File.WriteAllTextAsync(file, $"""
                CREATE TABLE orders9 (id INT {identity} PRIMARY KEY, cost DECIMAL(10,2) NOT NULL DEFAULT 1);
                INSERT INTO orders9(cost) VALUES (7),(8);
                """);
            var target = cs + ";Database=" + database;
            await ops.ExecuteSqlFileAsync(target, file);
            var table = Assert.Single(await ops.GetTablesAsync(cs, database));
            var definition = await ops.GetTableDefinitionAsync(cs, table);
            Assert.True(definition.Columns[0].IsAutoIncrement);
            Assert.True(definition.Columns[0].IsPrimaryKey);
            Assert.True(Assert.Single(definition.Indexes).IsPrimaryKey);
            var archived = await ops.BackupTableAsync(cs, database, table.TableName);
            await File.WriteAllTextAsync(file, "CREATE TABLE orders9 (id INT);");
            await ops.ExecuteSqlFileAsync(target, file);
            var archivedTable = table with { TableName = archived };
            await Assert.ThrowsAnyAsync<System.Data.Common.DbException>(() =>
                ops.RestoreTableNameAsync(cs, archivedTable, table.TableName));
            Assert.Equal(0L, (await ops.GetTableDefinitionAsync(cs, table, true)).RowCount);
            Assert.Equal(2L, (await ops.GetTableDefinitionAsync(cs, archivedTable, true)).RowCount);
            await File.WriteAllTextAsync(file, "ALTER TABLE orders9 RENAME TO replacement9;");
            await ops.ExecuteSqlFileAsync(target, file);
            await ops.RestoreTableNameAsync(cs, table with { TableName = archived }, table.TableName);
            if (postgres)
            {
                var renamed = await ops.BackupDatabaseAsync(cs, database);
                await ops.RestoreDatabaseNameAsync(cs, renamed, database);
            }
            Assert.Equal(2L, (await ops.GetTableDefinitionAsync(cs, table, true)).RowCount);
        }
        finally { File.Delete(file); }
    }
}
