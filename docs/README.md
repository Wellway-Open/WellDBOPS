# Well DBOPS 开发说明

简体中文 · [English](README.en.md) · [返回首页](../README.md)

## 构建与运行

在 Windows 上安装 .NET 10 SDK，在仓库根目录运行以下命令。

```powershell
dotnet build WellDBOPS.slnx
dotnet test WellDBOPS.slnx
dotnet run --project src/WellDBOPS
```

## 项目结构

[WPF 界面](../src/WellDBOPS/) 通过 [IDatabaseOperations](../src/WellDBOPS.Infrastructure/Interfaces/IDatabaseOperations.cs) 调用[四种数据库实现](../src/WellDBOPS.Infrastructure/Implementations/)。[基础设施项目](../src/WellDBOPS.Infrastructure/) 的依赖版本由 [Directory.Packages.props](../Directory.Packages.props) 管理。

## 文件备份

普通备份保留原库或原表。“备份并删除”在文件保存成功后删除原库或原表。

| 数据库 | 格式 | 运行要求 |
| --- | --- | --- |
| SQLite | `.db` | 使用内置驱动 |
| SQL Server | `.bak` | SQL Server 需能写入备份目录，单表备份还需 LocalDB |
| MySQL | `.sql` | 本机 Docker 已有 `mysql:8.4` 镜像 |
| PostgreSQL | `.dump` | 本机 Docker 已有与服务器主版本匹配的 `postgres` 镜像 |

## 测试

[测试项目](../test/WellDBOPS.Tests/) 默认运行 SQLite、WPF 和参数校验测试。设置 `WELLDBOPS_TEST_LOCALDB=1` 可启用 LocalDB 测试。

用 `WDO_TEST_MYSQL` 和 `WDO_TEST_PG` 指定一次性测试实例的连接字符串。设置 `WDO_DISPOSABLE_DELETE_TEST=1` 可在这两种实例上测试备份并删除。
