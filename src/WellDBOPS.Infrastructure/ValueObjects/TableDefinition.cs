namespace WellDBOPS.Infrastructure.ValueObjects;

/// <summary>表结构及行数。字段按定义顺序排列，无法估算行数时 RowCount 为 null，建表语句不可用时 CreateSql 为 null。</summary>
public sealed record TableDefinition(
    TableIdentifier Table,
    IReadOnlyList<ColumnDefinition> Columns,
    IReadOnlyList<IndexDefinition> Indexes,
    long? RowCount,
    bool IsRowCountExact,
    string? CreateSql);
