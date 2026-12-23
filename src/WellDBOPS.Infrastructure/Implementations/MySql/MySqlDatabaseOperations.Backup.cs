using MySql.Data.MySqlClient;
using WellDBOPS.Infrastructure.ValueObjects;

namespace WellDBOPS.Infrastructure.Implementations;

public sealed partial class MySqlDatabaseOperations
{
    protected override bool IsSystemDatabase(string name) =>
        name.ToLowerInvariant() is "mysql" or "sys" or "information_schema" or "performance_schema";

    protected override Task WriteBackupAsync(
        string connection, string database, TableIdentifier? table, string file)
    {
        var options = new MySqlConnectionStringBuilder(connection);
        string[] scope = table == null
            ? ["--routines", "--events", "--databases", "--", database]
            : ["--", database, table.TableName];
        string[] command = ["mysqldump", "--no-defaults", "--protocol=tcp",
            "--host=" + BackupTool.Host(options.Server), "--port=" + options.Port, "--user=" + options.UserID,
            "--ssl-mode=" + options.SslMode.ToString().ToUpperInvariant(), "--default-character-set=utf8mb4",
            "--single-transaction", "--quick", "--hex-blob", "--triggers", "--set-gtid-purged=OFF",
            "--no-tablespaces", "--skip-add-drop-table", "--skip-add-locks", .. scope];
        return BackupTool.DumpAsync("mysql:8.4", options.Password, command, file);
    }
}
