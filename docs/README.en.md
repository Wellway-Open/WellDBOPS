# Well DBOPS developer guide

[简体中文](README.md) · English · [Back to overview](../README.en.md)

## Build and run

Install the .NET 10 SDK on Windows, then run these commands from the repository root.

```powershell
dotnet build WellDBOPS.slnx
dotnet test WellDBOPS.slnx
dotnet run --project src/WellDBOPS
```

## Project layout

The [WPF app](../src/WellDBOPS/) uses [IDatabaseOperations](../src/WellDBOPS.Infrastructure/Interfaces/IDatabaseOperations.cs) to work with [four database providers](../src/WellDBOPS.Infrastructure/Implementations/). [Directory.Packages.props](../Directory.Packages.props) manages dependency versions for the [infrastructure project](../src/WellDBOPS.Infrastructure/).

## File backups

A regular backup keeps the original database or table. **Back up and delete** deletes it after the backup file is saved successfully.

| Database | Format | Requirements |
| --- | --- | --- |
| SQLite | `.db` | Uses the bundled driver |
| SQL Server | `.bak` | SQL Server needs write access to the backup directory. Single-table backups also require LocalDB. |
| MySQL | `.sql` | Local Docker with the `mysql:8.4` image |
| PostgreSQL | `.dump` | Local Docker with a `postgres` image matching the server’s major version |

## Tests

The [test project](../test/WellDBOPS.Tests/) runs SQLite, WPF, and input validation tests by default. Set `WELLDBOPS_TEST_LOCALDB=1` to include LocalDB tests.

Set `WDO_TEST_MYSQL` and `WDO_TEST_PG` to connection strings for disposable test instances. Set `WDO_DISPOSABLE_DELETE_TEST=1` to test backup and deletion on those instances.
