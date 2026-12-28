using System.Windows;
using WellDBOPS.Core.Services;
using WellDBOPS.Providers.MySql;
using WellDBOPS.Providers.PostgreSql;
using WellDBOPS.Providers.Sqlite;
using WellDBOPS.Providers.SqlServer;
using WellDBOPS.ViewModels;

namespace WellDBOPS;

public partial class App : Application
{
    private readonly ConnectionService _connections = new(
    [
        new SqliteProvider(),
        new SqlServerProvider(),
        new MySqlProvider(),
        new PostgreSqlProvider()
    ]);

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        MainWindow = new MainWindow(new MainWindowViewModel(_connections));
        MainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _connections.Dispose();
        base.OnExit(e);
    }
}
