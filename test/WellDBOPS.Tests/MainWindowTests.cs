using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;
using WellDBOPS.Infrastructure.Implementations;
using WellDBOPS.Infrastructure.ValueObjects;
using Xunit;

namespace WellDBOPS.Tests;

public sealed class MainWindowTests
{
    private sealed class TestDialogs
    {
        public string? Destination { get; set; }
        public string? SuggestedName { get; private set; }
        public List<string> Warnings { get; } = [];
        public bool Approved { get; set; }
        public string? Confirmation { get; private set; }

        internal bool ConfirmDeletion(string title, string message)
        {
            Confirmation = title + "\n" + message;
            return Approved;
        }

        internal bool ChooseBackupFile(SaveFileDialog dialog)
        {
            SuggestedName = dialog.FileName;
            if (Destination == null) return false;
            dialog.FileName = Destination;
            return true;
        }

        internal void ShowWarning(string title, string message) => Warnings.Add(title + " " + message);
    }

    [Fact]
    public void BackupChecksSchemaAndEngineRestrictions()
    {
        var first = new TableIdentifier("Sales", "east", "Orders");
        var second = first with { SchemaName = "west" };
        DatabaseOperations[] providers = [new SqlServerDatabaseOperations(), new PostgreSqlDatabaseOperations()];
        foreach (var provider in providers)
        {
            var format = BackupFile.For(provider);
            Assert.Null(format.UnavailableReason("Sales", first, [first]));
            Assert.Contains("同名", format.UnavailableReason("Sales", first, [first, second]));
            Assert.Contains("刷新", format.UnavailableReason("Sales", first, [second]));
        }
        var mysql = BackupFile.For(new MySqlDatabaseOperations());
        Assert.Null(mysql.UnavailableReason("Sales", null, []));
        Assert.NotNull(mysql.UnavailableReason("information_schema", null, []));
        Assert.NotNull(BackupFile.For(new SqlServerDatabaseOperations()).UnavailableReason("tempdb", null, []));
    }

    private static void CheckBackupDialogs()
    {
        (DatabaseOperations Provider, string Ext)[] formats = [
            (new SqliteDatabaseOperations(), ".db"), (new SqlServerDatabaseOperations(), ".bak"),
            (new MySqlDatabaseOperations(), ".sql"), (new PostgreSqlDatabaseOperations(), ".dump")];
        var when = new DateTime(2026, 12, 23, 11, 22, 33);
        foreach (var (provider, ext) in formats)
        {
            var format = BackupFile.For(provider);
            var db = format.CreateDialog("CON.数据", null, when);
            Assert.Equal("备份_CON.数据_20261223_112233" + ext, db.FileName);
            Assert.EndsWith("|*" + ext, db.Filter);
            Assert.False(db.OverwritePrompt);
            var dialog = format.CreateDialog("Sales", new("Sales", "a:b", "a/b?*." + new string('x', 300)), when);
            Assert.StartsWith("备份_Sales_a_b_a_b__", dialog.FileName);
            Assert.EndsWith("_20261223_112233" + ext, dialog.FileName);
            Assert.True(dialog.FileName.Length <= 255);
            Assert.Equal(-1, dialog.FileName.IndexOfAny(Path.GetInvalidFileNameChars()));
        }
    }

    [Fact]
    public async Task BrowseSqliteAndDisconnect()
    {
        var folder = Directory.CreateTempSubdirectory("WdoWindow-");
        try
        {
            var path = Path.Combine(folder.FullName, "Sales2024.db");
            var script = Path.Combine(folder.FullName, "create.sql");
            await File.WriteAllTextAsync(script, """
                CREATE TABLE Orders2024 (id INTEGER PRIMARY KEY, price DECIMAL(10,2) DEFAULT 0);
                CREATE INDEX OrderPrice ON Orders2024(price);
                INSERT INTO Orders2024 VALUES (1, 20),(2, 30);
                CREATE TABLE Standalone (id INTEGER);
                """);
            await new SqliteDatabaseOperations().ExecuteSqlFileAsync($"Data Source={path}", script);
            await RunWindowAsync(path);
        }
        finally { folder.Delete(true); }
    }

    private static Task RunWindowAsync(string path)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.InvokeAsync(async () =>
            {
                try { await CheckWindow(path); done.SetResult(); }
                catch (Exception ex) { done.SetException(ex); }
                finally { dispatcher.InvokeShutdown(); }
            });
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task.WaitAsync(TimeSpan.FromSeconds(20));
    }

    private static async Task CheckWindow(string path)
    {
        CheckBackupDialogs();
        var dialogs = new TestDialogs();
        var window = new MainWindow
        {
            ChooseBackupFile = dialogs.ChooseBackupFile, ShowWarning = dialogs.ShowWarning,
            ConfirmDeletion = dialogs.ConfirmDeletion, ShowInTaskbar = false, ShowActivated = false,
            Left = -10000, WindowStartupLocation = WindowStartupLocation.Manual
        };
        try
        {
            window.Show();
            await BrowseAsync(window, path);
            await SaveTableAsync(window, dialogs, path);
            await DeleteTableAsync(window, dialogs, path);
            await SaveDatabaseAsync(window, dialogs, path);
        }
        finally { window.Close(); }
    }

    private static async Task Click(MainWindow window, Button button)
    {
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        while (!window.Workspace.IsEnabled) await Task.Delay(20);
        window.UpdateLayout();
    }

    private static async Task BrowseAsync(MainWindow window, string path)
    {
        foreach (var (index, port) in new[] { (1, "1433"), (2, "3306"), (3, "5432") })
        {
            window.Engine.SelectedIndex = index;
            Assert.Equal(port, window.Port.Text);
        }
        window.Engine.SelectedIndex = 0;
        window.FileName.Text = path;
        await Click(window, window.ConnectButton);
        Assert.Equal("Sales2024.db", window.Heading.Text);
        window.Tables.SelectedIndex = 0;
        while (!window.Workspace.IsEnabled) await Task.Delay(20);
        Assert.Equal(2, window.ColumnsGrid.Items.Count);
        Assert.Single(window.IndexGrid.Items);
        Assert.False(window.Restore.IsEnabled);
        await Click(window, window.CountRows);
        Assert.Contains("精确 2 行", window.Summary.Text);
    }

    private static async Task SaveTableAsync(MainWindow window, TestDialogs dialogs, string path)
    {
        Assert.Equal("备份表…", window.Backup.Content);
        var before = window.Status.Text;
        await Click(window, window.Backup);
        Assert.Equal(before, window.Status.Text);
        dialogs.Destination = path;
        await Click(window, window.Backup);
        Assert.Contains("不能覆盖", Assert.Single(dialogs.Warnings));
        dialogs.Destination = Path.Combine(Path.GetDirectoryName(path)!, "单表.db");
        await Click(window, window.Backup);
        Assert.Matches(@"^备份_Sales2024\.db_Orders2024_\d{8}_\d{6}\.db$", dialogs.SuggestedName);
        Assert.EndsWith(dialogs.Destination, window.Status.Text);
        Assert.Equal(new[] { "Orders2024" }, await SavedTables(dialogs.Destination));
        Assert.Equal("Orders2024", window.Heading.Text);
        Assert.Equal(path, window.FileName.Text);
    }

    private static async Task DeleteTableAsync(MainWindow window, TestDialogs dialogs, string path)
    {
        window.Tables.SelectedIndex = 1;
        while (!window.Workspace.IsEnabled) await Task.Delay(20);
        dialogs.Destination = Path.Combine(Path.GetDirectoryName(path)!, "独立表.db");
        await Click(window, window.BackupDelete);
        Assert.Contains("Standalone", dialogs.Confirmation);
        Assert.Contains(dialogs.Destination, dialogs.Confirmation);
        Assert.False(File.Exists(dialogs.Destination));
        dialogs.Approved = true;
        await Click(window, window.BackupDelete);
        Assert.Contains("已删除原表", window.Status.Text);
        Assert.Equal(new[] { "Standalone" }, await SavedTables(dialogs.Destination));
        Assert.Equal(new[] { "Orders2024" }, await SavedTables(path));
        Assert.Equal(-1, window.Tables.SelectedIndex);
    }

    private static async Task SaveDatabaseAsync(MainWindow window, TestDialogs dialogs, string path)
    {
        Assert.Equal("备份数据库…", window.Backup.Content);
        dialogs.Destination = Path.Combine(Path.GetDirectoryName(path)!, "整库.db");
        await Click(window, window.Backup);
        Assert.Equal(new[] { "Orders2024" }, await SavedTables(dialogs.Destination));
        Assert.True(File.Exists(path));
        dialogs.Destination = Path.Combine(Path.GetDirectoryName(path)!, "整库删除.db");
        dialogs.Approved = false;
        await Click(window, window.BackupDelete);
        Assert.Contains("整个原数据库", dialogs.Confirmation);
        Assert.True(File.Exists(path));
        dialogs.Approved = true;
        await Click(window, window.BackupDelete);
        Assert.Contains("已删除原数据库", window.Status.Text);
        Assert.False(File.Exists(path));
        Assert.Equal(new[] { "Orders2024" }, await SavedTables(dialogs.Destination));
        Assert.False(window.RunSql.IsEnabled);
        Assert.Empty(window.FileName.Text);
    }

    private static async Task<string[]> SavedTables(string file)
    {
        var cs = new SqliteConnectionStringBuilder { DataSource = file, Mode = SqliteOpenMode.ReadOnly };
        var saved = await new SqliteDatabaseOperations().GetTablesAsync(cs.ConnectionString, Path.GetFileName(file));
        return saved.Select(t => t.TableName).ToArray();
    }
}
