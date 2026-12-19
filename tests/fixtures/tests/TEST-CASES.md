# Test catalog for the EWCR Developer Workbench

The coding agent must implement every case below (or record in the hand-off report why one does not apply). All data comes from this package
(`expected/`, `json/`, `sql/`, `git/`, `scenarios/`); "today" is always **2026-12-18 08:00 local** injected through `TimeProvider`; the current user is
`AETH\N900001` "Test Developer". IDs are stable: new cases get new numbers, never reuse one.

Columns: **ID**, **Area**, **Type** (U unit, I integration, A architecture, C component/bUnit, B browser/Playwright, X extra), **Steps**, **Data**, **Expected**.
`golden:` = file under `expected/` (path inside the file after `->`). `M` after a browser ID = run for the matrix theme (light, dark) x width (1520, 1280, 390) = 6 runs.

---

## 1. Unit tests (U)

### 1.1 EWCR matching

| ID | Area | Type | Steps | Data | Expected |
|---|---|---|---|---|---|
| U-001 | EWCR matching, subject | U | Run the subject matcher on every case (parametrised, one test row per case) | golden: ewcr-matching-cases.json -> cases where kind = subject (26 cases: dash, colon, space-colon, lower case no space, no space, many spaces, dash before number, hash, tab, two EWCRs in one subject, merge subject, parentheses, duplicates, 6 digits, 4 digits, glued letters/digits, empty) | Returned numbers equal `expected` (as a set, ascending); see `subjectRegex` in the file |
| U-002 | EWCR matching, branch | U | Run the branch matcher on every case | golden: ewcr-matching-cases.json -> cases where kind = branch (7 cases) | Equal `expected`; `origin/` prefix ignored; `feature/EWCR/90005-x` does not match |
| U-003 | EWCR matching | U | Subject `EWCR 90009, 90010 - bare second number` | same file | Only 90009 (documented decision: a bare second number is not matched) |
| U-004 | EWCR matching | U | Subject `EWCR 90001EWCR 90002` | same file | Only 90001 |
| U-005 | EWCR matching | U | Null and whitespace-only subject | none | Empty result, no exception |
| U-006 | EWCR matching, merge commits | U | Match the subject `Merge origin/master into EWCR 90004 rework` | git: commit ref `m-origin-2` | 90004 is returned and the commit is flagged `IsMerge` (merge commits are evidence of ancestry, not work commits) |

### 1.2 Status, role and display mapping

| ID | Area | Type | Steps | Data | Expected |
|---|---|---|---|---|---|
| U-010 | Status order | U | Order the 8 statuses by `orderBy` | golden: status-role-mapping.json -> statuses | Order 10..80 as listed; "Programming Complete, Ready To Deploy" (contains a comma) is one status |
| U-011 | Status order per system | U | Order statuses of system `Other` | golden: by-status.json -> perSystem.Other | Only 5 statuses, orderBy 1..5; missing statuses are not an error |
| U-012 | Unknown status | U | Map the status `Waiting For Mars` | none | displayGroup `unknown`, sorts last, text unchanged |
| U-013 | Current role by status | U | For each status give the role that holds the current role | golden: status-role-mapping.json -> statuses[].currentRole | Matches; Implemented -> none |
| U-014 | Role short names | U | Map the 5 ACRS role strings | golden: status-role-mapping.json -> roles | `Contributor - Programming Contributor` -> `Contributor`, others as listed; unknown role is shown unchanged |
| U-015 | currentRole fallback | U | Request 90018 (status Pending Coding Estimate, only a Lead assigned) | json/acrs tblRequestAssignments | The Lead holds the current role |
| U-016 | assignedTo | U | Request 90045 (no assignment) | json/acrs | `assignedTo` NULL, no exception, shown as "Unassigned" |

### 1.3 Identity mapping

| ID | Area | Type | Steps | Data | Expected |
|---|---|---|---|---|---|
| U-020 | Login lookup | U | Resolve the 6 lookup inputs | golden: identity-mapping.json -> loginLookups | usrId and usrName as listed (exact, lower case, without domain, lower-case stored login, ERNIE-only user, unknown) |
| U-021 | Duplicate display name | U | Resolve `AETH\N900005` and `AETH\N900006` | golden: identity-mapping.json -> ambiguousName | Both resolve by login, `UsrNameAmbiguous = true`; the assignments lookup by name is flagged ambiguous, never silently merged |
| U-022 | ACRS user without ERNIE profile | U | Resolve `AETH\N900011` (Olivia Brandt) | identity-mapping.json -> people | ACRS Found, ERNIE NotFound, profile card shows "no ERNIE profile", no exception |
| U-023 | ERNIE user without ACRS row | U | Resolve `AETH\N900012` (Marcus Webb) | same | ACRS NotFound, ERNIE Found |
| U-024 | Disabled user | U | Resolve `AETH\N900010` (Wei Zhang) | same | ACRS active = false and ERNIE DisabledUser = true; both flags surface as a "disabled" badge |
| U-025 | ERNIE profile PII | U | Map the profile of another user | json/ernie tblUserNew | Email, Phone, AetnaID, Notes are NOT in the DTO for other users; present only for the signed-in user |
| U-026 | Special characters in names | U | Map José Muñoz, Sean O'Brien, Anne-Marie Dupont | json/acrs tblUsers | Names round-trip unchanged (no mojibake, no escaping of the apostrophe in the DTO) |

### 1.4 rptDef parser

| ID | Area | Type | Steps | Data | Expected |
|---|---|---|---|---|---|
| U-030 | Parser, all segment kinds | U | Parse every case (parametrised) | golden: rptdef-parser-cases.json -> cases (20 cases) | criteria, columns (ordered by position), sort (ordered by priority) and unknownSegments equal `expected` |
| U-031 | Unknown segment kept | U | Parse `FS|REQID|0|60:XX|FOO|bar|0` | same file | The unknown segment is returned in `UnknownSegments` with reason `UNKNOWN_SEGMENT_TYPE`; the report info says "1 part of this ACRS report is not supported yet" |
| U-032 | Empty definition | U | Parse empty and whitespace strings | same file | `Empty = true`, no exception |
| U-033 | Malformed segments | U | Too few / too many parts, non-numeric numbers, bad direction | same file | `MALFORMED_SEGMENT`, other segments still parsed |
| U-034 | Missing field | U | Parse report 9013 (FS references `OLDFIELD`) and resolve against the catalog | golden: saved-reports.json -> rptId 9013 | Column dropped, unsupported part `FIELD_NOT_IN_CATALOG`, remaining columns keep their order |
| U-035 | Plain-words rendering | U | Render the definition of 9007 | golden: saved-reports.json -> 9007.wordsCriteria / wordsSort | Every fragment appears in the text ("System = ERNIE Web", "State = Open", "Target Date from 12/08/2026", "Programmer (ascending)") |
| U-036 | Values with special characters | U | Parse report 9013 and 9014 criteria | same | Apostrophe and accented values are preserved exactly |

### 1.5 Expression validator (allow-list)

| ID | Area | Type | Steps | Data | Expected |
|---|---|---|---|---|---|
| U-040 | Valid catalog fields | U | Validate the 50 valid `sqlFldName` values | golden: validator-verdicts.json -> catalogFields where valid | All accepted (plain columns, ISNULL, IIF, CASE, DATEDIFF, CONVERT, arithmetic) |
| U-041 | Invalid catalog fields | U | Validate BADCHAIN, BADSUBQ, BADXP | same | Rejected with the `primaryReason` listed: MULTIPLE_STATEMENTS, SUBQUERY, FUNCTION_NOT_ALLOWED; a log entry is written (no exception escapes) |
| U-042 | Extra expressions | U | Validate every `cases` entry (40 expressions) | same file -> cases | `expectedValid` honoured; for rejected ones the first violation equals `primaryReason` |
| U-043 | Unknown column | U | `r.[doesNotExist]`, `dt.[nope]` | same | Rejected `UNKNOWN_COLUMN` (columns checked against the documented schema) |
| U-044 | Comments and literals | U | `r.[status] -- x`, `'text -- not a comment'` | same | Comment rejected; the literal containing `--` accepted |
| U-045 | Case insensitivity | U | `iif(getdate() > R.[targetDate], 'Past', 'OK')` | none | Accepted |
| U-046 | Rejected field in a report | U | Run the validator through the report loader for 9011 and 9012 | golden: saved-reports.json | 9011: column BADCHAIN dropped + `EXPRESSION_REJECTED`, report still runs; 9012: criterion on BADXP -> `NotRunnable` |

### 1.6 SQL builder and read-only guard

| ID | Area | Type | Steps | Data | Expected |
|---|---|---|---|---|---|
| U-050 | Parameters only | U | Build the SQL for reports 9007, 9013, 9014 (values with apostrophes, accents) | saved reports | Criteria values never appear in the SQL text; one parameter per criterion with the exact value; no string concatenation of values |
| U-051 | Field names from the catalog only | U | Build SQL for a definition whose criterion field is `REQSTATE; DROP TABLE x` | none | Rejected before building (unknown field) |
| U-052 | Row cap | U | Build with cap 25 and with the default | none | `TOP (cap + 1)` or equivalent; the result reports `Truncated = true` when the cap was hit (see I-020) |
| U-053 | Dates | U | Criteria `TGTDATESTART` / `TGTDATEEND` | report 9008, 9018 | Date parameters (type date), compared on the date part, inclusive |
| U-054 | Sort tie-break and duplicates | U | Sort by Req # (report 9002) and by the same column twice | saved reports | `ORDER BY` has each expression once; Req # ascending is the final tie-break unless the user already sorts on it |
| U-055 | Clock injection | U | Build SQL containing GETDATE() | fields PASTDUE, DAYSTOTGT, AGEDAYS | The clock is injected (parameter or literal from `TimeProvider`), not the machine time |
| U-056 | M and A layouts | U | Build SQL for 9001 and 9002 | saved reports | Rows restricted to the owner's assignments; M adds `dateImplemented IS NULL`; duplicates collapsed |
| U-057 | Read-only guard, accepted | U | Run every case with `expected = allow` | golden: read-only-guard-cases.json -> cases | Accepted |
| U-058 | Read-only guard, refused | U | Run every case with `expected = refuse` (INSERT, UPDATE, DELETE, MERGE, EXEC, xp_, sp_, SELECT INTO, stacked statements, comments, OPENROWSET, DECLARE, SET, BEGIN, WAITFOR, empty) | same file (26 refuse cases) | Refused before any connection is opened; the error names a category, never echoes the full statement into logs |
| U-059 | Guard on generated SQL | U | Pass every report SQL built in U-050..U-056 through the guard | saved reports | All accepted |

### 1.7 Reconciliation rules (table driven)

One parametrised test per scenario row of `golden: reconciliation.json -> scenarios` (20 rows). The input is `observations`, the expected output `expectedFindings` (code, severity, confidence, sources) compared as a set.

| ID | Area | Type | Steps | Data | Expected |
|---|---|---|---|---|---|
| U-060 | MERGED_ACRS_ACTIVE | U | Scenario S01, S09 | EWCR 90001, 90009 | Finding present; nothing else |
| U-061 | PEER_REVIEW_PENDING | U | S02, S10 | 90002, 90010 | Finding present |
| U-062 | TRACKER_BEHIND | U | S03 | 90003 | Only TRACKER_BEHIND (tracker 12-09, commit 12-11) |
| U-063 | Two rules together (mirror of real EWCR 20500) | U | S04 | 90004 | MERGED_ACRS_ACTIVE + TRACKER_BEHIND; the merge commit that mentions the EWCR counts for the newest date |
| U-064 | COMMIT_NOT_ON_MASTER | U | S05 | 90005 | Finding present |
| U-065 | MULTIPLE_EWCR_COMMIT_SETS | U | S06 | 90006 | Two sets (12-08 and 12-15); one set when the gap is 2 days or less (add a variant with generated commits) |
| U-066 | ACRS_DONE_NO_COMMIT | U | S07 | 90007 | Finding present; absent when git is Unavailable (S19) |
| U-067 | DEPLOYMENT_UNVERIFIED | U | S08 | 90008 | Finding present; absent when `dateImplemented` or the environment date is set (S03, S20) |
| U-068 | SOURCE_UNAVAILABLE | U | S11, S17, S19 | 90011, 90016, 90017 | Finding names the source; no rule that needs that source fires |
| U-069 | SOURCE_UNAUTHORIZED | U | S15 | 90014 | Finding present; NO_MATCHING_PR does not fire; ACRS+git rules still fire |
| U-070 | SOURCE_STALE | U | S16 | 90015 | MERGED_ACRS_ACTIVE with confidence `medium` + SOURCE_STALE |
| U-071 | PR rules | U | S12 | 90012 | PR_REVIEW_PENDING + CHECKS_FAILED + PEER_REVIEW_PENDING; COMMIT_NOT_ON_MASTER suppressed because an open PR exists |
| U-072 | NO_MATCHING_PR only in PR mode | U | S13 and S14 (same observations, different mode) | 90013 | S13: NO_MATCHING_PR; S14: no finding |
| U-073 | NotFound is not a finding | U | S18 | 90161 | No findings; per-source status ACRS = NotFound |
| U-074 | Clean case | U | S20 | 90019 | No findings |
| U-075 | Never auto-complete | U | Run all scenarios | all | No finding has an action that writes to a source; findings are informational |
| U-076 | Rule coverage | U | Collect the codes produced by the 20 scenarios | scenarios | Every code of the catalogue appears at least once |

### 1.8 Due / overdue / next work day

| ID | Area | Type | Steps | Data | Expected |
|---|---|---|---|---|---|
| U-080 | Next work day | U | Parametrised | golden: due-date-cases.json -> nextWorkDay (9 rows: Friday, Saturday, Sunday, Monday, Thursday 12-24, 12-31, 01-01) | Equals `nextWorkDay`; holidays ignored |
| U-081 | Buckets | U | Parametrised | same file -> buckets (11 rows) | Equals `bucket`, `isNextWorkDay`, `isTomorrow` |
| U-082 | Counts over all open requests | U | Compute the bucket counts | golden: due-counts.json -> allOpenRequests | Counts and Req # lists equal; buckets add up to `total` |
| U-083 | Counts for the current user | U | Same for the user's open requests | golden: due-counts.json -> myOpenRequests | Equal |
| U-084 | Closed requests are never overdue | U | EWCR 90047 (Closed, target 12-04, no dateImplemented) | json/acrs | Not counted in `overdue` of the open requests |
| U-085 | Tracker Today groups | U | Apply the status-pages Today rules to the tracker items | golden: dashboard-tracker.json -> today_groups | Counts and EWCR lists equal (overdue 1, due today 1, next work day 4, blocked 1, waiting 2, in progress 5, next up 1, done today 1) |
| U-086 | Clock | U | Run U-082 with `TimeProvider` at 2026-12-19 (Saturday) | none | "Next work day" is still Monday 12-21; the overdue set grows by the items due 12-18 |

### 1.9 Excel / CSV writer

| ID | Area | Type | Steps | Data | Expected |
|---|---|---|---|---|---|
| U-090 | CSV formula injection | U | Write each case as a one-cell CSV | golden: export-cases.json -> csvFormulaInjection (16 rows) | Text starting `= + - @` gets a leading `'`; typed numbers/dates/booleans are not prefixed; quoting of comma, quote, newline as listed |
| U-091 | XLSX typed cells | U | Export report 9007 to a stream and open it with ClosedXML | golden: saved-reports.json -> 9007 | Sheet `Report`; Req # is a number, Target Date a date, Affects Medical a boolean, Est Pgmr Hrs a number, NULL = empty cell |
| U-092 | XLSX header | U | Same | same | Bold, frozen first row, AutoFilter on the data range, one header per visible column in grid order, column widths set |
| U-093 | XLSX Report info sheet | U | Same | same | Sheet `Report info` with definition in words, run time (injected clock), source, row count, user |
| U-094 | Long memo | U | Export a report containing `DETAILDESC` of EWCR 90042 | json/acrs | The cell holds exactly 20000 characters |
| U-095 | Text that looks like a formula | U | Export `pgmrNotes` of EWCR 90043 | json/acrs | Cell is Text, `HasFormula = false`, content unchanged |
| U-096 | Row count and order | U | Export 9007 after a grid filter (G01) | golden: grid-cases.json | Only the filtered rows, in grid order |
| U-097 | CSV encoding | U | Export José Muñoz and an emoji note | json/acrs | UTF-8 with BOM, no mojibake; CRLF inside a quoted field preserved |

### 1.10 Other unit tests

| ID | Area | Type | Steps | Data | Expected |
|---|---|---|---|---|---|
| U-100 | Tracker reader | U | Read `json/status-pages/data.json` + `config.json` | json/status-pages | 21 items; unknown extra fields tolerated; `returnedBy` + `returnRound` mapped; item without refs handled |
| U-101 | Evidence link allow-list | U | Open `file:///C:/mock/peer-reviews/90001/HAND-CHECK.md`, `.exe`, `..\` traversal, UNC path | json/status-pages links | Only paths under a configured evidence root with an allowed extension open; others refused; never executed |
| U-102 | Time zones | U | Convert `enteredDateGMT` to local and back | tblRequestMilestones | UTC stored, local rendered; peer-queue waiting days equal the golden value for every row |
| U-103 | Peer review queue | U | Compute the queue | golden: peer-review-queue.json | 17 rows, order and `waitingDays` equal |
| U-104 | By developer | U | Compute the workload table | golden: by-developer.json | Every field equal; the two "Chris Lee" people collapse into one row with `ambiguousIdentity = true` |
| U-105 | By status | U | Compute counts | golden: by-status.json | Counts and order equal for allSystems and every system |
| U-106 | Redaction | U | Log a connection string, an e-mail, a phone number, an AetnaID, a token | json/ernie | Redacted in the log output |
| U-107 | SourceResult | U | Create Ok, Stale, Unavailable, Unauthorized, NotFound | none | Each carries `retrievedAt`; "unknown" results never convert to an empty list |

---

## 2. Integration tests (I) - LocalDB + fixtures

Preconditions: `sql/Invoke-MockDb.ps1 -Create` (fixture `LocalDbFixture`), `git/New-MockRepo.ps1 -Path <temp>` (fixture `MockRepoFixture`), GitHub stubs from `json/github/index.json`.

| ID | Area | Type | Steps | Data | Expected |
|---|---|---|---|---|---|
| I-001 | Saved reports on SQL | I | For each of the 18 rows of `tblReportDefs`: load, parse, build SQL, run | golden: saved-reports.json | Runnable reports return exactly the golden `rows` in order and the golden `columns`; 9012 and 9015 are refused with their status; 9011/9013/9014 return rows plus the golden `unsupportedParts` |
| I-002 | Cell values | I | Compare the first 5 rows of every runnable report | saved-reports.json -> firstRows | Typed values equal (dates as dates, bits as booleans, reals within 1e-6); the clock-dependent columns equal when the clock is injected |
| I-003 | My Current Work | I | Query as `AETH\N900001` | golden: my-current-work.json | 13 rows, same order, same roles and currentRole flags |
| I-004 | Associated With | I | Same | golden: associated-with.json | 17 distinct requests, order by Req # |
| I-005 | Recently Viewed | I | Same | golden: recently-viewed.json | 15 rows, newest first |
| I-006 | Request detail | I | Load request 90004 (overview, roles, dates, milestones, history, obstacles) | json/acrs | All sections filled; the status timeline has the milestones in order |
| I-007 | By-developer view | I | Run the view query | golden: by-developer.json | Equal to U-104 but computed in SQL |
| I-008 | By-status view | I | Run | golden: by-status.json | Equal |
| I-009 | Peer review queue | I | Run | golden: peer-review-queue.json | Equal incl. `waitingDays` |
| I-010 | LEFT JOIN behaviour | I | Request 90045 and the 4 other requests without `tblRequestDateTime` | json/acrs | Row returned with NULL date/hour columns |
| I-011 | Special text round trip | I | Read 90041 (script tag), 90042 (20,000 chars), 90043 (SQL text), 90044 (emoji, CRLF) | json/acrs | Strings identical to the JSON fixture; nothing executed or altered |
| I-012 | Unicode parameter | I | Criterion PROGRAMMER = `José Muñoz` and `Sean O'Brien` | 9013, 9014 | Parameter type nvarchar; rows equal golden |
| I-013 | ERNIE profile | I | Read `tblUserNew` for N900001 and N900011 | json/ernie | Mapped; NotFound for N900011 |
| I-014 | Read-only guard on the connection | I | Try `INSERT`/`UPDATE`/`DELETE`/`EXEC` through the adapter | none | Refused by the app's guard; additionally the transaction is rolled back and the row counts of `EwcrMockAcrs` are unchanged afterwards (LocalDB has no read-only login) |
| I-015 | No `SaveChanges` | I | Call `SaveChanges` on the read contexts | none | Throws by design |
| I-020 | Row cap | I | Run 9007 with cap 25 | golden: grid-cases.json -> rowCap | First 25 Req # equal, `Truncated = true` |
| I-021 | Command timeout | I | Run a query with a 1 second timeout against a deliberately slow statement (`WAITFOR` is refused by the guard, so use a cross join over `tblHistory` x `tblHistory` x `tblHistory`) | tblHistory | Cancelled within about 1 s; result `Unavailable` (timeout), no hung connection |
| I-022 | Cancellation | I | Cancel a running query | same | `OperationCanceledException` is converted to a cancelled result, connection returned to the pool |
| I-023 | Source down | I | Point the ACRS connection string at a stopped database (`-Drop` first) | none | `SourceResult.Unavailable`, partial results for other sources, correlation id logged |
| I-030 | Git adapter, matching | I | Create the mock repo, run `FindCommitsByEwcr` for every EWCR in `byEwcr` | git/expected-commits.json | Commit refs/SHAs, dates and subjects equal |
| I-031 | Git adapter, ancestry | I | `IsOnMaster` for every commit | same -> commits[].onMaster | Equal; 16 of 18 commits on master, the two branch-only commits are not |
| I-032 | Git adapter, branches | I | `BranchesContaining` | same -> commits[].branches | Equal (local and `origin/` names, `origin` and `origin/HEAD` ignored) |
| I-033 | Git adapter, merges | I | Find merge commits | same -> isMerge | 2 merges, parents equal |
| I-034 | Git adapter, submodule | I | Submodule pointer change of commit `c-90011-a` | same -> submoduleChange | path `Mock.ERNIE_V4`, old `1111...`, new `2222...` |
| I-035 | Git adapter, commit sets | I | Group commits of 90006 and 90004 | same -> byEwcr[].commitSetsOnWorkCommits | 90006 two sets, 90004 one set |
| I-036 | Git adapter, allow-list | I | Try `git push`, `git fetch`, `git checkout`, `git gc`, a string with `;` | none | Refused; only the documented read-only commands run; arguments are never built from untrusted text without validation |
| I-037 | Git adapter, no side effects | I | Compare `git status` and `.git` timestamps before/after the whole suite | temp repo | Unchanged |
| I-038 | Git adapter, missing repo | I | Configure a path that is not a repository | none | `SourceResult.Unavailable` with a readable reason |
| I-040 | GitHub adapter, PR lookup | I | Stub `pulls-by-head-90012` | json/github/exchanges | PR 41 open, head `EWCR/90012-MockForm-review` |
| I-041 | GitHub adapter, empty list | I | Stub `pulls-by-head-90013-empty` | same | Ok with zero PRs (not an error) |
| I-042 | GitHub adapter, pagination | I | Stubs `pulls-list-page1..4-last` | same | Follows `Link rel="next"` until it disappears: 12 PRs, no duplicates, stops at page 4 |
| I-043 | GitHub adapter, reviews | I | Stubs `reviews-pr41-changes-requested`, `reviews-pr40-approved`, `reviews-pr39-empty` | same | Latest decisive state per reviewer: CHANGES_REQUESTED / APPROVED / none |
| I-044 | GitHub adapter, checks | I | Stubs `check-runs-failed`, `check-runs-none` | same | One failure / no checks section |
| I-045 | GitHub adapter, rate limit | I | Stub `rate-limit-403` | same | `Unavailable` (rate limited) with reset time from `X-RateLimit-Reset`; no retry storm |
| I-046 | GitHub adapter, 401 | I | Stub `unauthorized-401` | same | `Unauthorized` |
| I-047 | GitHub adapter, SSO 403 | I | Stub `forbidden-sso-403` | same | `Unauthorized` (not NotFound, not rate limited) |
| I-048 | GitHub adapter, 404 | I | Stub `not-found-404` | same | `Unauthorized/Unknown`, never "no pull requests" |
| I-049 | GitHub adapter, 502 and ETag | I | Stubs `server-error-502` and `pulls-not-modified` | same | 502 retried with jitter then `Unavailable`; 304 returns the cached body |
| I-050 | Tracker adapter | I | Read the status-pages folder | json/status-pages | Items equal; file not modified (hash before/after) |
| I-051 | Reconciliation end to end | I | Run `ReconcileEwcr` for each scenario through fake ACRS (LocalDB), the mock repo, the GitHub stubs and the tracker file | golden: reconciliation.json | Same findings as U-060..U-076 |
| I-052 | Cache | I | Run the same query twice, then advance the clock past the TTL | none | Second call served from cache; after the TTL the source is called again; a cached result served while the source is down is marked `Stale` |

---

## 3. Architecture tests (A)

| ID | Area | Type | Steps | Expected |
|---|---|---|---|---|
| A-001 | UI -> Contracts only | A | Assembly references of `Ewcr.UI` | No reference to Infrastructure, Features internals, EF Core, SqlClient, HttpClient types |
| A-002 | Features isolation | A | Namespaces of `Ewcr.Features` | A slice does not reference another slice's internals; no MAUI, EF entity, HttpClient or SqlClient types |
| A-003 | SqlClient only in Infrastructure | A | Search all assemblies for `SqlConnection`/`SqlCommand` | Only `Ewcr.Infrastructure` (and test projects) |
| A-004 | No write APIs | A | Search for `ExecuteNonQuery`, `ExecuteUpdate`, `ExecuteDelete`, `SaveChanges`, `INSERT`, `UPDATE`, `DELETE` string literals outside tests | None (the read contexts override `SaveChanges` to throw) |
| A-005 | No migrations | A | Search for `Migration` classes / `EnsureCreated` | None |
| A-006 | No generic repository, no mediator | A | Search for `IRepository<>`, `MediatR` | None |
| A-007 | Host composition | A | Hosts (Workbench, DevHost, Api, Cli) are the only projects that register DI | Features/UI/Infrastructure do not reference a host |
| A-008 | File size and types | A | Count lines per file and public types per file | Files under 300 lines, one public type per file |
| A-009 | Untrusted text | A | Search the UI project for `MarkupString` and `@((MarkupString)` | None applied to source content (commit text, notes, descriptions) |
| A-010 | Secrets | A | Scan source and fixtures for connection strings, tokens, real server names | None (the repo must stay private; fixtures are invented) |

---

## 4. Component tests (C) - bUnit

All components are rendered with fake `IWorkbenchBackend` data from `json/`.

| ID | Area | Type | Steps | Data | Expected |
|---|---|---|---|---|---|
| C-001 | Report builder, field list | C | Render with the catalog; type `hrs` in the search box | golden: report-catalog.json | Only fields whose name or display name contains `hrs`; fields grouped by `rptGrp` with group names; invalid fields (BADCHAIN, BADSUBQ, BADXP) are not offered |
| C-002 | Report builder, criteria by type | C | Add a criterion for a text, date, number and yes/no field | catalog | Operators per type: text equals/contains/in list; date from/to/relative; number range; yes/no |
| C-003 | Report builder, run | C | Choose fields, one criterion, one sort, click Run | catalog | The backend is called with a definition equal to the expected rptDef segments |
| C-004 | Report builder, save locally | C | Click Save | none | Local JSON written under the (fake) app-data folder; nothing sent to the backend as a write |
| C-005 | Filter menu, text | C | Open the filter of `STATUS`, type `peer`, apply | grid-cases G01 | Rows equal `expectedReqIds` |
| C-006 | Filter menu, date range | C | Open the filter of `TGTDATE`, from 2026-12-21 to 2026-12-25 | G03 | Equal; empty dates never match |
| C-007 | Filter menu, number range | C | `ESTPGMRHRS` 4 to 16 | G04 | Equal; 0 is a value, NULL is not |
| C-008 | Filter menu, yes/no | C | `AFFMED` yes, then no | G05, G06 | Equal |
| C-009 | Quick search | C | Type `review` | G07 | Equal (text columns only) |
| C-010 | Combined filters | C | Status contains Progress + Affects Medical yes | G08 | Equal (AND) |
| C-011 | Grouping header | C | Group by `PROGRAMMER` | G09 | Groups, counts and order equal; empty value group is "(blank)"; group header shows count |
| C-012 | Multi sort | C | Sort PRIORITY then TGTDATE descending | G10 | Order equal |
| C-013 | Column chooser | C | Hide, show, reorder two columns, reset | report 9007 | Visible columns and order follow the choices; reset restores the ACRS widths and order |
| C-014 | Totals row | C | Render report 9007 | G11 | Totals of the numeric columns equal |
| C-015 | Loading state | C | Backend delays | none | Skeleton rows with `data-testid="loading-skeleton"`, no empty message |
| C-016 | Empty state | C | Report with zero rows (filter that matches nothing) | none | Friendly empty message with the active filters and a "clear filters" button |
| C-017 | Error state | C | Backend throws | none | Error message with retry button; correlation id shown |
| C-018 | Unavailable state | C | Backend returns `SourceResult.Unavailable` for ACRS | none | Banner "ACRS is unavailable", the rest of the page renders, no stack trace |
| C-019 | Stale state | C | Backend returns `Stale` | none | "Stale" badge with the age of the data |
| C-020 | Not runnable / unsupported | C | Open reports 9012, 9015 and 9014 | saved-reports.json | 9012 and 9015: explanation instead of a grid; 9014: grid plus "1 part of this ACRS report is not supported yet" with the segment text |
| C-021 | Malicious text | C | Render EWCR 90041 (script tag) and 90044 (HTML, emoji) in the grid and detail | json/acrs | Text appears literally (encoded); no element is created from the markup |
| C-022 | Long text | C | Render the 20,000 character memo | 90042 | Truncated in the grid with a tooltip carrying the full text; full text in the detail tab |
| C-023 | Ambiguous developer | C | By-developer view | by-developer.json | "Chris Lee" row shows the ambiguity badge and a tooltip explaining it |
| C-024 | Dashboard tiles | C | Render the Today view | dashboard-tracker.json | Tiles show the golden counts; zero counts are disabled |
| C-025 | Findings list | C | Render findings of S04 | reconciliation.json | Two findings with severity icon, explanation, source chips and evidence timestamps |

---

## 5. Browser tests (B) - Playwright on `Ewcr.DevHost --sources=fake`

Start: `dotnet run --project src/Ewcr.DevHost -- --sources=fake --fixtures tests/fixtures`. Matrix `M` = theme (light, dark) x width (1520, 1280, 390). Take a screenshot per run into `artifacts/<id>/<theme>-<width>.png`. Every interactive element needs a `data-testid` (catalog in section 6).

| ID | Area | Type | Steps | Data | Expected |
|---|---|---|---|---|---|
| B-001 M | Shell | B | Open `/` | none | Shell renders, no console errors, no horizontal scroll at 390; theme matches the matrix; source status panel visible |
| B-002 M | Dashboard Today counts | B | Open Dashboard, view Today | golden: dashboard-tracker.json -> today_groups | Each tile count equals `count`; clicking a tile shows the listed EWCRs |
| B-003 M | Dashboard All items counts | B | Switch to All items | same -> allItems | State tiles equal `byStatus`; tab "Everything" shows 21 items |
| B-004 | Dashboard filters | B | Filter by app and by work type, search `90012` | tracker | Matching cards only; counts update |
| B-005 M | Open a saved ACRS report | B | Reports > Saved > run 9007 | golden: saved-reports.json -> 9007 | 74 rows, 21 columns in the golden order, first column widths from the definition |
| B-006 | Row order | B | Read the Req # column | same | Equals `rows` in order |
| B-007 | Column values | B | Check the first 5 rows | firstRows | Cell text equals the formatted golden values |
| B-008 M | Text filter | B | Filter Status contains `peer` | grid-cases G01 | Visible Req # equal |
| B-009 | Text filter, other column | B | Description contains `frmMockForm01` | G02 | Equal |
| B-010 M | Date range filter | B | Target Date 2026-12-21 to 2026-12-25 | G03 | Equal |
| B-011 | Number range filter | B | Est Pgmr Hrs 4 to 16 | G04 | Equal |
| B-012 | Yes/no filter | B | Affects Medical yes, then no | G05, G06 | Equal |
| B-013 | Quick search | B | Type `review` | G07 | Equal |
| B-014 | Combined filters | B | Status contains Progress + Affects Medical yes | G08 | Equal; "clear filters" restores 74 rows |
| B-015 | Multi-sort | B | Sort Priority, then Target Date descending (shift-click) | G10 | Order equal |
| B-016 M | Group by developer | B | Group by Programmer | G09 | Groups and counts equal; expanding a group shows its rows |
| B-017 | Column chooser | B | Hide Description, move Status first, resize Programmer, reload the page | 9007 | Layout persists after reload; "reset" restores the defaults |
| B-018 | Saved view round trip | B | Apply filter + grouping + column layout, save view "Mine", reload, select "Mine" | 9007 | The same state is restored; views are per user and local |
| B-019 M | Excel export | B | Click Export Excel, intercept the download, open with ClosedXML | 9007 | File name ends `.xlsx`; sheets `Report` and `Report info`; headers, typed cells, AutoFilter, frozen header; row count = 74 (or the filtered count after B-008); a plain "exported successfully" message; no "view the workbook now?" prompt |
| B-020 | CSV export | B | Click Export CSV | 9007 | Download opens; UTF-8; formula protection (see U-090) |
| B-021 | Row cap notice | B | Configure cap 25, run 9007 | grid-cases rowCap | 25 rows, visible "result truncated" notice stating the cap |
| B-022 | Report with unsupported part | B | Run 9014 | saved-reports 9014 | Grid with 6 rows plus the notice about the unsupported segment |
| B-023 | Not runnable report | B | Open 9012 and 9015 | saved-reports | Explanation, no grid, no network request to run it |
| B-024 | Report with removed field | B | Run 9013 | saved-reports 9013 | 3 columns (OLDFIELD dropped) and the notice |
| B-025 | Report with rejected expression | B | Run 9011 | saved-reports 9011 | 3 columns (BADCHAIN dropped) and the notice |
| B-026 M | EWCR detail tabs | B | Click Req # 90004 in the grid; visit every tab | json/acrs + scenario S04 | Overview, ACRS (roles, dates, milestones, history), Local work (tracker item + evidence links), Commits (2 commits, merge flagged, on master), Findings (MERGED_ACRS_ACTIVE, TRACKER_BEHIND); empty tabs hidden |
| B-027 | EWCR detail, PR tab | B | Open 90012 | scenario S12 | Pull requests tab visible with PR 41, CHANGES_REQUESTED, failing check |
| B-028 | EWCR not in ACRS | B | Open 90161 | scenario S18 | Page renders from the tracker; ACRS source shows "not found"; no findings |
| B-029 | Malicious text rendering | B | Open 90041 and 90044; listen for dialogs | json/acrs | No `alert` dialog fired; the script tag and the `<img onerror>` text are visible as text; emoji and CRLF shown correctly |
| B-030 | Long memo | B | Open 90042 | json/acrs | Grid cell truncated with tooltip; detail tab shows all 20,000 characters (scrollable, no layout break) |
| B-031 | By-developer view | B | Reports > Views > By developer | by-developer.json | Rows and numbers equal; Chris Lee row badge; expand a developer to see his requests |
| B-032 | Peer review queue | B | Reports > Views > Peer review queue | peer-review-queue.json | 17 rows ordered by waiting days; 90145 first with 15 days |
| B-033 | By status / environment | B | Open the view | by-status.json | Counts and order equal |
| B-034 | My Current Work | B | Open My Current Work | my-current-work.json | 13 requests in the golden order; current role first |
| B-035 | Recently viewed and associated | B | Open both | recently-viewed.json, associated-with.json | Equal |
| B-036 M | Fullscreen toggle | B | Press F11 (the DevHost emulates the Windows presenter with the browser Fullscreen API), then Esc | none | Layout fits the viewport, a visible exit button exists in fullscreen, Esc leaves fullscreen, no clipped content at 390 |
| B-037 | Refresh button | B | Click the page refresh button | none | Data reloaded (request counter +1), `last-refresh` text changes, filters kept |
| B-038 | Keyboard navigation | B | Tab through the dashboard and the grid; arrow keys between tabs; Enter on a row | none | Logical focus order, visible focus ring, row opens with Enter, tab list supports arrow keys |
| B-039 M | Accessibility scan | B | Run axe-core on dashboard, report grid, EWCR detail, builder | none | 0 serious or critical violations, contrast at least 4.5:1 in both themes |
| B-040 | Source unavailable banner | B | Switch the fake ACRS to "down" (`/__fake/acrs?state=down`), reload | scenario S11 | Banner "ACRS unavailable", tracker and git data still shown, diagnostics panel shows the source as unavailable with a correlation id |
| B-041 | Source stale badge | B | Switch fake git to "stale" | scenario S16 | Stale badge with age; finding SOURCE_STALE |
| B-042 | Source unauthorized | B | Switch fake GitHub to 401 | scenario S15 | "Not allowed" badge; no "no pull requests" text |
| B-043 | Report builder | B | Build a report: search a field, add 3 fields, criterion System = ERNIE V4, sort, run | catalog | Rows equal report 9016's criteria subset; save locally and reload |
| B-044 | Report export/import of a local report | B | Export the definition to a file, import it again | none | Identical definition, no write to ACRS |
| B-045 | Theme persistence | B | Switch Light/Dark/System, reload | none | Choice persisted; System follows `prefers-color-scheme` |
| B-046 | Theme switch no flash | B | Load with the dark scheme | none | First paint is already dark (no white flash), no layout shift |
| B-047 | Diagnostics | B | Open Diagnostics, copy the bundle | none | Source table, app version, correlation id of the last operation; the bundle contains no connection string, token, e-mail, phone |
| B-048 | Mobile layout | B | 390 px: dashboard cards instead of the grid below 900 px | none | Cards with the same data; touch targets at least 44 px |
| B-049 | Evidence link | B | Click an evidence link whose root is configured | tracker | The OS launcher is asked to open the file; a link outside the root is shown disabled |
| B-050 | Search | B | Search `90012`, a developer name, a commit SHA from `git/expected-commits.json`, a branch name | tracker + git + ACRS | Results are attributed to their source and paged |

---

## 6. `data-testid` catalog (required ids)

Names use `{...}` for a variable part. Every id must be unique on its page.

| Page | Required `data-testid` |
|---|---|
| Shell | `app-shell`, `nav-dashboard`, `nav-reports`, `nav-ewcr-search`, `nav-diagnostics`, `theme-toggle`, `theme-option-light`, `theme-option-dark`, `theme-option-system`, `fullscreen-toggle`, `fullscreen-exit`, `refresh-button`, `last-refresh`, `source-status-acrs`, `source-status-ernie`, `source-status-git`, `source-status-github`, `source-status-tracker`, `source-banner-{source}`, `unavailable-badge-{source}`, `stale-badge-{source}`, `unauthorized-badge-{source}` |
| Dashboard | `dashboard-view-today`, `dashboard-view-all`, `tile-{key}` and `tile-count-{key}` for key in overdue, dueToday, dueNextWorkDay, blocked, waiting, inProgress, nextUp, doneToday; `state-tile-{status}`, `dashboard-tab-{key}`, `item-card-{ewcr}`, `discrepancy-summary`, `discrepancy-count-{CODE}`, `filter-app`, `filter-kind`, `filter-search`, `filter-clear` |
| Reports home | `reports-page`, `reports-tab-saved`, `reports-tab-build`, `reports-tab-views`, `saved-report-row-{rptId}`, `saved-report-run-{rptId}`, `saved-report-words`, `saved-report-org-{org}`, `report-unsupported-banner`, `report-unsupported-item-{n}`, `report-not-runnable`, `report-title`, `report-info-button` |
| Grid | `report-grid`, `grid-row-{reqId}`, `grid-cell-{reqId}-{FLD}`, `grid-header-{FLD}`, `grid-filter-open-{FLD}`, `grid-filter-text`, `grid-filter-date-from`, `grid-filter-date-to`, `grid-filter-number-min`, `grid-filter-number-max`, `grid-filter-yes`, `grid-filter-no`, `grid-filter-apply`, `grid-filter-clear`, `grid-clear-all-filters`, `grid-quick-search`, `grid-group-by`, `grid-group-{value}`, `grid-group-count-{value}`, `grid-sort-{FLD}`, `column-chooser-open`, `column-chooser-item-{FLD}`, `column-chooser-reset`, `grid-row-count`, `grid-truncated-notice`, `grid-totals-row`, `grid-empty`, `loading-skeleton`, `error-state`, `retry-button`, `correlation-id` |
| Views | `view-save`, `view-name-input`, `view-select`, `view-delete`, `export-excel`, `export-csv`, `export-success-message`, `local-report-export`, `local-report-import` |
| Builder | `builder-field-search`, `builder-group-{rptGrp}`, `builder-field-{FLD}`, `builder-add-criterion`, `builder-criterion-{n}`, `builder-criterion-field-{n}`, `builder-criterion-operator-{n}`, `builder-criterion-value-{n}`, `builder-sort-add`, `builder-run`, `builder-save-local` |
| Explorer views | `view-by-developer`, `dev-row-{slug}`, `dev-expand-{slug}`, `dev-ambiguous-badge-{slug}`, `view-peer-queue`, `peer-queue-row-{reqId}`, `peer-queue-days-{reqId}`, `view-by-status`, `status-row-{slug}`, `view-aging` |
| EWCR detail | `ewcr-detail`, `ewcr-tab-overview`, `ewcr-tab-acrs`, `ewcr-tab-local`, `ewcr-tab-commits`, `ewcr-tab-prs`, `ewcr-tab-deployments`, `ewcr-tab-obstacles`, `ewcr-tab-findings`, `finding-{CODE}`, `finding-severity-{CODE}`, `commit-row-{sha7}`, `commit-merge-badge-{sha7}`, `pr-row-{number}`, `evidence-link-{n}`, `evidence-link-disabled-{n}`, `open-in-source-{source}` |
| Search | `search-input`, `search-result-{source}-{n}`, `search-pager` |
| Diagnostics | `diag-source-row-{source}`, `diag-copy-bundle`, `diag-version`, `diag-correlation-id` |

`{slug}` = lower-case name with spaces and punctuation replaced by `-`; `{FLD}` = catalog `fldName` (for example `TGTDATE`); `{value}` = the group text with the same slugging.
