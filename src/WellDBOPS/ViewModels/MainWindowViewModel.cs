using System.ComponentModel;
using WellDBOPS.Core.Abstractions;

namespace WellDBOPS.ViewModels;

public sealed class MainWindowViewModel(IConnectionService service) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public bool IsConnected => service.IsConnected;
    public bool CanConnect => !IsConnected && !IsDisconnecting;
    public bool IsDisconnecting { get; private set; }
    public string Status => IsDisconnecting ? "正在断开…" : IsConnected ? "已连接" : "未连接";
    public string Heading => IsConnected ? $"{service.CurrentProvider?.DisplayName} 已连接" : "连接到数据库";
    public string Description => IsConnected
        ? "当前会话已建立。切换数据库前，请先断开连接。"
        : "选择数据库类型并输入连接字符串，开始新的会话。";

    public ConnectionViewModel CreateConnectionViewModel() => new(service);

    public void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));

    public async Task DisconnectAsync()
    {
        IsDisconnecting = true;
        Refresh();
        try
        {
            await service.DisconnectAsync();
        }
        finally
        {
            IsDisconnecting = false;
            Refresh();
        }
    }
}
