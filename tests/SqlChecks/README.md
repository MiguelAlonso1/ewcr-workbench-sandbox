# SQL integration checks

Two entry points use the SQL fixtures in `tests/fixtures/sql`:

- `dotnet run --project tests/SqlChecks` (12 comparisons against the JSON fixtures)
- the `[SqlFact]` tests in `tests/Checks/SqlWriteChecks.cs` (create, update, delete, concurrency)

## Isolated mode (recommended)

Set `WORKBENCH_SQL_ISOLATED=1`. The run creates its own databases named `EwcrTest_Acrs_<8 hex>` and
`EwcrTest_Ernie_<8 hex>`, builds the schema, seeds them from the scripts, runs, then drops exactly those two databases
(tracked by name, never by pattern). It never reads or writes any other database, including your existing LocalDB sandbox.
The fixtures must match the JSON exactly, so the run is repeatable.

| Variable | Meaning |
|---|---|
| `WORKBENCH_SQL_ISOLATED` | `1` enables isolated mode (SqlChecks needs only this). |
| `WORKBENCH_SQL_TEST` | `1` also required for the xUnit `[SqlFact]` tests; without it they report Skipped. |
| `WORKBENCH_SQL_SERVER` | Server. Defaults to `(localdb)\MSSQLLocalDB` on Windows; required elsewhere. |
| `WORKBENCH_SQL_USER`, `WORKBENCH_SQL_PASSWORD` | Optional SQL login (user defaults to `sa` when only a password is set). Omit both for integrated authentication. |

A SQL login is accepted by the app's sandbox guard only for `EwcrTest_*` databases on a loopback server.

### Windows LocalDB (integrated authentication)

```powershell
$env:WORKBENCH_SQL_TEST = '1'; $env:WORKBENCH_SQL_ISOLATED = '1'
dotnet run --project tests/SqlChecks
dotnet test tests/Checks --filter "FullyQualifiedName~SqlWriteTests"
```

### SQL login (for example SQL Server in Docker)

```bash
export WORKBENCH_SQL_TEST=1 WORKBENCH_SQL_ISOLATED=1
export WORKBENCH_SQL_SERVER='127.0.0.1,14334' WORKBENCH_SQL_USER=sa WORKBENCH_SQL_PASSWORD='<password>'
dotnet run --project tests/SqlChecks
dotnet test tests/Checks
```

## Existing sandbox mode

Without `WORKBENCH_SQL_ISOLATED`, `tests/SqlChecks` reads `%LOCALAPPDATA%\EWCR\sandbox.json` and runs read-only against
the LocalDB sandbox already provisioned there. Edited data in that sandbox can fail the fixture ID comparison. The legacy
write test (`WORKBENCH_SQL_TEST=1`, `WORKBENCH_SQL_SERVER`, `WORKBENCH_SQL_PASSWORD`, optional `WORKBENCH_SQL_DATABASE`)
still targets a throwaway database you loaded yourself.
