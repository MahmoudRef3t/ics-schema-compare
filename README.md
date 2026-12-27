# ICS Schema Compare

Windows desktop tool that compares the **schema** of two SQL Server databases and can apply the differences.
Schema only — no data compare.

## What it does

- One screen: source/target header, difference tree by object type, difference list, script panel
  (Sync Script / Undo Script / Report), compare button.
- Compares tables (columns, types, nullability, defaults, identity), indexes and keys, foreign keys,
  check constraints, views, stored procedures, functions, triggers and schemas.
- Counts are **changed objects**, not changes inside them. Whitespace, comments, keyword case and
  `CREATE` vs `ALTER` never count as a difference.
- Script panel shows the sync script with added/removed lines coloured, plus the generated undo script.
- Run on target: tick objects → Run. Statements run one by one, failures are reported and the run
  continues. The **Undo script is written to disk before anything is executed**.
  Logs: `%LOCALAPPDATA%\IcsSchemaCompare\logs`, undo scripts: `%LOCALAPPDATA%\IcsSchemaCompare\undo`.

## Requirements

- Windows, .NET 8 Desktop Runtime (framework-dependent build, small exe, no bundled runtime).
- SQL Server 2008 and newer. All metadata queries avoid OFFSET/FETCH, CREATE OR ALTER, IIF, CONCAT,
  TRY_CONVERT, STRING_AGG and `sys.sequences`, so compatibility level 100 works.

## Build

```
dotnet build src/IcsSchemaCompare/IcsSchemaCompare.csproj -c Release
dotnet publish src/IcsSchemaCompare/IcsSchemaCompare.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
```

Open `IcsSchemaCompare.sln` in Visual Studio and press F5.

## Test

```
dotnet test tests/IcsSchemaCompare.Tests/IcsSchemaCompare.Tests.csproj
```

Unit tests cover the SQL normalizer, the comparer, script/undo generation and SQL Server 2008 syntax
guards. `LiveServerTests` runs a full compare → apply → re-compare cycle against a real server when
`ICS_TEST_SQL` / `ICS_TEST_SQL_USER` / `ICS_TEST_SQL_PASSWORD` are set (CI runs it against a container).

## Screenshots

The window can render itself to a PNG (used by CI):

```
IcsSchemaCompare.exe --demo --shot screenshots\main.png
```

`--demo` fills the window with sample data; `--smoke` opens the window, writes a log line and exits.

## Continuous integration

`.github/workflows/ci.yml` runs on every push:

- `test` (ubuntu): unit tests plus a live cycle against a SQL Server container - it creates two throwaway
  databases, compares them, applies the generated script and re-compares, expecting zero differences.
- `windows`: publishes the framework-dependent single exe, starts it once (`--smoke`), renders three
  screenshots of the real window, uploads them as artifacts and refreshes the `trial` release.

## If something goes wrong

Nothing is shown as a .NET exception. Every failure becomes one short message in the app, in Arabic or English, and the full detail goes to a log file you can send:

- `%LOCALAPPDATA%\IcsSchemaCompare\logs\app-YYYYMMDD.log`
- The About window shows the exact folder.

The log records each step (startup, connect, read schema, compare, script generation, execution, undo), every failure with the exception type, message and stack, and the path of the undo script written before each run. Connection failures keep the server's own words at the end of the message so the real reason is never lost.
