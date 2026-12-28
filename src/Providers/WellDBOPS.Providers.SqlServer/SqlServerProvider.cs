using System.Data.Common;
using Microsoft.Data.SqlClient;
using WellDBOPS.Core.Abstractions;

namespace WellDBOPS.Providers.SqlServer;

public sealed class SqlServerProvider : IDatabaseProvider
{
    public string Id => "sqlserver";
    public string DisplayName => "SQL Server";
    public string ConnectionStringExample => "Server=localhost;Database=demo;Integrated Security=True;";

    public DbConnection CreateConnection(string connectionString) =>
        new SqlConnection(connectionString);
}
