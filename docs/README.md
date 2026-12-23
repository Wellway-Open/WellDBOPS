# Well DBOPS 开发说明

简体中文 · [English](README.en.md) · [返回首页](../README.md)

## 项目结构

- [src/WellDBOPS](../src/WellDBOPS/) 为 .NET 10 WPF 主项目，提供连接、对象浏览、归档恢复和 SQL 文件执行界面。
- [src/WellDBOPS.Infrastructure](../src/WellDBOPS.Infrastructure/) 包含运维接口、四种数据库实现和查询结果类型。
- [test/WellDBOPS.Tests](../test/WellDBOPS.Tests/) 包含 xUnit 测试。
- [docs/assets](assets/) 用于存放文档图片。

## 构建

在 Windows 上安装 .NET 10 或更高版本的 SDK 后，在仓库根目录执行以下命令。

```powershell
dotnet build WellDBOPS.slnx
dotnet test WellDBOPS.slnx
dotnet run --project src/WellDBOPS
```

## 运维接口

[四种实现](../src/WellDBOPS.Infrastructure/Implementations/) 共用 [IDatabaseOperations](../src/WellDBOPS.Infrastructure/Interfaces/IDatabaseOperations.cs)。驱动版本由 [Directory.Packages.props](../Directory.Packages.props) 统一固定。

| 数据库 | 整库归档与恢复 |
| --- | --- |
| SQLite | 仅限 Windows 离线文件。库名为含扩展名的文件名，时间戳追加到末尾。恢复时连接指向归档文件。 |
| SQL Server | 通过 master 修改用户库名。不会强制断开其他连接。 |
| PostgreSQL | 通过 postgres 维护库改名。目标库不能有活动连接，名称限 63 个 UTF-8 字节。 |
| MySQL | 整库改名抛出 NotSupportedException，保留表级改名功能。 |

归档仅改变名称。调用方需保存原名和返回的归档名。恢复时校验原名和 14 位时间戳，目标已存在时停止。表归档遇到跨架构同名表时拒绝执行。不要把改名当作独立备份。

仅执行可信 SQL 文件，脚本可能部分生效。SQL Server 支持单独一行的 GO。其他驱动直接接收 SQL，不解析命令行客户端专用指令。

## 隔离测试

默认运行 SQLite 及参数校验测试。设置 `WELLDBOPS_TEST_LOCALDB=1` 可使用新建的临时 LocalDB 实例。容器测试只应连接一次性测试实例，分别通过 `WDO_TEST_PG` 和 `WDO_TEST_MYSQL` 提供不含数据库名的连接字符串。测试创建随机命名的数据库，运行后随容器一起清理。
