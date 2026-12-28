using System.ComponentModel.DataAnnotations;
using System.Data.Common;

namespace WellDBOPS.ViewModels;

// 仅用于连接窗口。密码在提交时传入，不随表单保存。
internal sealed class ConnectionForm(string providerId)
{
    public bool IsSqlite => providerId == "sqlite";
    public bool IsServer => !IsSqlite;
    public bool IsSqlServer => providerId == "sqlserver";
    public bool IsPostgres => providerId == "postgresql";
    public bool HasSslMode => providerId is "mysql" or "postgresql";

    public string FilePath { get; set; } = "";
    public string Mode { get; set; } = "ReadWrite";
    public string Cache { get; set; } = "Default";
    public string Host { get; set; } = "localhost";
    public string Port { get; set; } = providerId switch
    {
        "mysql" => "3306",
        "postgresql" => "5432",
        "sqlserver" => "1433",
        _ => ""
    };
    public string Instance { get; set; } = "";
    public bool WindowsAuthentication { get; set; } = providerId == "sqlserver";
    public string UserName { get; set; } = "";
    public string Database { get; set; } = providerId == "postgresql" ? "postgres" : "";
    public string Schema { get; set; } = "public";
    public bool Encrypt { get; set; } = true;
    public bool TrustServerCertificate { get; set; }
    public string Timeout { get; set; } = providerId == "sqlite" ? "30" : "15";
    public string[] SslModes { get; } = providerId == "postgresql"
        ? ["Prefer", "Require", "VerifyCA", "VerifyFull", "Allow", "Disable"]
        : ["Preferred", "Required", "VerifyCA", "VerifyFull", "Disabled"];
    public string SslMode { get; set; } = providerId == "postgresql" ? "Prefer" : "Preferred";

    public string BuildConnectionString(string password)
    {
        if (!int.TryParse(Timeout, out int timeout) || timeout is < 1 or > 1024)
            throw new ValidationException("超时时间应为 1 到 1024 之间的整数（秒）。");

        // 由 ADO.NET 处理分号、引号和首尾空格等特殊字符。
        var builder = new DbConnectionStringBuilder();
        if (IsSqlite)
        {
            if (Mode != "Memory" && string.IsNullOrWhiteSpace(FilePath))
                throw new ValidationException("请选择数据库文件。");
            builder["Data Source"] = Mode == "Memory" ? ":memory:" : FilePath.Trim();
            builder["Mode"] = Mode;
            builder["Cache"] = Cache;
            builder["Default Timeout"] = timeout;
            return builder.ConnectionString;
        }

        string host = Host.Trim();
        if (host.Length == 0)
            throw new ValidationException("请输入服务器地址。");
        bool namedInstance = IsSqlServer && !string.IsNullOrWhiteSpace(Instance);
        int port = 0;
        if (!namedInstance && (!int.TryParse(Port, out port) || port is < 1 or > 65535))
            throw new ValidationException("端口应为 1 到 65535 之间的整数。");

        if (IsSqlServer)
        {
            builder["Server"] = namedInstance ? $@"{host}\{Instance.Trim()}" : $"{host},{port}";
            builder["Integrated Security"] = WindowsAuthentication;
            builder["Encrypt"] = Encrypt;
            builder["TrustServerCertificate"] = TrustServerCertificate;
        }
        else
        {
            builder[IsPostgres ? "Host" : "Server"] = host;
            builder["Port"] = port;
            builder["SSL Mode"] = SslMode;
            if (IsPostgres && !string.IsNullOrWhiteSpace(Schema))
                builder["Search Path"] = Schema.Trim();
        }

        if (!IsSqlServer || !WindowsAuthentication)
        {
            if (string.IsNullOrWhiteSpace(UserName))
                throw new ValidationException("请输入用户名。");
            builder["User ID"] = UserName.Trim();
            builder["Password"] = password;
        }
        if (!string.IsNullOrWhiteSpace(Database))
            builder["Database"] = Database.Trim();
        builder[IsPostgres ? "Timeout" : "Connection Timeout"] = timeout;
        return builder.ConnectionString;
    }
}
