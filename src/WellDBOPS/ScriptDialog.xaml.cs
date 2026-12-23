using System.Windows;

namespace WellDBOPS;

public partial class ScriptDialog : Window
{
    public bool UseServer => Server.IsChecked == true;

    public ScriptDialog(string path, string endpoint, string? database, string initial, bool local)
    {
        InitializeComponent();
        Location.Text = $"连接：{endpoint}";
        Script.Text = $"脚本：{path}";
        Current.Content = $"当前数据库  ·  {database}";
        Current.Visibility = database == null ? Visibility.Collapsed : Visibility.Visible;
        Server.Content = $"服务器连接  ·  {initial}（用于建库）";
        Server.Visibility = local ? Visibility.Collapsed : Visibility.Visible;
        Current.IsChecked = database != null;
        Server.IsChecked = database == null;
    }

    private void Execute(object sender, RoutedEventArgs e) => DialogResult = true;
}
