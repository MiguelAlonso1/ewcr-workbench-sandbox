# Assumptions and guesses of the mock-data package

Everything here is INVENTED or GUESSED unless the row says **verified**. A guess is not a fact about ACRS or ERNIE: when the real
system disagrees, change the generator (`generator/lib/*.ps1`), regenerate, and update this file. Section references (README 3, 5, 10...) are to
`README-EWCR-Developer-Workbench-v1.1.md`.

## 1. What is verified and what is guessed (tables)

| Table | Status | Source / guess |
|---|---|---|
| `tblRequests` (177 columns) | **verified** names, types, sizes, nullability, defaults | `contracts/acrs-schema.csv` (copy of `peer-reviews/acrs/acrs-schema.csv`, read 2026-12-18). Only 64 columns are filled by the seed; all others stay NULL / their default. |
| `tblRequestDateTime` (147 columns) | **verified** | same CSV; 18 columns are filled. |
| `tblRequestAssignments` (5), `tblUsers` (16) | **verified** | same CSV. |
| `tblUserNew` (30 columns, ERNIE) | **verified** | `contracts/ernie-tbluser-columns.csv` (copy of `workbench-tbluser-columns-results.csv`). |
| `tblStatus` | GUESS | README names the table and `orderBy` (sections 3.1, 5/FR-02) and says "status order per system": `system nvarchar(25)`, `status nvarchar(50)`, `orderBy int`. |
| `tblRequestMilestones` | GUESS | README: "status/environment changes with date and user", columns `enteredDateGMT`, `enteredBy` named in the task: `intSysId`, `seq`, `status`, `environment`, `enteredDateGMT`, `enteredBy`. `seq` is invented. **PENDING:** the Workbench writer inserts these columns; check them against the real schema (see section 8). |
| `tblHistory` | GUESS (partly named) | README names `noteType`, `dateEnteredGMT`, `enteredBy`, `role`, `note`; `histId` and the sizes are invented. **PENDING:** the Workbench writer inserts these columns; check them against the real schema (see section 8). |
| `tblObstacles` | GUESS (minimal, as requested) | `obstacleId`, `intSysId`, `obstacleDesc`, `status` (Open/Resolved), `enteredDateGMT`, `enteredBy`. |
| `tblUserMRV` | GUESS (minimal, as requested) | `usrId`, `intSysId`, `lastViewedGMT`. The real table might key on `usrName` or `loginName`. |
| `tblReleases` | GUESS | Needed for alias `rl`. Columns `releaseDesc` (= `tblRequests.releaseDesc nvarchar(50)`), `releaseDate`, `codeFreezeDate`. |
| `tblReportFields` | GUESS (types) | README names `fldName nvarchar(50)`, `fldType` (S/D/I/R/B/T), `displayFldName nvarchar(50)`, `sqlFldName nvarchar(max)`, `default bit`, `memoFld bit`, `rptGrp`, `fldChk`. `fldType`/`rptGrp` as `nvarchar(1)` and `fldChk nvarchar(50)` (unknown meaning, always NULL) are guesses. The column `default` is a reserved word: always bracket it. |
| `tblReportDefs` | GUESS (types) | README names `rptId`, `rptType`, `usrId`, `org`, `rptDesc`, `lastRunGMT`, `views`, `rptDef nvarchar(max)`; sizes of `org` and `rptDesc` are guesses. |
| Primary keys / indexes | GUESS | The real keys are not verified: PK `intSysId` on `tblRequests` and `tblRequestDateTime`, `(intSysId, role, usrName)` on assignments, `usrId` on `tblUsers`, unique `(system, reqId)`. Do not rely on them. |

## 2. Report engine

| # | Assumption | Why it matters |
|---|---|---|
| R1 | Fixed FROM clause: `tblRequests r LEFT JOIN tblRequestDateTime dt ON dt.intSysId = r.intSysId LEFT JOIN tblReleases rl ON rl.releaseDesc = r.releaseDesc`. | README open question 12 (what do `rl.` and `lkTd.` join to) is unanswered. `lkTd` (training docs) is not modelled: the validator accepts the alias but no catalog field uses it. |
| R2 | `rptDef`: `FS|FIELD|position|width` uses 0-based positions; `OB|FIELD|dir|n` uses `n` as 0-based sort priority; `RC|FIELD|value|n` always has `n = 0` (meaning unknown, observed value in the README examples). | The mock uses only what the README shows. |
| R3 | Criteria semantics: text fields = case-insensitive equality; date fields use the pseudo fields `<FLD>START` (>=) and `<FLD>END` (<=) with `MM/dd/yyyy`, compared on the date part; bit fields accept `true/false/1/0/Yes/No`; numbers = equality. Only `TGTDATESTART` appears in the README, `END` and the other date fields are extrapolated. | A real definition may use other operators. |
| R4 | Several criteria are ANDed; a criterion on a field that is not in the catalog or whose expression is rejected makes the report **not runnable** (`NotRunnable`): ignoring it would silently widen the result. A rejected or unknown field used only as a COLUMN or SORT key is dropped and reported (`unsupportedParts`). | Safe default; the real ACRS behaviour is unknown. |
| R5 | An empty definition (or no column at all) is not runnable (`EmptyDefinition` / `NoRunnableColumns`). | Real ACRS may show defaults instead. |
| R6 | Values never contain `:` or `|` (the separators). | Real behaviour for such values is unknown (open question). |
| R7 | Final sort tie-break is `Req #` ascending; NULL sorts first ascending (SQL Server); text compares case-insensitively with accents as a tie-break (default SQL Server collation `SQL_Latin1_General_CP1_CI_AS`; checked by `Invoke-MockDb.ps1 -Verify`). The same expression must not appear twice in ORDER BY (SQL Server error): drop duplicates (a sort on Req # replaces the tie-break). | Golden row order. |
| R8 | M ("My Current Work layout") and A ("Associated With layout") reports contain only FS/OB segments; their rows are the owner's distinct requests: M = assignments of the owner whose request has `dateImplemented IS NULL`, ordered by current role first, target date, Req # (port of `acrs/my-current-work.sql`); A = every request the owner has an assignment on (any state), ordered by Req #. The real "Associated With" screen may differ. | `expected/my-current-work.json`, `associated-with.json`. |
| R9 | `GETDATE()` (calculated fields `PASTDUE`, `DAYSTOTGT`, `AGEDAYS`) is replaced by the injected clock (`2026-12-18T08:00:00`) in the SQL the golden files were verified with. If the app's builder keeps the real `GETDATE()`, the three columns drift every day: assert them only with an injected clock (`clockDependentColumns` in `saved-reports.json` lists them). | Reproducibility. |
| R10 | Row cap default 20,000 rows; the test configures 25 for the cap test (`grid-cases.json`). | README FR-11. |
| R11 | The expression allow-list is: aliases `r`, `dt`, `rl`, `lkTd` with a bracketed column that exists in the table; functions `ISNULL`, `IIF`, `DATEDIFF`, `GETDATE`, `CONVERT`; keywords `CASE WHEN THEN ELSE END AND OR NOT IS NULL`; date parts `day week month year hour minute`; types `varchar nvarchar int date datetime decimal real bit`; arithmetic and comparison operators; string and numeric literals. `LIKE` and `IN` are NOT allowed in this mock (the README list does not mention them). | `expected/validator-verdicts.json`. |

## 3. Data conventions invented by the generator

| # | Convention |
|---|---|
| D1 | Anchor date **2026-12-18 (Friday)**; "now" for tests = 2026-12-18 08:00 local = 13:00Z (UTC-5 assumed). Every relative date (overdue, today, tomorrow Saturday 12-19, next work day Monday 12-21, next 7 days, next month, none) is computed from it. Public holidays are ignored for "next work day". |
| D2 | `*GMT` columns hold UTC; all other ACRS dates are date-only (`00:00:00`). In JSON, `*GMT` values end with `Z`, other dates have no zone. |
| D3 | EWCR numbers are 90001-90160 (160 requests, `intSysId = 700000 + n`). **One exception: 90161** exists only in the tracker (and in a scenario) and is deliberately absent from ACRS (the "EWCR not in ACRS" case; a number inside the range cannot be missing because the range is fully used). |
| D4 | Statuses (order): Pending Coding Estimate 10, Pending Programming 20, Programming In Progress 30, Pending Programming Peer Review 40, Programming Complete Ready To Deploy 50, Pending Test 60, In UAT 70, Implemented 80. Environments: Programming for the five programming statuses, Test, UAT (plus some Stage, invented because the task asks for Stage), Prod for Implemented. System `Other` has no Pending Coding Estimate / Pending Test / In UAT and its own `orderBy` 1..5. Real order numbers are unknown. |
| D5 | `priority` (Critical/High/Medium/Low), `typeOfChange`, `reason`, `categoryOfChange`, `requestedBy`, `requestorDept` values are invented. |
| D6 | Current role by status: Pending Coding Estimate = Lead, Pending Programming / In Progress = Programmer, Pending Peer Review = Programmer Peer Reviewer, Ready To Deploy = Lead, Pending Test / In UAT = Tester, Implemented = nobody. `assignedTo` = name of the current role holder (NULL when nobody). Contributors never hold the current role. Real semantics unknown. |
| D7 | Hours are multiples of 0.25 (exact in `real`, so sums are exact). `estPgmrTime` is NULL for about 9% of requests and 0 for about 7%. 5 requests have no `tblRequestDateTime` row (LEFT JOIN test). |
| D8 | Identity: ACRS `loginName` is `AETH\N9nnnnn`, except Hannah Fischer = `aeth\n900013` (lower case). Windows login -> `tblUsers.loginName` (case-insensitive, also without the domain, like the real `LIKE '%' + login`) -> `usrName` -> assignments. ERNIE `UserName` = login without the domain (open question 3). Two people share `usrName` = "Chris Lee" (N900005, N900006): ambiguous by design. |
| D9 | A request that is `Closed` but has no `dateImplemented` (EWCR 90047, cancelled) still appears in My Current Work because the real query filters only on `dateImplemented`. Kept as a documented quirk. |
| D10 | Peer-review waiting time = whole days from the latest milestone that entered the status to 2026-12-18T13:00:00Z. |
| D11 | Display groups and short role names in `status-role-mapping.json` are mock conventions. |

## 4. Reconciliation rules

README section 10 only names the rules. The exact conditions in `scenarios/reconciliation-scenarios.md` are this package's interpretation (for example: commit sets split at gaps of more than 2 days, `DEPLOYMENT_UNVERIFIED` uses the date column of the current environment, `PEER_REVIEW_PENDING` is true when the reviewer holds the current role). The coding agent should treat them as a first proposal and change generator + docs together if the owner decides otherwise. An EWCR that is in the tracker but not in ACRS produces **no** finding (ACRS `NotFound` is a per-source status); whether it deserves its own finding code is an open question.

## 5. Git, GitHub, tracker fixtures

* Git fixture: throwaway repository from `git/New-MockRepo.ps1`; fixed names, e-mails (`@example.test`), dates (`-05:00`) so the SHAs are the same on every machine with the same git; ignores the user's git config. `Mock.ERNIE_V4` is a gitlink (mode 160000) without a real submodule behind it (documented stand-in).
* GitHub exchanges use an invented host `api.github.test` and repository `mock-org/mock-ernie-web`, in an own simple JSON format (not WireMock-native, because the WireMock.Net mapping schema could not be verified offline). Header names and status codes follow the public GitHub REST behaviour as described in the README (403 rate limit with `X-RateLimit-Remaining: 0`, 401 bad credentials, 403 SSO, 404 for invisible repositories, `Link` header pagination, ETag / 304).
* `json/status-pages/` follows the format in `status-pages/README.md` and `data.sample.json` (no real data was copied; `data.json` and `config.json` of the real tracker were not read). The `acrs` chip fields are the ones listed in README section 3.4.

## 6. Repository hygiene (README section 12)

The DDL in `sql/01-create-acrs.sql` reproduces the real ACRS column names and types, and `contracts/acrs-schema.csv` is the real schema export. Keep this package in a **private repository of the corporate organisation**, never in a public or personal one. The DATA is invented and contains no server names, no real logins and no real EWCR numbers.

## 7. Not done / limits

* The C# Playwright examples were written without compiling (no app, no NuGet restore): they compile once `Ewcr.DevHost` and the test project exist.
* No read-only SQL login exists on LocalDB: integration tests must use the app's own read-only guard.
* The two LocalDB databases are created only by `sql/Invoke-MockDb.ps1 -Create` and removed by `-Drop`.

## 8. Live ACRS writes (Workbench editing)

Decisions and open checks for `Core/SqlRequestWriter.cs`, which writes to ACRS only when the editing switch is on.

| # | Item | Status | Detail |
|---|---|---|---|
| W1 | Delete | **confirmed** by the owner (2026-12-19) | Permanent (hard) delete of the request and its child rows; no soft delete. The removed rows are first saved to `%LOCALAPPDATA%/EWCR/deleted/`. |
| W2 | New EWCR numbers | **confirmed** by the owner (2026-12-20) | `reqId` and `intSysId` are the current highest value in `tblRequests` plus one, across all systems, taken under `UPDLOCK, HOLDLOCK` inside the create transaction. |
| W3 | `tblRequestMilestones` and `tblHistory` columns | **PENDING** | The columns the writer inserts are guesses (section 1): `tblRequestMilestones (intSysId, seq, status, environment, enteredDateGMT, enteredBy)` and `tblHistory (intSysId, histId, noteType, dateEnteredGMT, enteredBy, role, note)`, including `seq`/`histId` as MAX+1 and the sizes 50/15. Someone must check them against the real ACRS schema before editing is used on live ACRS. To check, run the read-only `tools/schema/verify-acrs-write-schema.sql` (see `tools/schema/README.md`). The writer's assumptions are in `tools/schema/writer-assumptions.json`, and `WriterSchemaAssumptionTests` keeps that file in step with the code. The script has not yet been run against real ACRS. |
