using System.Data;
using System.Data.Common;
using WellDBOPS.Core.Abstractions;

namespace WellDBOPS.Core.Services;

public sealed class ConnectionService(IEnumerable<IDatabaseProvider> providers) : IConnectionService, IDisposable
{
    private readonly SemaphoreSlim _operation = new(1, 1);

    public IReadOnlyList<IDatabaseProvider> Providers { get; } = providers.ToList().AsReadOnly();
    public IDatabaseProvider? CurrentProvider { get; private set; }
    public DbConnection? CurrentConnection { get; private set; }
    public bool IsConnected => CurrentConnection?.State == ConnectionState.Open;

    public Task ConnectAsync(string providerId, string connectionString, CancellationToken cancellationToken = default) =>
        OpenAsync(providerId, connectionString, false, cancellationToken);

    public Task TestAsync(string providerId, string connectionString, CancellationToken cancellationToken = default) =>
        OpenAsync(providerId, connectionString, true, cancellationToken);

    private async Task OpenAsync(string providerId, string connectionString, bool testOnly, CancellationToken token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        token.ThrowIfCancellationRequested();
        if (!_operation.Wait(0))
            throw new InvalidOperationException("正在处理连接，请稍后再试。");

        try
        {
            if (IsConnected)
                throw new InvalidOperationException("请先断开当前数据库连接。");

            var provider = Providers.SingleOrDefault(p => string.Equals(p.Id, providerId, StringComparison.OrdinalIgnoreCase))
                ?? throw new ArgumentException("不支持该数据库类型。", nameof(providerId));

            await ReleaseConnectionAsync();
            var connection = provider.CreateConnection(connectionString);
            try
            {
                await connection.OpenAsync(token);
                token.ThrowIfCancellationRequested();
                if (!testOnly)
                {
                    CurrentConnection = connection;
                    CurrentProvider = provider;
                }
            }
            finally
            {
                // 测试、取消或打开失败时，服务不保留这个连接。
                if (CurrentConnection != connection)
                    await connection.DisposeAsync();
            }
        }
        finally
        {
            _operation.Release();
        }
    }

    public async Task DisconnectAsync()
    {
        await _operation.WaitAsync();
        try
        {
            await ReleaseConnectionAsync();
        }
        finally
        {
            _operation.Release();
        }
    }

    private async Task ReleaseConnectionAsync()
    {
        var connection = CurrentConnection;
        CurrentConnection = null;
        CurrentProvider = null;
        if (connection != null)
            await connection.DisposeAsync();
    }

    public void Dispose()
    {
        CurrentConnection?.Dispose();
        CurrentConnection = null;
        CurrentProvider = null;
        _operation.Dispose();
    }
}
