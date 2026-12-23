# Well DBOPS developer guide

[简体中文](README.md) · English · [Back to overview](../README.en.md)

## Project layout

- [src/WellDBOPS](../src/WellDBOPS/) contains the .NET 10 WPF interface for connections, object browsing, archiving, name restoration and SQL scripts.
- [src/WellDBOPS.Infrastructure](../src/WellDBOPS.Infrastructure/) contains the operations interface, four providers and query result types.
- [test/WellDBOPS.Tests](../test/WellDBOPS.Tests/) contains xUnit tests.
- [docs/assets](assets/) holds documentation images.

## Build

With the .NET 10 SDK or later installed on Windows, run the following command from the repository root.

```powershell
dotnet build WellDBOPS.slnx
dotnet test WellDBOPS.slnx
dotnet run --project src/WellDBOPS
```

## Database operations

All [four providers](../src/WellDBOPS.Infrastructure/Implementations/) implement [IDatabaseOperations](../src/WellDBOPS.Infrastructure/Interfaces/IDatabaseOperations.cs). [Directory.Packages.props](../Directory.Packages.props) pins the driver versions.

| Database | Database rename and restore |
| --- | --- |
| SQLite | Offline Windows files only. The timestamp follows the full filename including its extension. Connect to the archived file to restore it. |
| SQL Server | Renames user databases through master without disconnecting other sessions. |
| PostgreSQL | Uses the postgres maintenance database. Close active connections first. Names are limited to 63 UTF-8 bytes. |
| MySQL | Database renames throw NotSupportedException. Table renames are supported. |

Keep both original and archived names. Restoration validates the original name and 14-digit timestamp and fails if the destination exists. Table archiving rejects ambiguous names across schemas. Renaming creates no independent backup.

Run trusted SQL only. Scripts can take effect partially. SQL Server accepts GO on its own line. Other providers send SQL directly to the driver without parsing client commands.

## Isolated tests

SQLite and validation tests run by default. Set `WELLDBOPS_TEST_LOCALDB=1` to run against a fresh LocalDB instance. For disposable containers only, set `WDO_TEST_PG` and `WDO_TEST_MYSQL` to connection strings without a database name. These tests create randomly named databases that are discarded with the containers.
