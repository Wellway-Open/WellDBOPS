using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Microsoft.Win32;
using WellDBOPS.Core.Abstractions;
using WellDBOPS.ViewModels;

namespace WellDBOPS.Views;

public partial class ConnectionWindow : Window
{
    private readonly ConnectionViewModel _viewModel;
    private CancellationTokenSource? _operation;
    private bool _closeRequested;

    public ConnectionWindow(ConnectionViewModel viewModel)
    {
        _viewModel = viewModel;
        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height - 16;
        SizeChanged += (_, args) =>
        {
            var area = SystemParameters.WorkArea;
            if (IsLoaded && args.HeightChanged && area.Contains(Left, Top) && Top + ActualHeight > area.Bottom)
                Top = Math.Max(area.Top, area.Bottom - ActualHeight);
        };
        DataContext = viewModel;
        DatabaseType.SelectedItem = viewModel.SelectedProvider;
        Fields.AddHandler(TextBoxBase.TextChangedEvent, new RoutedEventHandler(InputChanged), true);
        Fields.AddHandler(Selector.SelectionChangedEvent, new RoutedEventHandler(InputChanged), true);
        Fields.AddHandler(ToggleButton.CheckedEvent, new RoutedEventHandler(InputChanged), true);
        Fields.AddHandler(ToggleButton.UncheckedEvent, new RoutedEventHandler(InputChanged), true);
    }

    private void ProviderChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DatabaseType.SelectedItem is not IDatabaseProvider provider)
            return;

        _viewModel.SelectedProvider = provider;
        SecretText.Clear();
        PlainText.Clear();
        ShowText.IsChecked = false;
        Advanced.IsExpanded = false;
        Fields.DataContext = new ConnectionForm(provider.Id);
        _viewModel.ClearMessage();
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        FileDialog dialog = OpenMode.SelectedValue is "ReadWriteCreate"
            ? new SaveFileDialog { Title = "选择或创建数据库文件", DefaultExt = ".db", OverwritePrompt = false }
            : new OpenFileDialog { Title = "选择数据库文件" };
        dialog.Filter = "SQLite 数据库|*.db;*.sqlite;*.sqlite3;*.db3|所有文件|*.*";
        if (dialog.ShowDialog(this) == true)
            FilePath.Text = dialog.FileName;
    }

    private async void Test_Click(object sender, RoutedEventArgs e) => await OpenAsync(testOnly: true);

    private async void Connect_Click(object sender, RoutedEventArgs e) => await OpenAsync(testOnly: false);

    private async Task OpenAsync(bool testOnly)
    {
        if (_operation != null)
            return;

        var form = (ConnectionForm)Fields.DataContext;
        string input;
        try
        {
            input = form.BuildConnectionString(ShowText.IsChecked == true ? PlainText.Text : SecretText.Password);
        }
        catch (ValidationException error)
        {
            _viewModel.ShowError(error.Message);
            return;
        }
        catch (ArgumentException)
        {
            _viewModel.ShowError("连接参数中包含无效字符。");
            return;
        }

        using var operation = new CancellationTokenSource();
        _operation = operation;
        var success = await _viewModel.OpenAsync(input, testOnly, operation.Token);
        _operation = null;

        if (success && !testOnly)
            DialogResult = true;
        else if (_closeRequested)
            Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_operation != null)
        {
            e.Cancel = true;
            _closeRequested = true;
            _operation.Cancel();
        }
        base.OnClosing(e);
    }

    private void ShowText_Click(object sender, RoutedEventArgs e)
    {
        if (ShowText.IsChecked == true)
        {
            PlainText.Text = SecretText.Password;
            SecretText.Clear();
            PlainText.CaretIndex = PlainText.Text.Length;
            PlainText.Focus();
        }
        else
        {
            SecretText.Password = PlainText.Text;
            PlainText.Clear();
            SecretText.Focus();
        }
    }

    private void InputChanged(object sender, RoutedEventArgs e) => _viewModel.ClearMessage();
}
