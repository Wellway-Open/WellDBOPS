using System.Windows;
using WellDBOPS.ViewModels;
using WellDBOPS.Views;

namespace WellDBOPS;

public partial class MainWindow : Window
{
    private readonly MainWindowViewModel _viewModel;

    public MainWindow(MainWindowViewModel viewModel)
    {
        InitializeComponent();
        DataContext = _viewModel = viewModel;
        Activated += (_, _) => _viewModel.Refresh();
    }

    private void Connect_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ConnectionWindow(_viewModel.CreateConnectionViewModel()) { Owner = this };
        dialog.ShowDialog();
        _viewModel.Refresh();
    }

    private async void Disconnect_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await _viewModel.DisconnectAsync();
        }
        catch (Exception)
        {
            MessageBox.Show(this, "释放连接时发生错误，请检查数据库状态。", "断开连接",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
