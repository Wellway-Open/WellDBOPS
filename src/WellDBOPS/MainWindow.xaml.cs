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

    public MainWindow()
    {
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

    private async Task Work(string label, Func<Task> action)
    {
        if (busy) return;
        busy = true;
        Workspace.IsEnabled = false;
        Progress.Visibility = Visibility.Visible;
        Progress.IsIndeterminate = true;
        Status.Text = label + "中…";
        try
        {
            await action();
            if (Status.Text == label + "中…") Status.Text = label + "完成";
        }
        catch (Exception ex)
        {
            Status.Text = label + "失败";
            MessageBox.Show(this, ex.Message, Status.Text, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            Progress.IsIndeterminate = false;
            Progress.Visibility = Visibility.Collapsed;
            Workspace.IsEnabled = true;
            busy = false;
        }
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
        var objectName = table?.TableName ?? database!.Name;
        var reason = table != null ? null : provider switch
        {
            MySqlDatabaseOperations => "MySQL 不支持整库改名。",
            SqlServerDatabaseOperations when new[] { "master", "model", "msdb", "tempdb" }
                .Contains(objectName, StringComparer.OrdinalIgnoreCase) => "系统库不可改名。",
            PostgreSqlDatabaseOperations when objectName == "postgres" => "维护库不可改名。",
            _ => null
        };
        Archive.IsEnabled = reason == null;
        Archive.Content = table == null ? "归档数据库" : "归档表";
        Restore.Content = table == null ? "恢复库名" : "恢复表名";
        Restore.IsEnabled = reason == null && Original(objectName) != null;
        Archive.ToolTip = reason ?? "在原名后追加时间戳，不创建副本。";
        Restore.ToolTip = reason ?? "仅可恢复末尾有 14 位有效时间戳的归档名称。";
        ToolTipService.SetShowOnDisabled(Archive, true);
        ToolTipService.SetShowOnDisabled(Restore, true);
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

    private async void Rename(object sender, RoutedEventArgs e)
    {
        if (provider == null || database == null) return;
        var db = database.Name;
        var target = table;
        var name = target?.TableName ?? db;
        var restore = sender == Restore;
        var original = Original(name);
        if (restore && original == null) return;
        var verb = restore ? "恢复原名" : "归档改名";
        var context = target == null ? $"数据库：{db}" : $"数据库：{db}\n表：{new TableRow(target).Label}";
        var destination = restore ? original : name + "（追加 14 位时间戳）";
        if (!Confirm(verb, $"连接：{Endpoint}\n{context}\n新名称：{destination}\n\n仅更改名称，不创建副本，也不会恢复数据内容。依赖旧名称的程序可能受影响。继续吗？")) return;

        await Work(verb, async () =>
        {
            var result = await Task.Run(async () =>
            {
                if (!restore) return target == null
                    ? await provider.BackupDatabaseAsync(connection, db)
                    : await provider.BackupTableAsync(connection, db, name);
                if (target == null) await provider.RestoreDatabaseNameAsync(connection, name, original!);
                else await provider.RestoreTableNameAsync(connection, target, original!);
                return original!;
            });
            if (target == null && provider is SqliteDatabaseOperations)
            {
                FileName.Text = Path.Combine(Path.GetDirectoryName(FileName.Text)!, result);
                connection = new SqliteConnectionStringBuilder(connection) { DataSource = FileName.Text }.ConnectionString;
            }
            await AfterChange($"{verb}成功  ·  {name} → {result}", target == null ? result : db,
                target == null ? null : target with { TableName = result });
        });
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
            MessageBox.Show(this, Status.Text + "\n" + ex.Message, "操作已完成");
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
