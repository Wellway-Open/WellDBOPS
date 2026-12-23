# Well DBOPS

<p align="center">
  <img src="docs/assets/banner.en.png" width="480" alt="WellDBOPS">
</p>

<p align="center">
  <a href="LICENSE.en"><img src="https://img.shields.io/badge/license-WAL--1.0-green?style=flat-square" alt="License WAL-1.0"></a>
</p>

[简体中文](README.md) · English

Well DBOPS is a database administration tool by 上海瓦维科技有限公司.

It lets you inspect databases and table structures, archive databases or tables with timestamped names, and run SQL files on Windows.

Before rebuilding a table, you can review its columns, indexes, and row count, then archive it to free up its original name for the new table. Archiving renames the existing object without creating a separate backup.

## Features

- **Database connections** — Open or create a SQLite file, or connect to SQL Server, MySQL, or PostgreSQL using a host, port, and credentials. SQL Server also supports Windows authentication.
- **Database and table browser** — Browse databases available to your account, search by table or schema name, and refresh the list after changes.
- **Database details** — Check the number of tables and review the character set and collation when available.
- **Columns and indexes** — Inspect data types, defaults, nullability, primary keys, and auto-increment settings. Review index names, key column order, and uniqueness.
- **Row counts** — See an estimated row count when available, or request an exact count for the selected table.
- **Table archiving** — Append a timestamp down to the second while preserving the table and its data. For example, `Orders2024` becomes `Orders202420261223211816`.
- **Database archiving** — Rename user databases in SQL Server and PostgreSQL. SQLite archives a closed local file by renaming it. MySQL supports table archiving only.
- **Name restoration** — Confirm the archived and original names before restoring a database or table name. Trailing digits are preserved. Restoration stops if the original name is already in use.
- **SQL files** — Check the file path and target connection before running a script to create a database on a server or tables in a selected database. SQL Server accepts `GO` on its own line between batches. Some statements may take effect even if the script fails.

## License

The [Well Attribution License 1.0 (WAL-1.0)](LICENSE.en) allows you to use, copy, modify, compile and distribute the software free of charge under its terms. Commercial use, closed-source distribution and integration into commercial products are permitted without publishing source code.

Under the free license, retain the original copyright notice and full license text and include both with distributions. The original software, modified versions, derivative works and integrated products must prominently display the following exact attribution where users can see it, including for personal and internal use.

> Powered by 上海瓦维科技有限公司

Before removing, replacing, hiding or modifying attribution, obtain written commercial authorization from 上海瓦维科技有限公司 and pay the agreed fees. The [Chinese license](LICENSE) prevails in case of ambiguity or inconsistency with the [English license](LICENSE.en).

Copyright (c) 2026 上海瓦维科技有限公司
