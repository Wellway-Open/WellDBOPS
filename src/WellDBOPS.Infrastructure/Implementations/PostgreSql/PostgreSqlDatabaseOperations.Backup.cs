using Npgsql;
using WellDBOPS.Infrastructure.ValueObjects;

namespace WellDBOPS.Infrastructure.Implementations;

public sealed partial class PostgreSqlDatabaseOperations
{
    protected override string MaintenanceDatabase => "postgres";

    protected override bool IsSystemDatabase(string name) =>
        name.ToLowerInvariant() is "postgres" or "template0" or "template1";

    protected override async Task WriteBackupAsync(
        string connection, string database, TableIdentifier? table, string file)
    {
        var options = new NpgsqlConnectionStringBuilder(connection);
        await using var db = (NpgsqlConnection)Connect(connection, database);
        await db.OpenAsync();
        var version = db.PostgreSqlVersion.Major;
        string[] scope = table == null ? [] : ["--strict-names", "--table=" + Qualified(table)];
        string[] command = ["env", "PGHOST=" + BackupTool.Host(options.Host!), "PGPORT=" + options.Port,
            "PGUSER=" + options.Username, "PGDATABASE=" + database,
            "PGSSLMODE=" + options.SslMode.ToString().ToLowerInvariant(),
            "pg_dump", "--no-password", "--format=custom", .. scope];
        await BackupTool.DumpAsync($"postgres:{version}", options.Password ?? "", command, file);
    }
}
