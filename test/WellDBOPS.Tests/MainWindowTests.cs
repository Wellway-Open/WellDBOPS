using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using WellDBOPS.Infrastructure.Implementations;
using Xunit;

namespace WellDBOPS.Tests;

public sealed class MainWindowTests
{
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
                """);
            await new SqliteDatabaseOperations().ExecuteSqlFileAsync($"Data Source={path}", script);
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
            await done.Task.WaitAsync(TimeSpan.FromSeconds(20));
        }
        finally { folder.Delete(true); }
    }

    private static async Task CheckWindow(string path)
    {
        var window = new MainWindow();
        T Find<T>(string name) where T : FrameworkElement => (T)window.FindName(name);
        void Click(string name) => Find<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        async Task Ready()
        {
            while (!Find<DockPanel>("Workspace").IsEnabled) await Task.Delay(20);
            window.UpdateLayout();
        }

        try
        {
            window.ShowInTaskbar = false;
            window.ShowActivated = false;
            window.Left = -10000;
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Show();
            var engines = Find<ComboBox>("Engine");
            foreach (var (index, port) in new[] { (1, "1433"), (2, "3306"), (3, "5432") })
            {
                engines.SelectedIndex = index;
                Assert.Equal(port, Find<TextBox>("Port").Text);
            }
            engines.SelectedIndex = 0;
            Find<TextBox>("FileName").Text = path;
            Click("ConnectButton");
            await Ready();
            Assert.Equal("Sales2024.db", Find<TextBlock>("Heading").Text);
            var tables = Find<ListBox>("Tables");
            Assert.Single(tables.Items);
            tables.SelectedIndex = 0;
            await Ready();
            Assert.Equal("Orders2024", Find<TextBlock>("Heading").Text);
            Assert.Equal(2, Find<DataGrid>("ColumnsGrid").Items.Count);
            Assert.Single(Find<DataGrid>("IndexGrid").Items);
            Assert.False(Find<Button>("Restore").IsEnabled);
            Click("CountRows");
            await Ready();
            Assert.Contains("精确 2 行", Find<TextBlock>("Summary").Text);
            Assert.Equal("归档表", Find<Button>("Archive").Content);
            Find<TextBox>("Filter").Text = "absent";
            Assert.Empty(tables.Items);
            Assert.Equal("归档数据库", Find<Button>("Archive").Content);
            Click("ConnectButton");
            Assert.False(Find<Button>("RunSql").IsEnabled);
            var dialog = new ScriptDialog("test.sql", "localhost", "Sales", "master", false);
            Assert.False(dialog.UseServer);
            dialog.Close();
        }
        finally { window.Close(); }
    }
}
