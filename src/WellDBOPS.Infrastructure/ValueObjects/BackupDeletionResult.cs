namespace WellDBOPS.Infrastructure.ValueObjects;

public enum DeletionStatus { NotDeleted, Deleted }

/// <summary>返回已保存的文件路径及删除命令的执行结果。</summary>
public sealed record BackupDeletionResult(string BackupFilePath, DeletionStatus Status, string? Detail = null);
