using System.Diagnostics;
using WellDBOPS.Infrastructure.Implementations;
using WellDBOPS.Infrastructure.ValueObjects;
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
        var cs = $@"Server=(localdb)\{instance};Integrated Security=true;TrustServerCertificate=true;Database=master";
        var ops = new SqlServerDatabaseOperations();
        await LocalDb("create", instance);
        try
        {
            var table = await CreateSalesAsync(ops, cs, folder);
            await CheckBackupsAsync(ops, cs, table, folder.Path);
            await CheckLegacyNamesAsync(ops, cs, table, folder.Script);
            await CheckDeletionAsync(ops, cs, table, folder.Path, folder.Script);
        }
        finally
        {
            await LocalDb("stop", instance);
            await LocalDb("delete", instance);
        }
    }

    private static async Task<TableIdentifier> CreateSalesAsync(SqlServerDatabaseOperations ops, string cs, TempFolder folder)
    {
        var root = folder.Path.Replace("'", "''");
        await File.WriteAllTextAsync(folder.Script, $"""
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
        await ops.ExecuteSqlFileAsync(cs, folder.Script);
        Assert.Contains(await ops.GetDatabasesAsync(cs), d => d.Name == "Sales2024");
        return Assert.Single(await ops.GetTablesAsync(cs, "Sales2024"));
    }

    private static async Task CheckBackupsAsync(SqlServerDatabaseOperations ops, string cs, TableIdentifier table, string folder)
    {
        var definition = await ops.GetTableDefinitionAsync(cs, table);
        Assert.Equal("nvarchar(20)", definition.Columns[1].DataType);
        Assert.True(definition.Columns[0].IsAutoIncrement);
        Assert.True(Assert.Single(definition.Indexes).IsPrimaryKey);
        var tableFile = Path.Combine(folder, "Orders9.bak");
        var dbFile = Path.Combine(folder, "Sales2024.bak");
        Assert.Equal(tableFile, await ops.BackupTableAsync(cs, table.DatabaseName, table.TableName, tableFile));
        Assert.Equal(dbFile, await ops.BackupDatabaseAsync(cs, table.DatabaseName, dbFile));
        Assert.True(new FileInfo(tableFile).Length > 0);
        Assert.True(new FileInfo(dbFile).Length > 0);
        Assert.Equal(table, Assert.Single(await ops.GetTablesAsync(cs, table.DatabaseName)));
        Assert.Equal(1L, (await ops.GetTableDefinitionAsync(cs, table, true)).RowCount);
    }

    private static async Task CheckLegacyNamesAsync(SqlServerDatabaseOperations ops, string cs, TableIdentifier table, string file)
    {
        const string name = "Orders920261223211816";
        await File.WriteAllTextAsync(file, $"""
            USE Sales2024;
            EXEC sys.sp_rename 'dbo.Orders9','{name}','OBJECT';
            GO
            CREATE TABLE dbo.Orders9 (id int NOT NULL PRIMARY KEY);
            """);
        await ops.ExecuteSqlFileAsync(cs, file);
        await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() =>
            ops.RestoreTableNameAsync(cs, table with { TableName = name }, table.TableName));
        await File.WriteAllTextAsync(file, "USE Sales2024; EXEC sys.sp_rename 'dbo.Orders9','Replacement9','OBJECT';");
        await ops.ExecuteSqlFileAsync(cs, file);
        await ops.RestoreTableNameAsync(cs, table with { TableName = name }, table.TableName);
        await RestoreLegacyDatabaseAsync(ops, cs, table, file);
    }

    private static async Task RestoreLegacyDatabaseAsync(SqlServerDatabaseOperations ops, string cs, TableIdentifier table, string file)
    {
        const string archive = "Sales202420261223211816";
        await File.WriteAllTextAsync(file, $"ALTER DATABASE Sales2024 MODIFY NAME = {archive};");
        await ops.ExecuteSqlFileAsync(cs, file);
        await ops.RestoreDatabaseNameAsync(cs, archive, table.DatabaseName);
        Assert.Equal(1L, (await ops.GetTableDefinitionAsync(cs, table, true)).RowCount);
    }

    private static async Task CheckDeletionAsync(SqlServerDatabaseOperations ops, string cs, TableIdentifier table, string folder, string file)
    {
        const string sql = "USE Sales2024; CREATE TABLE dbo.Dependent(id int REFERENCES dbo.Replacement9(id));";
        await File.WriteAllTextAsync(file, sql);
        await ops.ExecuteSqlFileAsync(cs, file);
        var blocked = await ops.BackupAndDeleteTableAsync(cs, table with { TableName = "Replacement9" },
            Path.Combine(folder, "blocked.bak"));
        Assert.Equal(DeletionStatus.NotDeleted, blocked.Status);
        Assert.True(File.Exists(blocked.BackupFilePath));
        var saved = await ops.BackupAndDeleteTableAsync(cs, table, Path.Combine(folder, "delete-table.bak"));
        Assert.True(saved.Status == DeletionStatus.Deleted, saved.Detail);
        Assert.True(File.Exists(saved.BackupFilePath));
        Assert.Equal(new[] { "Dependent", "Replacement9" },
            (await ops.GetTablesAsync(cs, table.DatabaseName)).Select(t => t.TableName).ToArray());
        var whole = await ops.BackupAndDeleteDatabaseAsync(cs, table.DatabaseName, Path.Combine(folder, "delete-db.bak"));
        Assert.True(whole.Status == DeletionStatus.Deleted, whole.Detail);
        Assert.True(File.Exists(whole.BackupFilePath));
        Assert.DoesNotContain(await ops.GetDatabasesAsync(cs), d => d.Name == table.DatabaseName);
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
        public string Script => System.IO.Path.Combine(Path, "script.sql");
        public void Dispose() => directory.Delete(recursive: true);
    }
}
