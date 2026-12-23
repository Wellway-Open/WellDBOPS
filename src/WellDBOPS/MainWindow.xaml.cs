using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;
using MySql.Data.MySqlClient;
using Npgsql;
using WellDBOPS.Infrastructure.Implementations;
using WellDBOPS.Infrastructure.Interfaces;
using WellDBOPS.Infrastructure.ValueObjects;

namespace WellDBOPS;

public partial class MainWindow : Window
{
    private IDatabaseOperations? provider;
    private string connection = "";
    private bool busy;
    private DatabaseDefinition? database;
    private TableIdentifier? table;
    private IReadOnlyList<TableIdentifier> tables = [];
    private const string FileFilter = "SQLite 文件|*.db;*.sqlite;*.sqlite3;*.db3|所有文件|*.*";
    private string Endpoint => Engine.SelectedIndex == 0 ? FileName.Text : $"{Host.Text}:{Port.Text}";
    internal Func<SaveFileDialog, bool> ChooseBackupFile { get; init; }
    internal Action<string, string> ShowWarning { get; init; }
    internal Func<string, string, bool> ConfirmDeletion { get; init; }

    public MainWindow()
    {
        ChooseBackupFile = dialog => dialog.ShowDialog(this) == true;
        ConfirmDeletion = Confirm;
        ShowWarning = (title, message) => MessageBox.Show(this, message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
        InitializeComponent();
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
    }

    private void EngineChanged(object sender, SelectionChangedEventArgs e)
    {
        if (FileSettings == null) return;
        var local = Engine.SelectedIndex == 0;
        FileSettings.Visibility = local ? Visibility.Visible : Visibility.Collapsed;
        ServerSettings.Visibility = local ? Visibility.Collapsed : Visibility.Visible;
        Port.Text = Engine.SelectedIndex switch { 1 => "1433", 2 => "3306", 3 => "5432", _ => "" };
        UserLabel.Text = Engine.SelectedIndex == 1 ? "用户（留空用 Windows）" : "用户名";
        User.Clear();
        Secret.Clear();
        ShowEmpty();
    }

    private void Browse(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog { Filter = FileFilter };
        if (picker.ShowDialog(this) == true) FileName.Text = picker.FileName;
    }

    private async void NewFile(object sender, RoutedEventArgs e)
    {
        var picker = new SaveFileDialog { Filter = FileFilter, DefaultExt = ".db", OverwritePrompt = false };
        if (picker.ShowDialog(this) != true) return;
        await Work("新建文件", async () =>
        {
            using (File.Open(picker.FileName, FileMode.CreateNew, FileAccess.Write)) { }
            FileName.Text = picker.FileName;
            await ConnectAsync();
        });
    }

    private (IDatabaseOperations Provider, string Connection) BuildConnection()
    {
        if (Engine.SelectedIndex == 0)
        {
            var path = Path.GetFullPath(FileName.Text.Trim());
            if (!File.Exists(path)) throw new FileNotFoundException("请选择已有文件，或点击新建。");
            FileName.Text = path;
            return (new SqliteDatabaseOperations(), new SqliteConnectionStringBuilder
            {
                DataSource = path, Mode = SqliteOpenMode.ReadWrite, Pooling = false
            }.ConnectionString);
        }

        var host = Host.Text.Trim();
        var user = User.Text.Trim();
        if (host.Length == 0 || !ushort.TryParse(Port.Text, out var port) || port == 0)
            throw new ArgumentException("请填写主机名和有效端口（1–65535）。");
        if (user.Length == 0 && (Engine.SelectedIndex != 1 || Secret.Password.Length > 0))
            throw new ArgumentException("请填写用户名。SQL Server 使用 Windows 身份时请同时留空用户名和密码。");

        return Engine.SelectedIndex switch
        {
            1 => (new SqlServerDatabaseOperations(), new SqlConnectionStringBuilder
            {
                DataSource = $"{host},{port}", InitialCatalog = "master", IntegratedSecurity = user.Length == 0,
                UserID = user, Password = Secret.Password
            }.ConnectionString),
            2 => (new MySqlDatabaseOperations(), new MySqlConnectionStringBuilder
            {
                Server = host, Port = port, UserID = user, Password = Secret.Password, Pooling = false
            }.ConnectionString),
            3 => (new PostgreSqlDatabaseOperations(), new NpgsqlConnectionStringBuilder
            {
                Host = host, Port = port, Username = user, Password = Secret.Password, Database = "postgres", Pooling = false
            }.ConnectionString),
            _ => throw new InvalidOperationException()
        };
    }

    private async void ToggleConnection(object sender, RoutedEventArgs e)
    {
        if (provider == null) await Work("连接", ConnectAsync);
        else
        {
            Disconnect();
            Status.Text = "已断开";
        }
    }

    private async Task ConnectAsync()
    {
        var (ops, cs) = BuildConnection();
        var databases = await Task.Run(() => ops.GetDatabasesAsync(cs));
        provider = ops;
        connection = cs;
        Settings.IsEnabled = EnginePanel.IsEnabled = false;
        ConnectButton.Content = "断开";
        RunSql.IsEnabled = Explorer.IsEnabled = true;
        Secret.Clear();
        await Populate(databases, null, null);
        Status.Text = $"已连接  ·  {Endpoint}  ·  {databases.Count} 个数据库";
    }

    private void Disconnect()
    {
        provider = null;
        connection = "";
        Settings.IsEnabled = EnginePanel.IsEnabled = true;
        ConnectButton.Content = "连接";
        RunSql.IsEnabled = Explorer.IsEnabled = false;
        Databases.ItemsSource = null;
        ClearSelection();
        ShowEmpty();
    }

    private async Task Work(string label, Func<Task> action, string? failure = null)
    {
        if (busy) return;
        SetBusy(true);
        Status.Text = label + "中…";
        try
        {
            await action();
            if (Status.Text == label + "中…") Status.Text = label + "完成";
        }
        catch (Exception ex)
        {
            Status.Text = failure ?? label + "失败";
            ShowWarning(Status.Text, ex.Message);
        }
        finally { SetBusy(false); }
    }

    private void SetBusy(bool value)
    {
        busy = value;
        Workspace.IsEnabled = !value;
        Progress.IsIndeterminate = value;
        Progress.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!busy) return;
        e.Cancel = true;
        Status.Text = "操作仍在进行，请完成后再关闭窗口。";
    }

    private void ShowEmpty()
    {
        Details.Visibility = Visibility.Collapsed;
        Empty.Visibility = Visibility.Visible;
        EmptyTitle.Text = provider == null ? "连接数据库" : "选择数据库";
        EmptyHint.Text = provider != null ? "从左侧选择数据库，或执行 SQL 文件创建数据库。"
            : Engine.SelectedIndex == 0 ? "选择或新建 SQLite 文件，连接后查看表结构和行数。"
            : "填写上方连接信息，连接后浏览数据库和表。";
    }

    private void ClearSelection()
    {
        database = null;
        table = null;
        tables = [];
        Filter.Clear();
        Tables.ItemsSource = null;
        OverviewGrid.ItemsSource = ColumnsGrid.ItemsSource = IndexGrid.ItemsSource = null;
        Definition.Clear();
        TableCount.Text = "数据表";
        ShowEmpty();
    }

    private async Task Populate(IReadOnlyList<DatabaseDefinition> databases, string? preferred, TableIdentifier? selected)
    {
        ClearSelection();
        Databases.ItemsSource = databases;
        var db = databases.FirstOrDefault(d => d.Name == preferred);
        if (provider is SqliteDatabaseOperations) db = databases.SingleOrDefault();
        Databases.SelectedItem = db;
        if (db != null) await LoadDatabase(db, selected);
    }

    private async Task Reload(string? name, TableIdentifier? selected)
    {
        var list = await Task.Run(() => provider!.GetDatabasesAsync(connection));
        await Populate(list, name, selected);
    }

    private async void Refresh(object sender, RoutedEventArgs e) =>
        await Work("刷新", () => Reload(database?.Name, table));

    private async void DatabaseChanged(object sender, SelectionChangedEventArgs e)
    {
        if (busy || provider == null || Databases.SelectedItem is not DatabaseDefinition db) return;
        await Work("读取数据库", () => LoadDatabase(db, null));
    }

    private async Task LoadDatabase(DatabaseDefinition db, TableIdentifier? selected)
    {
        ClearSelection();
        try
        {
            tables = await Task.Run(() => provider!.GetTablesAsync(connection, db.Name));
        }
        catch
        {
            Databases.SelectedItem = null;
            throw;
        }
        database = db;
        ApplyFilter();
        OverviewGrid.ItemsSource = tables;
        DisplayDatabase();
        if (selected != null && tables.Contains(selected))
        {
            Tables.SelectedItem = Tables.Items.Cast<TableRow>().First(t => t.Id == selected);
            Tables.ScrollIntoView(Tables.SelectedItem);
            await LoadTable(selected, false);
        }
    }

    private sealed record TableRow(TableIdentifier Id)
    {
        public string Label => Id.SchemaName == null ? Id.TableName : $"{Id.SchemaName}.{Id.TableName}";
    }

    private void FilterChanged(object sender, TextChangedEventArgs e)
    {
        if (Tables == null) return;
        ApplyFilter();
        if (table != null && Tables.SelectedItem == null) DisplayDatabase();
    }

    private void ApplyFilter()
    {
        Placeholder.Visibility = Filter.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var rows = tables.Select(t => new TableRow(t))
            .Where(t => t.Label.Contains(Filter.Text.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();
        Tables.ItemsSource = rows;
        TableCount.Text = $"数据表  ·  {rows.Length} / {tables.Count}";
    }

    private void ShowDatabase(object sender, RoutedEventArgs e)
    {
        if (database == null) return;
        Tables.UnselectAll();
        DisplayDatabase();
    }

    private void DisplayDatabase()
    {
        table = null;
        var db = database!;
        Display(db.Name, db.CreateSql);
        Summary.Text = $"{tables.Count} 张表      字符集  {db.CharacterSet ?? "—"}      排序规则  {db.Collation ?? "—"}";
    }

    private void Display(string name, string? ddl)
    {
        Empty.Visibility = Visibility.Collapsed;
        Details.Visibility = Visibility.Visible;
        Heading.Text = name;
        Definition.Text = ddl ?? "当前驱动未提供该对象的定义 SQL。";
        Overview.Visibility = table == null ? Visibility.Visible : Visibility.Collapsed;
        Fields.Visibility = Indexes.Visibility = CountRows.Visibility =
            table != null ? Visibility.Visible : Visibility.Collapsed;
        Tabs.SelectedItem = table == null ? Overview : Fields;
        DisplayBackupButtons();
        DisplayRestoreButton(table?.TableName ?? database!.Name);
    }

    private void DisplayBackupButtons()
    {
        var backup = BackupFile.For(provider!);
        var unavailable = backup.UnavailableReason(database!.Name, table, tables);
        Backup.IsEnabled = unavailable == null;
        Backup.Content = table == null ? "备份数据库…" : "备份表…";
        Backup.ToolTip = unavailable ?? $"保存 {backup.Extension} 文件，保留原对象。\n{backup.Requirements}";
        var blocked = unavailable ?? backup.DeletionRestriction(database.Name, table);
        BackupDelete.Content = table == null ? "备份并删除整库…" : "备份并删除表…";
        BackupDelete.IsEnabled = blocked == null;
        BackupDelete.ToolTip = blocked ?? $"备份文件保存后自动删除{(table == null ? "整个原数据库" : "原表")}。\n" +
            $"{backup.Requirements}";
    }

    private void DisplayRestoreButton(string objectName)
    {
        var reason = table != null ? null : provider switch
        {
            MySqlDatabaseOperations => "MySQL 不支持整库改名。",
            SqlServerDatabaseOperations when new[] { "master", "model", "msdb", "tempdb" }
                .Contains(objectName, StringComparer.OrdinalIgnoreCase) => "系统库不可改名。",
            PostgreSqlDatabaseOperations when objectName == "postgres" => "维护库不可改名。",
            _ => null
        };
        Restore.Content = table == null ? "恢复库名" : "恢复表名";
        Restore.IsEnabled = reason == null && Original(objectName) != null;
        Restore.ToolTip = reason ?? "仅将带 14 位时间戳的旧归档改回原名，不从备份文件恢复数据。";
    }

    private void OpenTable(object sender, MouseButtonEventArgs e)
    {
        if (OverviewGrid.SelectedItem is not TableIdentifier id) return;
        Filter.Clear();
        Tables.SelectedItem = Tables.Items.Cast<TableRow>().First(t => t.Id == id);
        Tables.ScrollIntoView(Tables.SelectedItem);
    }

    private async void TableChanged(object sender, SelectionChangedEventArgs e)
    {
        if (busy || Tables.SelectedItem is not TableRow row) return;
        await Work("读取表结构", () => LoadTable(row.Id, false));
    }

    private async void CountExact(object sender, RoutedEventArgs e)
    {
        if (table != null) await Work("精确统计", () => LoadTable(table, true));
    }

    private async Task LoadTable(TableIdentifier id, bool exact)
    {
        TableDefinition info;
        try
        {
            info = await Task.Run(() => provider!.GetTableDefinitionAsync(connection, id, exact));
        }
        catch
        {
            Tables.UnselectAll();
            table = null;
            ShowEmpty();
            EmptyTitle.Text = "无法读取表详情";
            EmptyHint.Text = "请刷新对象列表，或重新选择数据表。";
            throw;
        }
        table = id;
        Display(new TableRow(id).Label, info.CreateSql);
        var count = info.RowCount == null ? "行数未知" : $"{(info.IsRowCountExact ? "精确" : "约")} {info.RowCount:N0} 行";
        Summary.Text = $"{info.Columns.Count} 个字段      {info.Indexes.Count} 个索引      {count}";
        ColumnsGrid.ItemsSource = info.Columns.Select(c => new
        {
            c.Name, c.DataType, Nullable = c.IsNullable ? "是" : "否", Primary = c.IsPrimaryKey ? "是" : "—",
            Auto = c.IsAutoIncrement ? "是" : "—", Default = c.DefaultExpression ?? "—"
        }).ToArray();
        IndexGrid.ItemsSource = info.Indexes.Select(i => new
        {
            i.Name, Keys = string.Join(", ", i.KeyColumns), Unique = i.IsUnique ? "是" : "否",
            Primary = i.IsPrimaryKey ? "是" : "—"
        }).ToArray();
    }

    private static string? Original(string name) =>
        name.Length > 14 && DateTime.TryParseExact(name[^14..], "yyyyMMddHHmmss",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out _) ? name[..^14] : null;

    private bool Confirm(string title, string message) =>
        MessageBox.Show(this, message, title, MessageBoxButton.YesNo, MessageBoxImage.Warning,
            MessageBoxResult.No) == MessageBoxResult.Yes;

    private async void SaveBackup(object sender, RoutedEventArgs e)
    {
        var delete = sender == BackupDelete;
        if (busy || provider == null || database == null || !(delete ? BackupDelete : Backup).IsEnabled) return;
        var ops = provider;
        var db = database.Name;
        var target = table;
        var dialog = BackupFile.For(ops).CreateDialog(db, target, DateTime.Now, delete);
        if (!ChooseBackupFile(dialog)) return;
        var path = dialog.FileName;
        if (delete && !ConfirmBackupDeletion(db, target, path)) return;
        await Work(delete ? "备份并删除" : "备份", async () =>
        {
            if (delete) await BackupAndDeleteAsync(ops, db, target, path);
            else await BackupOnlyAsync(ops, db, target, path);
        }, delete ? "备份失败，未执行删除" : "备份失败");
    }

    private bool ConfirmBackupDeletion(string databaseName, TableIdentifier? target, string path)
    {
        var subject = target == null ? "整个原数据库及其中的全部对象和数据" : "原表及其全部数据";
        var relation = target == null ? "" :
            (target.SchemaName == null ? "" : $"架构：{target.SchemaName}\n") + $"表：{target.TableName}\n";
        return ConfirmDeletion(target == null ? "确认备份并删除整库" : "确认备份并删除表",
            $"连接：{Engine.Text} · {Endpoint}\n数据库：{databaseName}\n{relation}备份文件：{path}\n\n" +
            $"文件保存后将自动删除{subject}。此操作不可撤销，不会自动重建。\n\n确定继续吗？");
    }

    private async Task BackupOnlyAsync(IDatabaseOperations ops, string db, TableIdentifier? target, string path)
    {
        var saved = await Task.Run(() => target == null
            ? ops.BackupDatabaseAsync(connection, db, path)
            : ops.BackupTableAsync(connection, db, target.TableName, path));
        Status.Text = $"备份已保存  ·  {saved}";
    }

    private async Task BackupAndDeleteAsync(IDatabaseOperations ops, string db, TableIdentifier? target, string path)
    {
        var result = await Task.Run(() => target == null
            ? ops.BackupAndDeleteDatabaseAsync(connection, db, path)
            : ops.BackupAndDeleteTableAsync(connection, target, path));
        if (result.Status != DeletionStatus.Deleted)
        {
            Status.Text = $"备份已保存，删除失败  ·  {result.BackupFilePath}";
            ShowWarning("删除失败", Status.Text + "\n" + result.Detail);
            return;
        }
        var message = $"备份已保存，已删除{(target == null ? "原数据库" : "原表")}  ·  {result.BackupFilePath}";
        if (target == null && ops is SqliteDatabaseOperations)
        {
            Disconnect();
            FileName.Clear();
            Status.Text = message;
        }
        else await AfterChange(message, target == null ? null : db, null);
    }

    private async void RestoreName(object sender, RoutedEventArgs e)
    {
        if (provider == null || database == null) return;
        var target = table;
        var db = database.Name;
        var name = target?.TableName ?? db;
        if (Original(name) is not { } original || !Restore.IsEnabled) return;
        var context = target == null ? $"数据库：{db}" : $"数据库：{db}\n表：{new TableRow(target).Label}";
        if (!Confirm("恢复旧归档名称", $"连接：{Endpoint}\n{context}\n原名：{original}\n\n仅更改名称，不从备份文件恢复数据。依赖当前名称的程序可能受影响。继续吗？")) return;

        await Work("恢复原名", async () =>
        {
            await Task.Run(() => target == null
                ? provider.RestoreDatabaseNameAsync(connection, name, original)
                : provider.RestoreTableNameAsync(connection, target, original));
            if (target == null && provider is SqliteDatabaseOperations) UseRestoredFile(original);
            await AfterChange($"恢复原名成功  ·  {name} → {original}", target == null ? original : db,
                target == null ? null : target with { TableName = original });
        });
    }

    private void UseRestoredFile(string original)
    {
        FileName.Text = Path.Combine(Path.GetDirectoryName(FileName.Text)!, original);
        connection = new SqliteConnectionStringBuilder(connection) { DataSource = FileName.Text }.ConnectionString;
    }

    private async Task AfterChange(string message, string? db, TableIdentifier? selected)
    {
        try
        {
            await Reload(db, selected);
            Status.Text = message;
        }
        catch (Exception ex)
        {
            Disconnect();
            Status.Text = message + "。刷新失败，请重新连接。";
            ShowWarning("操作已完成", Status.Text + "\n" + ex.Message);
        }
    }

    private async void RunScript(object sender, RoutedEventArgs e)
    {
        if (provider == null) return;
        var picker = new OpenFileDialog { Filter = "SQL 文件|*.sql|所有文件|*.*" };
        if (picker.ShowDialog(this) != true) return;
        var db = database?.Name;
        var initial = provider switch
        {
            SqlServerDatabaseOperations => "master",
            PostgreSqlDatabaseOperations => "postgres",
            _ => "未指定数据库"
        };
        var dialog = new ScriptDialog(picker.FileName, Endpoint, db, initial, provider is SqliteDatabaseOperations) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        await Work("执行脚本", async () =>
        {
            var cs = dialog.UseServer || db == null ? connection : provider switch
            {
                SqlServerDatabaseOperations => new SqlConnectionStringBuilder(connection) { InitialCatalog = db }.ConnectionString,
                PostgreSqlDatabaseOperations => new NpgsqlConnectionStringBuilder(connection) { Database = db }.ConnectionString,
                MySqlDatabaseOperations => new MySqlConnectionStringBuilder(connection) { Database = db }.ConnectionString,
                _ => connection
            };
            try
            {
                await Task.Run(() => provider.ExecuteSqlFileAsync(cs, picker.FileName));
            }
            catch (Exception ex)
            {
                Disconnect();
                throw new InvalidOperationException("脚本可能已部分生效，请重新连接核对结果，再决定是否重试。\n" + ex.Message, ex);
            }
            await AfterChange($"执行成功  ·  {picker.SafeFileName}", db, null);
        });
    }
}
