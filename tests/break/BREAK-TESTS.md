# Break-test catalogue

Goal: feed the app wrong data and make sure it degrades instead of crashing. Everything here is **repeatable**:

```
dotnet build DevHost
node tests/break/run-break.mjs --port 5305 --label after --json after.json     # all 183 cases (~35 min)
node tests/break/run-break.mjs --port 5305 --label quick --quick                     # one case per group (~2 min)
node tests/break/run-break.mjs --only 'req-date-' --label dates                      # regex on case id
node tests/break/run-break.mjs --case-timeout 120 ...                                # per-case watchdog (default 180 s): a hung case is recorded as WARN "runner timeout after Ns", browser and server are restarted, the run continues
node tests/break/run-break.mjs --report before.json after.json                       # writes tests/break/RESULTS.md
```

The runner copies the built DevHost output to a temp folder, starts it under the private entry name BreakHost.dll, and for every case:
restores the pristine fixtures, applies the mutation (`mutations.mjs`), opens a fresh browser context and walks Dashboard → All items
(search, open 2 EWCRs, open the 20500 example) → Peer review → Recently viewed → Associated → Reports (view presets and saved reports)
→ Profile → Diagnostics → Dashboard (liveness). After every step it checks the server log (`fail:`/`crit:` entries = unhandled exceptions),
page errors, console errors, a visible `#blazor-error-ui`, the reconnect/disconnect UI, and whether any injected payload ran
(`window.__xss` or a dialog). Failures are screenshotted to the scratch `shots/breaker` folder. An unmodified-fixtures baseline case guards against false positives.

Verdicts: **FAIL** server exception / page error / error UI / injected script ran / console error; **WARN** a UI step could not complete (typically because the
data it needs is gone — acceptable only if the app tells the user why); **PASS** clean.

## Data-layer rules (Core/Requests.cs, RowGuard)

| Situation | Behaviour | Where it is counted |
|---|---|---|
| Source file missing, empty, not JSON, root not an array | table treated as empty, source listed in `Requests.UnavailableTables` | `Requests.Warnings` `Source unavailable · <file> · <reason>` |
| manifest.json missing / no currentUser / bad anchor time | placeholder identity (`UNKNOWN\\unknown`) and current time | Warnings |
| Row not an object, key missing/invalid (intSysId, reqId, usrId, rptId, usrId+intSysId, fldName, releaseDesc, ernie UserName) | row skipped | `N row(s) skipped` per table |
| Numeric-string keys ("700001"), integral floats | converted to int | `N value(s) had the wrong type` |
| reqId <= 0 or beyond int range | row skipped | |
| Duplicate keys (intSysId, reqId, usrId, rptId, releaseDesc, tblRequestDateTime.intSysId) | first row kept, later ones skipped | `duplicate ... (first row kept)` |
| Child rows for unknown requests | kept in the table, ignored by the queues | `N row(s) reference an unknown request` |
| Columns typed B/I/R/D by tblReportFields holding the wrong type | converted when unambiguous ("yes", "7", "1.5"), otherwise null | wrong-type count |
| Dates unparsable or outside 1900–2999 (0001-01-01, 9999-12-31 sentinels) | null | `N date(s) were invalid or out of range` |
| Loose dates ("12/25/2026") | normalised to ISO so every consumer agrees | wrong-type count |
| Text longer than 2,000 chars (20,000 for detailDesc, note, obstacleDesc, rptDef, description, Notes) | shortened with … (never splits a surrogate pair) | `N text value(s) longer than the display limit` |
| Lone surrogates / unreadable row | that row only is quarantined | skipped-rows count |
| A request that throws while its timeline/roles are built | that request is quarantined, the rest load | `N request(s) could not be built` |
| tblUserMRV row without a usable lastViewedGMT | skipped from Recently viewed | |
| SQL: a row JSON cannot carry (NaN, duplicate column, binary) | mapped to null / first value / placeholder; an unreadable row is skipped | `Data quality · <table> · N row(s) could not be read` |
| SQL: a table whose rows throw non-SQL exceptions | that table is unavailable, others still load | UnavailableSources + Warnings |
| Git subject/author/date text | single line, control chars to spaces, capped (300/120/40) | |
| GitHub JSON fields | same bounding; malformed PR entries are skipped, not fatal | |

HTML/script/SQL text is never interpreted by the data layer: it is passed through as plain text (the UI renders it through Razor, which encodes it) — the XSS cases verify this in the browser.

## Mutation cases (183)

### Whole-file failures (58)

| Case id | Mutation |
|---|---|
| file-missing-tblRequests | tblRequests: file missing |
| file-invalid-tblRequests | tblRequests: truncated / invalid JSON |
| file-missing-tblRequestAssignments | tblRequestAssignments: file missing |
| file-invalid-tblRequestAssignments | tblRequestAssignments: truncated / invalid JSON |
| file-missing-tblRequestDateTime | tblRequestDateTime: file missing |
| file-invalid-tblRequestDateTime | tblRequestDateTime: truncated / invalid JSON |
| file-missing-tblRequestMilestones | tblRequestMilestones: file missing |
| file-invalid-tblRequestMilestones | tblRequestMilestones: truncated / invalid JSON |
| file-missing-tblHistory | tblHistory: file missing |
| file-invalid-tblHistory | tblHistory: truncated / invalid JSON |
| file-missing-tblObstacles | tblObstacles: file missing |
| file-invalid-tblObstacles | tblObstacles: truncated / invalid JSON |
| file-missing-tblUsers | tblUsers: file missing |
| file-invalid-tblUsers | tblUsers: truncated / invalid JSON |
| file-missing-tblUserMRV | tblUserMRV: file missing |
| file-invalid-tblUserMRV | tblUserMRV: truncated / invalid JSON |
| file-missing-tblStatus | tblStatus: file missing |
| file-invalid-tblStatus | tblStatus: truncated / invalid JSON |
| file-missing-tblReportFields | tblReportFields: file missing |
| file-invalid-tblReportFields | tblReportFields: truncated / invalid JSON |
| file-missing-tblReportDefs | tblReportDefs: file missing |
| file-invalid-tblReportDefs | tblReportDefs: truncated / invalid JSON |
| file-missing-tblReleases | tblReleases: file missing |
| file-invalid-tblReleases | tblReleases: truncated / invalid JSON |
| file-missing-tblUserNew | tblUserNew: file missing |
| file-invalid-tblUserNew | tblUserNew: truncated / invalid JSON |
| file-missing-statusPages | statusPages: file missing |
| file-invalid-statusPages | statusPages: truncated / invalid JSON |
| file-missing-expectedCommits | expectedCommits: file missing |
| file-invalid-expectedCommits | expectedCommits: truncated / invalid JSON |
| file-missing-scenarios | scenarios: file missing |
| file-invalid-scenarios | scenarios: truncated / invalid JSON |
| file-missing-manifest | manifest: file missing |
| file-invalid-manifest | manifest: truncated / invalid JSON |
| file-empty-tblRequests | tblRequests: zero-byte file |
| file-empty-tblRequestAssignments | tblRequestAssignments: zero-byte file |
| file-empty-tblUsers | tblUsers: zero-byte file |
| file-empty-tblReportFields | tblReportFields: zero-byte file |
| file-empty-tblReportDefs | tblReportDefs: zero-byte file |
| file-empty-tblUserNew | tblUserNew: zero-byte file |
| file-empty-manifest | manifest: zero-byte file |
| file-empty-statusPages | statusPages: zero-byte file |
| file-objroot-tblRequests | tblRequests: root is an object, not an array |
| file-nullroot-tblRequests | tblRequests: root is null |
| file-objroot-tblUsers | tblUsers: root is an object, not an array |
| file-nullroot-tblUsers | tblUsers: root is null |
| file-objroot-tblUserNew | tblUserNew: root is an object, not an array |
| file-nullroot-tblUserNew | tblUserNew: root is null |
| file-objroot-tblReportFields | tblReportFields: root is an object, not an array |
| file-nullroot-tblReportFields | tblReportFields: root is null |
| file-objroot-tblRequestDateTime | tblRequestDateTime: root is an object, not an array |
| file-nullroot-tblRequestDateTime | tblRequestDateTime: root is null |
| file-binary-tblRequests | tblRequests: binary garbage |
| file-deep-tblRequests | tblRequests: 200-level nested JSON |
| file-rowsnotobjects-tblRequests | tblRequests: rows are numbers/strings/null/arrays |
| file-lonesurrogate-tblRequests | tblRequests: lone UTF-16 surrogate escape in simpleDesc |
| file-allgone | every acrs table removed |
| file-allempty-arrays | every acrs table = [] |

### Hostile / huge / Unicode text (14)

| Case id | Mutation |
|---|---|
| req-text-xss | tblRequests simpleDesc/detailDesc/system/status/programmer = xss |
| req-text-sqli | tblRequests simpleDesc/detailDesc/system/status/programmer = sqli |
| req-text-unicode | tblRequests simpleDesc/detailDesc/system/status/programmer = unicode |
| req-text-long20k | tblRequests simpleDesc/detailDesc/system/status/programmer = long20k |
| req-text-longword | tblRequests simpleDesc/detailDesc/system/status/programmer = longword |
| req-status-hostile | tblRequests status = xss / null / number (peer review match off) |
| assign-hostile | tblRequestAssignments usrName/role = xss + long |
| ms-hostile | tblRequestMilestones status/environment hostile text |
| hist-hostile | tblHistory note/enteredBy/noteType = xss, SQLi, unicode, 20k |
| obst-hostile | tblObstacles status/obstacleDesc hostile or null |
| users-hostile | tblUsers usrName/mgrName/usrEMail hostile |
| ernie-hostile | tblUserNew Email/Phone/Notes/AetnaID hostile |
| manifest-user-hostile | manifest.currentUser login/name = xss |
| rel-hostile | tblReleases releaseDesc xss / 20k |

### Nulls in every field (13)

| Case id | Mutation |
|---|---|
| req-null-simpleDesc | tblRequests.simpleDesc = null in all rows |
| req-null-status | tblRequests.status = null in all rows |
| req-null-system | tblRequests.system = null in all rows |
| req-null-programmer | tblRequests.programmer = null in all rows |
| req-null-reqState | tblRequests.reqState = null in all rows |
| req-null-environment | tblRequests.environment = null in all rows |
| req-null-detailDesc | tblRequests.detailDesc = null in all rows |
| assign-null-fields | tblRequestAssignments usrName/role/dueDate/currentRole = null |
| ms-nulls | tblRequestMilestones status/environment/enteredDateGMT = null |
| users-null | tblUsers loginName/usrName/usrEMail/usrId = null |
| mrv-null-date | tblUserMRV lastViewedGMT null |
| ernie-null | tblUserNew all fields null |
| rel-null | tblReleases releaseDesc null / dates junk |

### Wrong JSON types (15)

| Case id | Mutation |
|---|---|
| req-number-simpleDesc | tblRequests.simpleDesc = 42 (number for string/date) |
| req-number-status | tblRequests.status = 42 (number for string/date) |
| req-number-system | tblRequests.system = 42 (number for string/date) |
| req-number-programmer | tblRequests.programmer = 42 (number for string/date) |
| req-number-targetDate | tblRequests.targetDate = 42 (number for string/date) |
| req-bool-strings | tblRequests bool columns = "yes"/"no" strings, ints as strings, reals as strings |
| req-numbers-extreme | tblRequests numeric columns = -1 / 2^31 / 1e308 |
| req-numeric-as-object | tblRequests non-key columns = {} / [] |
| req-extra-props | tblRequests: 500 extra columns / duplicate property names in JSON text |
| assign-types | tblRequestAssignments currentRole = "yes", usrName = 7, role = {} |
| dt-types | tblRequestDateTime hours = "abc" / null / -9999 / 1e308 / true |
| users-types | tblUsers usrId="1", active="yes", admin=1, lastLoginGMT=junk |
| ernie-types | tblUserNew booleans = "yes", UserName = 900001 |
| manifest-user-types | manifest.currentUser fields = numbers / null |
| status-junk | tblStatus rows = numbers / nulls / hostile text |

### Invalid and edge dates (20)

| Case id | Mutation |
|---|---|
| req-date-min | tblRequests targetDate/dateImplemented/enteredDateGMT = "0001-01-01T00:00:00" |
| req-date-max | tblRequests targetDate/dateImplemented/enteredDateGMT = "9999-12-31T23:59:59" |
| req-date-junk | tblRequests targetDate/dateImplemented/enteredDateGMT = "not a date" |
| req-date-us | tblRequests targetDate/dateImplemented/enteredDateGMT = "12/25/2026 3pm" |
| req-date-tz-plus | tblRequests targetDate/dateImplemented/enteredDateGMT = "2026-12-18T08:00:00+14:00" |
| req-date-tz-minus | tblRequests targetDate/dateImplemented/enteredDateGMT = "2026-12-18T08:00:00-12:00" |
| req-date-epoch | tblRequests targetDate/dateImplemented/enteredDateGMT = "1970-01-01T00:00:00Z" |
| req-date-space | tblRequests targetDate/dateImplemented/enteredDateGMT = "   " |
| req-date-leap | tblRequests targetDate/dateImplemented/enteredDateGMT = "2026-02-30T00:00:00" |
| req-date-yearfirst | tblRequests targetDate/dateImplemented/enteredDateGMT = "99999-01-01" |
| req-dates-null | tblRequests all date columns null |
| req-dates-numbers | tblRequests all date columns epoch numbers |
| dt-dates | tblRequestDateTime dates = 0001 / 9999 / junk |
| ms-dates | tblRequestMilestones enteredDateGMT = 0001 / 9999 / junk |
| ms-review-nodate | peer-review milestones lose their date |
| hist-dates | tblHistory dateEnteredGMT = 0001 / 9999 / junk / null |
| mrv-junk | tblUserMRV dates 0001 / 9999 / junk / number |
| manifest-bad-anchor | manifest anchors = junk |
| manifest-anchor-min | manifest anchors = 0001-01-01 / 9999-12-31 |
| rd-lastrun | tblReportDefs lastRunGMT = 0001 / junk / number |

### Keys: duplicates, orphans, bad ids (22)

| Case id | Mutation |
|---|---|
| req-key-intSysId-null | tblRequests.intSysId = null (every 5th row) |
| req-key-intSysId-string | tblRequests.intSysId = numeric string "700001" |
| req-key-intSysId-float | tblRequests.intSysId = 700001.5 / 1e20 |
| req-key-intSysId-dup | tblRequests duplicate intSysId (all rows share one) |
| req-key-reqId-dup | tblRequests duplicate reqId (pairs) |
| req-key-reqId-bad | tblRequests.reqId = 0 / -5 / null / "abc" / 12345678901 |
| req-key-reqId-missing | tblRequests.reqId property removed |
| assign-orphan | tblRequestAssignments: all intSysId unknown (orphans) |
| assign-key-bad | tblRequestAssignments.intSysId null / "x" / missing |
| assign-dups | tblRequestAssignments every row duplicated x3 |
| assign-me-ambiguous | tblRequestAssignments: everything assigned to current user |
| dt-dup | tblRequestDateTime duplicate intSysId |
| hist-orphan | tblHistory orphan intSysId |
| users-dup-usrId | tblUsers duplicate usrId (all = 1) |
| users-dup-login | tblUsers: every user has current user login & name (ambiguous) |
| users-current-missing | tblUsers: current user row removed |
| mrv-orphan | tblUserMRV orphan intSysId + string usrId |
| mrv-dups | tblUserMRV every row x4 (same request viewed repeatedly) |
| ernie-dup | tblUserNew duplicate UserName rows |
| manifest-no-user | manifest.currentUser missing |
| manifest-user-unknown | manifest.currentUser = login/name not in tblUsers |
| rel-dup | tblReleases duplicate releaseDesc |

### Volume (1)

| Case id | Mutation |
|---|---|
| req-huge-row-count | tblRequests x40 rows (6,400) with unique ids |

### Report catalog, definitions, releases (32)

| Case id | Mutation |
|---|---|
| rf-sql-notallowed | tblReportFields.sqlFldName not allow-listed expressions |
| rf-types | tblReportFields.fldType = "Z" / null / "" / 5 / "II" |
| rf-null-name | tblReportFields.fldName/displayFldName null or xss |
| rf-dup | tblReportFields duplicate fldName (conflicting types) |
| rf-type-mismatch | tblReportFields types swapped vs data (REQID=B, STATUS=I, TGTDATE=R) |
| rf-default-empty | tblReportFields has no default fields / REQID removed |
| rd-def-empty | tblReportDefs.rptDef = empty |
| rd-def-null | tblReportDefs.rptDef = null |
| rd-def-number | tblReportDefs.rptDef = number |
| rd-def-garbage | tblReportDefs.rptDef = garbage |
| rd-def-nopipes | tblReportDefs.rptDef = nopipes |
| rd-def-short | tblReportDefs.rptDef = short |
| rd-def-no-width | tblReportDefs.rptDef = no-width |
| rd-def-width-abc | tblReportDefs.rptDef = width-abc |
| rd-def-width-neg | tblReportDefs.rptDef = width-neg |
| rd-def-width-huge | tblReportDefs.rptDef = width-huge |
| rd-def-pos-huge | tblReportDefs.rptDef = pos-huge |
| rd-def-unknown | tblReportDefs.rptDef = unknown |
| rd-def-colons | tblReportDefs.rptDef = colons |
| rd-def-bad-order | tblReportDefs.rptDef = bad-order |
| rd-def-unknown-field | tblReportDefs.rptDef = unknown-field |
| rd-def-dupfield | tblReportDefs.rptDef = dupfield |
| rd-def-pipes | tblReportDefs.rptDef = pipes |
| rd-def-long20k | tblReportDefs.rptDef = long20k |
| rd-def-xss | tblReportDefs.rptDef = xss |
| rd-def-unicode | tblReportDefs.rptDef = unicode |
| rd-def-filters | tblReportDefs.rptDef = filters |
| rd-def-type-unknown | tblReportDefs.rptDef = type-unknown |
| rd-types | tblReportDefs rptId/views/usrId wrong types |
| rd-dup-id | tblReportDefs duplicate rptId |
| rd-id-bad | tblReportDefs rptId null / string / missing |
| rd-owner-orphan | tblReportDefs owned by unknown users, org hostile |

### Evidence sources (tracker, git, scenarios) (8)

| Case id | Mutation |
|---|---|
| tracker-types | status-pages: items not an array / refs null / links not objects |
| tracker-items-object | status-pages: items is an object |
| tracker-hostile | status-pages: titles/notes/links = xss, javascript: urls, 20k |
| tracker-root-array | status-pages root is an array |
| commits-weird | expected-commits subjects with EWCR separators, newlines, " · ", xss, 20k |
| commits-nocommits | expected-commits.commits missing / not array |
| scen-nulls | reconciliation scenarios: observations null, rules missing, workflow numbers |
| scen-hostile | reconciliation scenarios: hostile text in observations/rules |
