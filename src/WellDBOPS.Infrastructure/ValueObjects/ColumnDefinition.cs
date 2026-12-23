namespace WellDBOPS.Infrastructure.ValueObjects;

/// <summary>字段定义。类型保留长度、精度和小数位等原生声明，例如 decimal(18, 2)。</summary>
public sealed record ColumnDefinition(
    string Name,
    string DataType,
    bool IsNullable,
    string? DefaultExpression,
    bool IsPrimaryKey,
    bool IsAutoIncrement);
