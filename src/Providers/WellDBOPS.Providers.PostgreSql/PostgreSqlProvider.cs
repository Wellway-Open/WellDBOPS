using System.Data.Common;
using Npgsql;
using WellDBOPS.Core.Abstractions;

namespace WellDBOPS.Providers.PostgreSql;

public sealed class PostgreSqlProvider : IDatabaseProvider
{
    public string Id => "postgresql";
    public string DisplayName => "PostgreSQL";
    public string ConnectionStringExample => "Host=localhost;Port=5432;Database=demo;Username=user;Password=...;";

    public DbConnection CreateConnection(string connectionString) =>
        new NpgsqlConnection(connectionString);
}
