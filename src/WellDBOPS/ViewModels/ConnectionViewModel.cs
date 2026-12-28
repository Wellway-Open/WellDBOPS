using System.ComponentModel;
using System.Data.Common;
using WellDBOPS.Core.Abstractions;

namespace WellDBOPS.ViewModels;

public sealed class ConnectionViewModel(IConnectionService service) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public IReadOnlyList<IDatabaseProvider> Providers => service.Providers;
    public IDatabaseProvider SelectedProvider { get; set; } = service.Providers.First();
    public bool IsBusy { get; private set; }
    public bool HasError { get; private set; }
    public string Message { get; private set; } = "";

    public void ClearMessage()
    {
        if (!IsBusy && Message.Length > 0)
            SetMessage("");
    }

    internal void ShowError(string message) => SetMessage(message, true);

    public async Task<bool> OpenAsync(string connectionString, bool testOnly, CancellationToken token)
    {
        if (IsBusy)
            return false;

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            SetMessage("请填写连接信息。", true);
            return false;
        }

        var id = SelectedProvider.Id;
        IsBusy = true;
        SetMessage(testOnly ? "正在测试连接…" : "正在连接…");
        try
        {
            // SQLite 的 OpenAsync 也可能同步执行，不占用界面线程。
            await Task.Run(() => testOnly
                ? service.TestAsync(id, connectionString, token)
                : service.ConnectAsync(id, connectionString, token), token);
            // 在驱动已完成、界面尚未收到结果时，用户仍可能按下取消。
            if (token.IsCancellationRequested)
            {
                if (!testOnly)
                    await service.DisconnectAsync();
                return false;
            }

            SetMessage(testOnly ? "测试成功，可以连接。" : "已连接。");
            return true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            SetMessage("操作已取消。");
        }
        catch (Exception error)
        {
            // 驱动的异常文本可能含有凭据或连接字符串。
            SetMessage(error switch
            {
                ArgumentException or FormatException or KeyNotFoundException => "请检查连接参数的格式。",
                TimeoutException => "连接超时，请检查服务器地址和网络。",
                DbException => "连接失败，请检查数据库地址、文件路径和访问权限。",
                _ => "无法建立连接，请检查数据库类型和连接参数。"
            }, true);
        }
        finally
        {
            IsBusy = false;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsBusy)));
        }

        return false;
    }

    private void SetMessage(string message, bool hasError = false)
    {
        Message = message;
        HasError = hasError;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }
}
