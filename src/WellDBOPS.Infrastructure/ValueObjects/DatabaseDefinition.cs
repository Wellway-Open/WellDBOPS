namespace WellDBOPS.Infrastructure.ValueObjects;

/// <summary>数据库名称、字符集、排序规则及建库语句。无法获取的可选信息为 null。</summary>
public sealed record DatabaseDefinition(
    string Name,
    string? CharacterSet,
    string? Collation,
    string? CreateSql);
