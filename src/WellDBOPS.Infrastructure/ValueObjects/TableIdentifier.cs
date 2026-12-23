namespace WellDBOPS.Infrastructure.ValueObjects;

/// <summary>唯一定位连接中的一张表。不区分架构的数据库使用 null 作为架构名。</summary>
public sealed record TableIdentifier(string DatabaseName, string? SchemaName, string TableName);
