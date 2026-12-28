using System.Data.Common;

namespace WellDBOPS.Core.Abstractions;

public interface IConnectionService
{
    IReadOnlyList<IDatabaseProvider> Providers { get; }
    IDatabaseProvider? CurrentProvider { get; }
    bool IsConnected { get; }

    // 连接由服务持有，调用方仅借用，不负责释放。
    DbConnection? CurrentConnection { get; }

    Task ConnectAsync(string providerId, string connectionString, CancellationToken cancellationToken = default);
    Task TestAsync(string providerId, string connectionString, CancellationToken cancellationToken = default);
    Task DisconnectAsync();
}
