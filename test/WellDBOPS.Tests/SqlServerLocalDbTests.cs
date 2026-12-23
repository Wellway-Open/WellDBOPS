using System.Diagnostics;
using WellDBOPS.Infrastructure.Implementations;
using Xunit;

namespace WellDBOPS.Tests;

public sealed class SqlServerLocalDbTests
{
    private sealed class LocalDbFactAttribute : FactAttribute
    {
        public LocalDbFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("WELLDBOPS_TEST_LOCALDB") != "1")
                Skip = "未启用 LocalDB 隔离测试。";
        }
    }

    [LocalDbFact]
    [Trait("Category", "LocalDB")]
    public async Task TemporaryInstanceRoundTrip()
    {
        var instance = "WdoTest" + Guid.NewGuid().ToString("N");
        using var folder = new TempFolder();
        var file = Path.Combine(folder.Path, "script.sql");
        var cs = $@"Server=(localdb)\{instance};Integrated Security=true;TrustServerCertificate=true;Database=master";
        var ops = new SqlServerDatabaseOperations();
        await LocalDb("create", instance);
        try
        {
            var root = folder.Path.Replace("'", "''");
            await File.WriteAllTextAsync(file, $"""
                CREATE DATABASE Sales2024 ON (NAME='Sales', FILENAME='{root}\Sales.mdf')
                LOG ON (NAME='SalesLog', FILENAME='{root}\Sales.ldf')
                GO
                USE Sales2024
                GO
                CREATE TABLE dbo.Orders9(id int IDENTITY PRIMARY KEY, note nvarchar(20) DEFAULT N'x');
                INSERT INTO dbo.Orders9(note) VALUES(N'a
                GO
                b');
                """);
            await ops.ExecuteSqlFileAsync(cs, file);
            Assert.Contains(await ops.GetDatabasesAsync(cs), d => d.Name == "Sales2024");
            var table = Assert.Single(await ops.GetTablesAsync(cs, "Sales2024"));
            var definition = await ops.GetTableDefinitionAsync(cs, table);
            Assert.Equal("nvarchar(20)", definition.Columns[1].DataType);
            Assert.True(definition.Columns[0].IsAutoIncrement);
            Assert.True(Assert.Single(definition.Indexes).IsPrimaryKey);
            var name = await ops.BackupTableAsync(cs, table.DatabaseName, table.TableName);
            await File.WriteAllTextAsync(file, "USE Sales2024; CREATE TABLE dbo.Orders9 (id int);");
            await ops.ExecuteSqlFileAsync(cs, file);
            await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() =>
                ops.RestoreTableNameAsync(cs, table with { TableName = name }, table.TableName));
            Assert.Equal(0L, (await ops.GetTableDefinitionAsync(cs, table, true)).RowCount);
            await File.WriteAllTextAsync(file, "USE Sales2024; EXEC sys.sp_rename 'dbo.Orders9','Replacement9','OBJECT';");
            await ops.ExecuteSqlFileAsync(cs, file);
            await ops.RestoreTableNameAsync(cs, table with { TableName = name }, table.TableName);
            var archive = await ops.BackupDatabaseAsync(cs, table.DatabaseName);
            await ops.RestoreDatabaseNameAsync(cs, archive, table.DatabaseName);
            Assert.Equal(1L, (await ops.GetTableDefinitionAsync(cs, table, true)).RowCount);
        }
        finally
        {
            await LocalDb("stop", instance);
            await LocalDb("delete", instance);
        }
    }

    private static async Task LocalDb(string verb, string instance)
    {
        using var process = Process.Start(new ProcessStartInfo("SqlLocalDB.exe")
        {
            ArgumentList = { verb, instance },
            CreateNoWindow = true,
            UseShellExecute = false
        })!;
        await process.WaitForExitAsync();
        Assert.Equal(0, process.ExitCode);
    }

    private sealed class TempFolder : IDisposable
    {
        private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("WdoLocalDb-");
        public string Path => directory.FullName;
        public void Dispose() => directory.Delete(recursive: true);
    }
}
