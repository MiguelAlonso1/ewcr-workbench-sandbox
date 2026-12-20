# Windows handoff

Continue on `mudblazor-refactor`. This follow-up covers [3c47575](https://github.com/MiguelAlonso1/ewcr-workbench-sandbox/commit/3c47575) plus the installer, test-runner and Windows file-drop fixes in this branch. Read [review sections 5, 8 and 11](REVIEW-mudblazor-refactor.md) and [decisions W1–W3](../tests/fixtures/contracts/assumptions.md#8-live-acrs-writes-workbench-editing) before editing. The original product specification is outside the repository.

## Status for 1.1.6 (what was tested, and where)

`Desktop/Desktop.csproj` now sets `ApplicationDisplayVersion` 1.1.6, so `packaging/Build-Installer.ps1` without `-Version` builds a 1.1.6.x MSIX. That upgrades the installed 1.1.5.1, a local pilot whose registry and file-system exclusions were never pushed. 1.1.6 replaces that pilot with the LocalDB fix in [review section 13](REVIEW-mudblazor-refactor.md#13-localdb-shared-between-the-installed-app-and-the-portable-build-116); it has not yet been built or installed. 8bb61a0 (English-only resources) is kept. The Windows application manifest (`Platforms/Windows/app.manifest`, per-monitor DPI) and the WebView2 `AllowDrop` hook in `Platforms/Windows/App.xaml.cs` are unchanged.

Everything below marked **Linux** was run in a Linux container (DevHost in headless Chromium, .NET tests, SQL Server 2022 in Docker). Nothing in this round was run on Windows: the Desktop project cannot build there (MAUI workload), so items marked **Windows** are still open.

| Item | Done in this round | Verified | Still to do on Windows |
|---|---|---|---|
| File Explorer drag and drop, scaling, multiple monitors | No code change. Manifest and `AllowDrop` kept. | — | Install 1.1.6, drag 1 and 3 files from Explorer onto the attachment card at 100%, 150% and 175%, then move the window to a second monitor with a different scale and repeat. Check the files persist after reopening and stay on their own request. |
| Isolated SQL tests | `tests/SqlFixture/IsolatedSqlFixture.cs` creates `EwcrTest_Acrs_<8 hex>` and `EwcrTest_Ernie_<8 hex>`, seeds them from `tests/fixtures/sql`, and drops only those names. Opt in with `WORKBENCH_SQL_ISOLATED=1` (and `WORKBENCH_SQL_TEST=1` for `[SqlFact]` tests). See [tests/SqlChecks/README.md](../tests/SqlChecks/README.md). The user's `sandbox.json` databases are never touched. | **Linux**, SQL Server 2022 in Docker with a SQL login, run twice: 12/12 SqlChecks, 181 passed / 1 skipped in `tests/Checks`, and only the 4 system databases left after each run. | Run both commands against `(localdb)\MSSQLLocalDB` with integrated authentication (no SQL login), twice, and confirm `sys.databases` afterwards. Note: `SqlSources.IsSandbox` now also accepts a LocalDB `EwcrTest_*` database. That is still a throwaway LocalDB target, never live ACRS. |
| GitHub sign-in edge cases | Separate messages for no tools, signed out, gh only, HTTP 401, SSO 403 (`X-GitHub-SSO`), rate limit, 404 and a hung credential helper. Helpers time out after 15 s, and the whole process tree is killed. Tests: `GitHubAuthEdgeCaseTests` (fake `git`/`gh` scripts and canned HTTP). The token never appears in any message. | **Linux**, unit tests only. | Signed-out check in a disposable Windows profile, a real SSO organization, and a real hung Git Credential Manager. |
| Outlook | `OutlookClassifier` (Core) maps send outcomes: Sent, OutlookNotInstalled, NewOutlookOnly, BlockedByPolicy, OutlookNotRunningOrProfileMissing, Timeout (45 s) and Unknown. Nothing is retried automatically. "Sent" only means Outlook accepted the message. Messages never contain an address or the raw COM text. | **Linux**: `OutlookOutcomeTests`, and `Desktop/OutlookMailSender.cs` compiled on its own against Core. | Compile the whole Desktop project, then run the manual procedure in the [review guide](REVIEW-mudblazor-refactor.md#12-round-for-114-shipped-as-116) with classic Outlook, a test mailbox and approved recipients. The HRESULT mapping comes from documentation, not from observed failures. |
| W3 (live write schema) | Read-only `tools/schema/verify-acrs-write-schema.sql`, plus `writer-assumptions.json`, which `WriterSchemaAssumptionTests` keeps in step with the writer. See [tools/schema/README.md](../tools/schema/README.md). | **Linux**: the tests only. The script has **not** been run against any server. | The schema owner runs the script against ACRS and signs off the six points in the README. Live editing stays off until then. |
| Accessibility and mobile UI | Compact dialogs, quick filters for every queue column, disabled zero-count tiles, the drawer toggle in the drawer, search suggestions, an assignments `MudList`, and the drawer brand no longer an `h6`. See the [review guide](REVIEW-mudblazor-refactor.md#12-round-for-114-shipped-as-116). | **Linux**, axe-core 4.14.1: 0 of 54 failing. The run was before the version and recently-viewed changes. | Narrator or NVDA, Windows high contrast, 400% zoom. |
| Full Windows regression | — | — | Break suite with a free port, `dotnet test`, a11y suite in Edge, and the manual checks in section 11 of the review guide. |
| Installer and automatic updates on a second PC | Version raised to 1.1.6. | — | Clean second PC: standard user, install from the team share, update to the next build in the background, uninstall, and check that `%LOCALAPPDATA%\EWCR` data is kept. |
| Version, About, updates | The version is read from the MSIX identity or the build stamp, never typed in by hand. Shown in the drawer, Diagnostics and About, with Check for updates against the `.appinstaller`. | **Linux**, DevHost: tests, plus newer, same, malformed and missing feeds. | Step 1 of Start here. |
| Recently viewed | Requests opened in the Workbench are kept per user in `%LOCALAPPDATA%\EWCR\recent.json` and merged with ACRS `tblUserMRV`. | **Linux**: opened requests appear first and are still there after a restart. | Check with live ACRS that both sources show up. |
| LocalDB shared by the installed app and the portable build | The Workbench finds the instance's pipe itself with `SqlLocalDB info`/`start`, run outside the package, and connects to that pipe. Bounded retries, a cross-process start lock, one notice, and a LocalDB panel in Diagnostics. Manifest exclusions for the LocalDB folder and registry key. See [review section 13](REVIEW-mudblazor-refactor.md#13-localdb-shared-between-the-installed-app-and-the-portable-build-116). | **Linux**: 299 tests with a fake SqlLocalDB, the Desktop files compiled on their own, and a browser check of the failure flow. | Everything under [LocalDB checks for 1.1.6](#localdb-checks-for-116). |
| ACRS and ERNIE integration | No change. ACRS and Workbench URL templates are still unconfirmed, and W3 is still pending. | — | Confirm the URL templates with the system owners. |

## LocalDB checks for 1.1.6

Never delete, recreate, reset or reseed the sandbox databases, and never end SQL Server processes. Before starting:

1. Back up `%LOCALAPPDATA%\EWCR` and note the request count (159).
2. Run `sqllocaldb info MSSQLLocalDB` in a normal terminal and note the state and the pipe.
3. Build with `packaging/Build-Installer.ps1` (1.1.6, same certificate and share), then let the installed 1.1.5.1 update itself from the feed. About must show 1.1.6.x, Installed package (MSIX).

| # | Scenario | Pass when |
|---|---|---|
| 1 | LocalDB stopped (it stops itself after idle; do not stop it by force), open the installed app | Both databases load. In Process Explorer, `sqlservr.exe` has no Package Name. `sqllocaldb info` in a terminal shows Running with the same pipe as Diagnostics. |
| 2 | LocalDB already running (started from a terminal), open the installed app | Loads at once with the terminal's pipe; Attempts 1. |
| 3 | Portable build first, then the installed app | Both load; one `sqlservr.exe`. |
| 4 | Installed app first, then the portable build | Both load; one `sqlservr.exe`. |
| 5 | Start both within a second of each other | Both load. No error 575 in the Application log. |
| 6 | Leave both idle until LocalDB shuts down (about 5 minutes), then refresh | The next refresh starts it again and loads. |
| 7 | Upgrade 1.1.5.1 to 1.1.6 | 159 requests, attachments, settings, saved views and sample edits all still there. |
| 8 | Make it fail on purpose (rename the database name in Connections, do not touch LocalDB), then put it back and choose Retry | One snackbar, actionable Diagnostics, no sample data; Retry restores both databases. |

If Diagnostics reports "a stale copy of the LocalDB folder inside the package", leave it. Report the path; nothing reads it after 1.1.6.

## Windows file-drop fix in 1.1.3.1

The initial WebView2 test injected events inside Chromium, bypassing Windows hit testing. At 175% scaling, native drags missed the upload input. The WinUI host now explicitly enables WebView2 file drops. The executable manifest declares per-monitor DPI awareness so Windows and the web view agree on pointer coordinates.

An isolated Windows build accepted a native OLE file drag from a separate WinForms process at the center of the card and two files near its edge. Reopening EWCR 90012 preserved the first file. Test files were removed. The signed MSIX upgraded the pilot from 1.1.2.1 to 1.1.3.1 and the running window reported 168 DPI at 175%. Still check the installed app directly from Explorer and across monitors.

## Start here

1. **Build and install 1.1.6 on Windows.** `.\packaging\Build-Installer.ps1 -SelfSigned -ShareFolder <share>`, then upgrade the pilot from 1.1.5.1. Open **About**: it should say "Installed package (MSIX)", 1.1.6 with the build number Windows shows in `Get-AppxPackage com.ewcr.workbench`, the commit and the share's `.appinstaller`. Publish 1.1.7 to the same share and check that **Check for updates** reports it and that the next launch installs it. Repeat with the portable ZIP, which should say "Portable".
2. **Compile what Linux could not.** `Desktop/PackageVersionSource.cs` (Windows package APIs) and the whole of `Desktop/OutlookMailSender.cs` have only been checked on Linux, the Outlook sender on its own. Build Desktop and fix anything the compiler reports.
3. **Run the isolated SQL tests on LocalDB** with integrated authentication, twice (see the table below and `tests/SqlChecks/README.md`).
4. **Keep live editing gated on W3.** The schema owner runs `tools/schema/verify-acrs-write-schema.sql` against ACRS. Live writes stay off until it is signed off. See [known gaps](REVIEW-mudblazor-refactor.md#5-pending-and-known-gaps).
5. **Repeat the full break suite and a11y suite on Windows**, using a free port. Check process exit and temporary-folder removal, as well as the case verdicts. See the [test commands](REVIEW-mudblazor-refactor.md#11-test-plan-for-a-reviewing-agent).

## Changes and evidence

| Area | Verified outcome |
|---|---|
| Installer | PowerShell treated the archive variable and the Zip switch as the same name. Renaming the variable fixed the post-build failure. A second build reused the old MSIX version. The build now refreshes the manifest timestamp and checks the packaged version before publication. Signed builds passed with and without the portable ZIP. |
| Installation | Installed 1.1.0.1 locally. Registered 1.1.1.1 on a same-PC SMB share, published 1.1.2.1, launched from Start and selected **Finish Updating**. Both the Windows package and running executable showed 1.1.2.1. See [upgrade steps](INSTALL.md#verifying-an-upgrade). The pilot certificate remains trusted on the test PC. Keep the local test feed available. No signing material is included here. |
| Portable app | The ZIP had 761 entries including the executable. Automated drag events with a real file in the portable WebView2 activated the drop target. The file persisted after reopening EWCR 90012. Browse and removal also worked. Both test attachments were removed. |
| GitHub | With the GitHub CLI excluded from PATH, the signed-in Git Credential Manager test found sandbox PR 1 for EWCR 90012 and no matching PR on status-pages. This exercised authenticated reads through the helper. |
| .NET | DevHost built with zero warnings and errors. Default test run passed 178 and skipped three gated integrations. The authenticated GitHub test ran separately. |
| SQL | Fresh disposable LocalDB fixtures passed 12 comparisons and three SQL checks using temporary test harness changes for the config path and integrated authentication. Those overrides were local only. The temporary databases were removed. No production writes were tested. |
| Accessibility | Edge Chromium and axe-core 4.14.1 reported zero failures in 54 checks. Six landmark warnings affected All Items, Reports and Profile at 320 px in both themes. [Windows accessibility results](../tests/a11y/Windows-results.md) |
| Bad data | [184 distinct results](../tests/break/Windows-results.csv) include 171 passes, 13 warnings about unusable request data and zero case failures. Eight parallel runs each saved results before reporting EPERM during cleanup. The runner now waits for server exit and retries file locks. The focused rerun passed the clean baseline, produced the expected missing-table warning and exited successfully. Old temporary folders may remain. |

## Further checks before rollout

- Test a clean second PC, standard-user access to a team share, background updates without interaction, uninstall and data retention. Verify the portable ZIP after extraction on a clean machine. Use managed signing for rollout. The pilot build lacked optional debug symbols.
- Drag files from Explorer into the installed MSIX. Verify full-card targeting, multiple files, persistence, removal and isolation between requests.
- Check GitHub signed-out behavior in a disposable profile and organization SSO with an authorized account. Verify classic Outlook with a controlled mailbox and approved recipients. Confirm ACRS and Workbench URL templates.
- Investigate the mobile landmark warnings and long report cards. Check keyboard dialogs, Narrator or NVDA, high contrast and 400% zoom. Recheck sample edit recovery and recipient resolution as described in section 11.
