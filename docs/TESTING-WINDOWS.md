# Testing on Windows

How to run every test on a Windows PC without touching real data. Results and evidence are in the [review guide](REVIEW-mudblazor-refactor.md) and the [handoff](WINDOWS-HANDOFF.md).

## Rules

- Never delete, recreate, reset or reseed real databases.
- Never end SQL Server processes.
- Never use the sample-data fallback to hide a failure.
- Production ACRS and ERNIE stay untouched.
- Never click **Create local sandbox** on a real PC as a test.
- Back up `%LOCALAPPDATA%\EWCR` before an upgrade test.

## Unit tests

```powershell
dotnet test tests/Checks
```

Build DevHost in Debug in a fresh checkout before testing. `AppVersionTests.DevHostCarriesVersionFromDesktopProject` reads `DevHost\bin\Debug\net11.0\DevHost.dll`. An absent DLL bypasses this check and a stale DLL can fail it. If an existing host locks the output, leave it running and test in another worktree. A separate `-o` folder is suitable for browser checks but does not refresh this assertion.

## Data isolation

- `EWCR_DATA` (`Core/DataFolder.cs`) redirects all app data (settings, sample edits, events, attachments, `sandbox.json`) to that folder. Unset, the paths are unchanged.
- On Windows, `SpecialFolder.LocalApplicationData` ignores a changed `LOCALAPPDATA`, so use `EWCR_DATA`.
- Saved report views live in `%LOCALAPPDATA%\EwcrWorkbench\reports`, and move under `EWCR_DATA` when it is set.
- Both browser runners set `EWCR_DATA` to a temporary folder themselves.

## Playwright on a PC without it

The runners need `playwright` and use the installed Edge, so no browser download is needed.

1. Make a scratch folder and run `npm i playwright-core` there.
2. Make a folder named `playwright` (the shim) with an `index.js`:

```js
const pw = require('playwright-core');
const launch = pw.chromium.launch.bind(pw.chromium);
pw.chromium.launch = (opts = {}) => launch({ channel: 'msedge', ...opts });
module.exports = pw;
```

3. Point Node at both folders:

```powershell
$env:NODE_PATH = "<shim parent>;<scratch>\node_modules"
```

axe-core comes from `tests/a11y/node_modules`: run `npm ci` in `tests/a11y`.

## Accessibility suite

```powershell
node tests/a11y/run-a11y.mjs --bin <DevHost build> --port <free port> --json <out.json> --report <out.md>
```

Pass `--report` so the repo's `tests/a11y/RESULTS.md` is not overwritten. Expected: 0 of 54 failing, with best-practice `region` warnings only.

Connections is desktop-only and not in DevHost, so check it in the Desktop app (see below).

## Break suite

```powershell
node tests/break/run-break.mjs --bin <DevHost build> --port <free port> --label <name> --json <out.json> --logdir <dir> [--only regex] [--case-timeout seconds]
```

- 184 cases, about 45 minutes.
- Expected: 0 FAIL and the 13 baseline WARNs (`tblRequests` unusable).
- The Reports steps are skipped when the "field catalog is incomplete" notice shows.
- Each case has a time limit, default 180 s. A case that runs out is a WARN, and the run goes on.
- Cases are described in [tests/break/BREAK-TESTS.md](../tests/break/BREAK-TESTS.md).

## Isolated SQL tests

Needs LocalDB. They create and drop only `EwcrTest_*` databases, by name. Never run them against production. Details: [tests/SqlChecks/README.md](../tests/SqlChecks/README.md).

```powershell
$env:WORKBENCH_SQL_TEST = '1'; $env:WORKBENCH_SQL_ISOLATED = '1'
dotnet run --project tests/SqlChecks
dotnet test tests/Checks --filter "FullyQualifiedName~SqlWriteTests"
dotnet test tests/Checks --filter "FullyQualifiedName~SandboxProvisionerTests"
```

Before and after, snapshot the server and compare:

```sql
SELECT d.name, d.create_date, SUM(CONVERT(bigint, f.size)) AS pages
FROM sys.databases AS d JOIN sys.master_files AS f ON f.database_id = d.database_id
WHERE d.database_id > 4
GROUP BY d.name, d.create_date ORDER BY d.name;
```

The two lists must be identical.

## Driving the real desktop app (WebView2)

UI Automation cannot see WebView2 content, so use the Chrome DevTools Protocol.

1. Set `WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS=--remote-debugging-port=<port>` for the launch only.
   - Unpackaged exe: set it in the process environment.
   - MSIX started through `shell:AppsFolder`: set it as a user environment variable and clear it right after launch.
2. List pages at `http://127.0.0.1:<port>/json/list`, connect to the page's WebSocket and use `Runtime.evaluate` to click, read text and inject axe-core.
3. Launch with `EWCR_DATA=<temp folder>` to see the first-run state (for example the Create local sandbox button) without touching real data.

## LocalDB evidence

```powershell
sqllocaldb info MSSQLLocalDB
Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = 'SQLLocalDB*' } -MaxEvents 100 | Where-Object Message -match '575'
```

Error 575 in the Application log is the symptom fixed in 1.1.6. To see whether `sqlservr.exe` runs inside the package, check its package name in Process Explorer (Package Name column). Outside the package is correct.
