using System.ComponentModel;
using System.Windows;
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
        DataContext = viewModel;
    }

    private async void Test_Click(object sender, RoutedEventArgs e) => await OpenAsync(testOnly: true);

    private async void Connect_Click(object sender, RoutedEventArgs e) => await OpenAsync(testOnly: false);

    private async Task OpenAsync(bool testOnly)
    {
        if (_operation != null)
            return;

        using var operation = new CancellationTokenSource();
        _operation = operation;
        var input = ShowText.IsChecked == true ? PlainText.Text : SecretText.Password;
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
