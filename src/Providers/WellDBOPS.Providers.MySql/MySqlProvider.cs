using System.Data.Common;
using MySqlConnector;
using WellDBOPS.Core.Abstractions;

namespace WellDBOPS.Providers.MySql;

public sealed class MySqlProvider : IDatabaseProvider
{
    public string Id => "mysql";
    public string DisplayName => "MySQL";
    public string ConnectionStringExample => "Server=localhost;Port=3306;Database=demo;User ID=user;Password=...;";

    public DbConnection CreateConnection(string connectionString) =>
        new MySqlConnection(connectionString);
}
