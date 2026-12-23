using Microsoft.Data.Sqlite;
using WellDBOPS.Infrastructure.Implementations;
using WellDBOPS.Infrastructure.ValueObjects;
using Xunit;

namespace WellDBOPS.Tests;

public sealed class DatabaseOperationsTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("WellDBOPS-");
    private readonly SqliteDatabaseOperations sqlite = new();
    private const string Database = "Sales2024.db";
    private string Connection(string name = Database) =>
        new SqliteConnectionStringBuilder { DataSource = Path.Combine(folder.FullName, name) }.ConnectionString;

    private async Task Script(string sql)
    {
        var file = Path.Combine(folder.FullName, "init.sql");
        await File.WriteAllTextAsync(file, sql);
        await sqlite.ExecuteSqlFileAsync(Connection(), file);
    }

    [Fact]
    public async Task SqlitePreservesColumnsIndexesRowsAndNumericSuffix()
    {
        await Script("""
            CREATE TABLE "Order""2024" (id INTEGER PRIMARY KEY AUTOINCREMENT, price NUMERIC NOT NULL DEFAULT 0);
            CREATE UNIQUE INDEX ux ON "Order""2024"(price,id);
            INSERT INTO "Order""2024"(price) VALUES (5),(6);
            ANALYZE;
            """);
        var db = Assert.Single(await sqlite.GetDatabasesAsync(Connection()));
        var table = Assert.Single(await sqlite.GetTablesAsync(Connection(), db.Name));
        var info = await sqlite.GetTableDefinitionAsync(Connection(), table);
        Assert.True(info.Columns[0].IsAutoIncrement);
        Assert.False(info.Columns[1].IsNullable);
        Assert.Equal("0", info.Columns[1].DefaultExpression);
        Assert.Equal(new[] { "price", "id" }, Assert.Single(info.Indexes).KeyColumns);
        Assert.False(info.IsRowCountExact);
        Assert.Equal(2L, info.RowCount);
        var archive = await sqlite.BackupTableAsync(Connection(), db.Name, table.TableName);
        Assert.StartsWith(table.TableName, archive);
        Assert.Equal(table.TableName.Length + 14, archive.Length);
        await sqlite.RestoreTableNameAsync(Connection(), table with { TableName = archive }, table.TableName);
        var restored = await sqlite.GetTableDefinitionAsync(Connection(), table, true);
        Assert.True(restored.IsRowCountExact);
        Assert.Equal(2L, restored.RowCount);
    }

    [Fact]
    public async Task SqliteNeverOverwritesReplacementTable()
    {
        await Script("CREATE TABLE T9 (id INTEGER); INSERT INTO T9 VALUES(42);");
        var archive = await sqlite.BackupTableAsync(Connection(), Database, "T9");
        var table = new TableIdentifier(Database, null, archive);
        await Script("CREATE TABLE T9 (id INTEGER);");
        await Assert.ThrowsAsync<SqliteException>(() => sqlite.RestoreTableNameAsync(Connection(), table, "T9"));
        Assert.Equal(1L, (await sqlite.GetTableDefinitionAsync(Connection(), table, true)).RowCount);
        Assert.Equal(0L, (await sqlite.GetTableDefinitionAsync(Connection(), table with { TableName = "T9" }, true)).RowCount);
    }

    [Fact]
    public async Task SqliteOfflineFileRoundTrip()
    {
        if (!OperatingSystem.IsWindows()) return;
        await Script("CREATE TABLE T (id INTEGER); INSERT INTO T VALUES(42);");
        var archive = await sqlite.BackupDatabaseAsync(Connection(), Database);
        Assert.False(File.Exists(Path.Combine(folder.FullName, Database)));
        await sqlite.RestoreDatabaseNameAsync(Connection(archive), archive, Database);
        Assert.Single(await sqlite.GetTablesAsync(Connection(), Database));
    }

    [Fact]
    public async Task SqliteRestoreLeavesBothFilesIntactWhenOriginalNameIsTaken()
    {
        if (!OperatingSystem.IsWindows()) return;
        await Script("CREATE TABLE Archived(id INTEGER);");
        var archive = await sqlite.BackupDatabaseAsync(Connection(), Database);
        await Script("CREATE TABLE Replacement(id INTEGER);");
        await Assert.ThrowsAsync<IOException>(() =>
            sqlite.RestoreDatabaseNameAsync(Connection(archive), archive, Database));
        Assert.Equal("Replacement", Assert.Single(await sqlite.GetTablesAsync(Connection(), Database)).TableName);
        Assert.Equal("Archived", Assert.Single(await sqlite.GetTablesAsync(Connection(archive), archive)).TableName);
    }

    [Fact]
    public async Task SqliteRejectsRenameWhileFileIsInUse()
    {
        if (!OperatingSystem.IsWindows()) return;
        await Script("CREATE TABLE T(id INTEGER);");
        await using var reader = new SqliteConnection(Connection() + ";Pooling=false");
        await reader.OpenAsync();
        await Assert.ThrowsAnyAsync<IOException>(() => sqlite.BackupDatabaseAsync(Connection(), Database));
        Assert.True(File.Exists(Path.Combine(folder.FullName, Database)));
    }

    [Fact]
    public async Task MySqlRejectsWholeDatabaseRenameBeforeConnecting()
    {
        var mysql = new MySqlDatabaseOperations();
        await Assert.ThrowsAsync<NotSupportedException>(() => mysql.BackupDatabaseAsync("", "Sales"));
        await Assert.ThrowsAsync<NotSupportedException>(() =>
            mysql.RestoreDatabaseNameAsync("", "Sales20261223211816", "Sales"));
    }

    [Fact]
    public async Task InvalidArchivesAreRejectedBeforeConnecting()
    {
        DatabaseOperations[] providers = [sqlite, new MySqlDatabaseOperations(),
            new PostgreSqlDatabaseOperations(), new SqlServerDatabaseOperations()];
        foreach (var provider in providers)
        {
            await Assert.ThrowsAsync<ArgumentException>(() =>
                provider.RestoreDatabaseNameAsync("", "Sales20240230211816", "Sales"));
            await Assert.ThrowsAsync<ArgumentException>(() =>
                provider.RestoreTableNameAsync("", new("Sales", null, "T920261223211816"), "T"));
        }
    }

    public void Dispose() => folder.Delete(recursive: true);
}
