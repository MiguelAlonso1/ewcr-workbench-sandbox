# ACRS write-schema verification (decision W3)

The Workbench writer (`Core/SqlRequestWriter.cs`) inserts into `tblRequestMilestones` and `tblHistory` using column names,
types, lengths and numbering rules that are guesses (`tests/fixtures/contracts/assumptions.md`, section 8, W3).
Until the owner checks them against real ACRS, live writes stay off. This folder makes the check mechanical.

| File | What it is |
|---|---|
| `verify-acrs-write-schema.sql` | Read-only script. Prints the real definition of every table and column the writer touches. |
| `writer-assumptions.json` | What the writer assumes, per table and column (use, type, length, parameter). |

`tests/Checks/WriterSchemaAssumptionTests.cs` fails if the json stops matching the INSERT statements, parameter types and
sizes in `SqlRequestWriter.cs`, if the SQL script's assumption list differs from the json, if the verified part of the
json disagrees with `acrs-schema.csv`, or if the script contains anything but SELECTs. Change the writer, the json and
the script together.

## Safety

The script contains only `SELECT` (and `SET NOCOUNT` / `SET LOCK_TIMEOUT`). No DDL, no INSERT/UPDATE/DELETE, no temp tables or
table variables, no stored procedure calls. Section 7 reads row counts and `MAX` of the id columns with `NOLOCK`; delete that
section if even reading data is not wanted. Run with an ordinary read login. Nothing here changes the app's write setting.

## Run it

Windows authentication, from a Windows machine that can reach ACRS (the same login the Workbench uses):

```
sqlcmd -S <acrs server> -d <acrs database> -E -C -i tools\schema\verify-acrs-write-schema.sql -o acrs-schema-output.txt
```

`-E` = Windows login, `-C` = trust the server certificate (drop it if the certificate is trusted). In SSMS: connect with
Windows Authentication, open the file, choose the ACRS database, Execute (use "Results to Grid" or "Results to File").
Check section 0 first: server and database must be the intended ones.

## Read the output

| Section | Look for |
|---|---|
| 1 tables | any `MISSING`; `can_insert`/`can_update`/`can_delete` = 0 for the writer's login. |
| 2 assumed vs actual | the answer table. Every row must say `ok`. `MISSING COLUMN`, `TYPE DIFFERS`, `TOO SHORT`, `IDENTITY`, `COMPUTED`, and especially `NOT SUPPLIED BUT REQUIRED` (a NOT NULL column without default that the writer never names; the INSERT would fail) each need a code or decision change. `LENGTH DIFFERS` is usually harmless if the real column is longer. `datetime` instead of `datetime2` is probably harmless. |
| 3 columns | full definitions; compare with `writer-assumptions.json`. |
| 4a keys/indexes | the key of `tblRequestMilestones` (is it `(intSysId, seq)`?) and `tblHistory` (is `histId` the key, alone or with `intSysId`?); unique indexes the MAX+1 numbering could violate. |
| 4b/4c | check constraints and foreign keys (delete order; rows another table requires first). |
| 5 triggers | any enabled trigger on these tables: read `definition_first_4000`. A trigger may write history itself, so the writer would duplicate it. |
| 6 sequences/identity | an identity column or sequence on `seq` or `histId` means MAX+1 must be replaced. |
| 7 observed numbering | `histId`: is it unique across the table (`row_count = distinct_histId`) or restarting per request? `seq`: duplicate pairs must be 0; `min_seq` 0 or 1? |

## What resolves W3

W3 can be marked confirmed when all of these are answered from the output:

1. Section 2 has no problem rows for `tblRequestMilestones` and `tblHistory` (names, types, lengths, nullability, required columns).
2. `tblHistory.histId` and `tblRequestMilestones.seq` are plain integer columns (section 6 shows no identity/sequence), and section 7 shows the
   numbering the writer produces (global MAX+1 for `histId`, MAX+1 per request for `seq`) is how real rows are numbered and cannot collide with a key (section 4a).
3. Section 5 shows no trigger that inserts into or rejects writes to these tables, or the trigger has been read and the writer adjusted.
4. `noteType = 'Workbench'` and `role = NULL` are acceptable (no check constraint or foreign key in 4b/4c rejects them; real `noteType` values noted).
5. Section 2 for `tblObstacles` and `tblUserMRV` shows an `intSysId` column (the delete relies on it; `tblUserMRV` may key on `usrName` instead).
6. The writer's login has INSERT/UPDATE/DELETE where intended (section 1) and nothing it needs is denied.

Send the output file (it holds table and column names only, no row data except the counts in section 7) back so the
writer and json can be corrected; then update section 8 of `assumptions.md`.
