namespace WellDBOPS.Infrastructure.ValueObjects;

/// <summary>索引定义。复合索引的键列按索引顺序排列。</summary>
public sealed record IndexDefinition(
    string Name,
    IReadOnlyList<string> KeyColumns,
    bool IsUnique,
    bool IsPrimaryKey);
