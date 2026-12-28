using System.Data.Common;

namespace WellDBOPS.Core.Abstractions;

public interface IDatabaseProvider
{
    string Id { get; }
    string DisplayName { get; }
    string ConnectionStringExample { get; }

    DbConnection CreateConnection(string connectionString);
}
