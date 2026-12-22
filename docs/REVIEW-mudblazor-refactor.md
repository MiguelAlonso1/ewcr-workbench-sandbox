# Review guide: `mudblazor-refactor`

**Latest Windows review** — See the [handoff](WINDOWS-HANDOFF.md) for the follow-up to `3c47575`. Earlier verification sections describe their original environments.

Branch `mudblazor-refactor`, based on `workbench-source` (`b8200f8`). As of the 1.1.4 round: 54 commits, 142 files (102 added, 39 modified, 1 deleted), about +19,600 / −1,330 lines. Sections 9 and 10 cover the work after the first review; section 11 is the test plan for a reviewing agent; section 12 is the 1.1.4 round. Review with:

```powershell
git fetch origin
git diff origin/workbench-source...origin/mudblazor-refactor --stat
git log --oneline --reverse origin/workbench-source..origin/mudblazor-refactor
```

This document says what changed, why, how it was verified, and where a reviewer should look hardest.

## 1. What was asked for

The owner's requirements for this change set:

1. Refactor the whole UI to MudBlazor 9.16; keep every existing feature working.
2. No raw HTML or CSS where avoidable; **all CSS scoped; no inline styling at all**.
3. GitHub links in the local Git section; clickable commits; real commits on some example EWCRs.
4. Attachments on any EWCR.
5. The "All systems" / "All statuses" dropdowns must work.
6. "My current work" shows only the signed-in user's items.
7. MudIcons throughout (navigation, GitHub, Excel, actions).
8. MudDataGrid: search integrated in the grid toolbar (MudBlazor pattern), a filter on every column, `MudHighlighter`, expandable rows instead of extra columns.
9. Reports: filters (EWCR, status, developer, dates, …), metric tiles, pie and bar charts.
10. Mobile support; collapsible side menu, also in fullscreen; light menu in light mode.
11. Skeletons and progress indicators while loading; snackbars for notifications and errors.
12. A break test feeding the app wrong data, plus `ErrorBoundary` isolation per UI region.
13. Create / update / delete of requests behind a switch that greys the actions out, **including against live ACRS**.
14. Outlook email to the developer when work is assigned, returned, etc., with a modern template (icons, links, dark mode).

## 2. Change map

### Shell and navigation (`UI/Shell.razor`, `Shell.razor.cs`, `Shell.razor.css`, `NavEntry.razor`, `SafeRegion.razor`, `FaultButton.razor`, `DiagnosticsPanel.razor`, `DiagnosticsRow.cs`, `DataWarnings.razor`, `wwwroot/host.css`)
- `MudLayout` with a `MudDrawer`: mini variant on desktop (collapse/expand, works in fullscreen), overlay on phones. The drawer has its own light palette in light mode.
- Nav entries show count badges.
- `SafeRegion` wraps `ErrorBoundary` with a fallback card, a Retry (`Recover`) button and a `ResetKey`. It is used around the nav, each page, the detail view, every `DetailCard`, attachments and each report region.
- `FaultButton` throws inside a region on purpose (diagnostics only) to demonstrate isolation.
- The Diagnostics page lists data-quality warnings and unavailable tables (`DataWarnings`).
- The "Data refreshed" snackbar shows only after a manual refresh, not at startup.
- Shell styles moved out of global `host.css` into `Shell.razor.css`. `host.css` now holds only the standard `#blazor-error-ui` rules.

### Queue / dashboard grids (`UI/QueueView.*`)
- One `MudDataGrid` per list, with the quick search in `ToolBarContent` (`QuickFilter`), `ColumnFilterMenu` on every column, `MudHighlighter` on matches, and `HierarchyColumn` + `ChildRowContent` for overflow fields.
- The System/Status selects use a `*` sentinel for "All"; this is what makes "All systems" / "All statuses" work.
- "My current work" filters to the signed-in user's assignments; a banner names the user.
- Role chips with icons, five summary tiles (including "Due in 7 days"), and `MudHidden` columns on phones.

### Request detail (`UI/Details.razor`, `DetailCard.*`, `CommitRow.*`, `CommitLinks.cs`, `AttachmentPanel.*`, `Core/Evidence.cs`, `GitHubEvidence.cs`, `LocalGit.cs`)
- `MudList` / `MudTimeline` layout.
- Commit rows link to `https://github.com/<repo>/commit/<sha>`, or to a commit search when the SHA can't be confirmed. Branch links map `master`/`origin/master` to `synthetic-master` for the sample repo.
- Real commits exist in the sandbox repo for EWCR 90020 (`2ae7b7be`) and 90021 (`5da443dd`); `tests/fixtures/git/expected-commits.json` includes them.
- Attachments use a `MudFileUpload` drop zone.
- The review label wording changed from "Mock PR #n" to "Scenario observation · pull request {state} · {review state}".

### Reports (`UI/Reports.razor` split into `ReportFilters`, `ReportBuilder`, `ReportMetrics`, `ReportCharts`, `ReportGrid`; `UI/ReportData.cs`)
- Filter bar: EWCR numbers, system, status, developer, peer reviewer, environment, current role and target date range, plus quick chips (Overdue, Next 7 days, This month). Advanced filters, column picker and local views are collapsible panels.
- Eight metric tiles, donut charts (by status, by environment) and a bar chart (estimated vs actual hours).
- The grid uses the same MudDataGrid pattern as the queue.
- `ReportData` was hardened:
  - Duplicate keys in users, dates and releases no longer throw.
  - Wrongly typed numbers, booleans and doubles read as null instead of throwing.
  - Comparisons between values of different types fall back to a numeric or text comparison.
  - Hours that are not finite, are negative or exceed 100,000 count as 0, so chart sums cannot become NaN.

### Editing: create / update / delete (`Core/RequestWrites.cs`, `SqlRequestWriter.cs`, `SampleRequestWriter.cs`, `WriteAudit.cs`, `UI/EditMode.cs`, `EditSwitch.razor`, `RequestActions.razor`, `RequestEditorDialog.razor`, `DeleteRequestDialog.razor`, `WriteNotifications.cs`)
- **Switch.** `EditMode` is scoped per circuit and defaults to OFF. In Live mode it is forced OFF after a restart or a connection change, and turning it on asks for confirmation. While it is off, every create, edit and delete action is disabled.
- **Validation.** `WriteRules` checks lengths, control characters, dates, duplicate or incomplete assignments, and an allow-list of columns.
- **Sample mode.** Writes go to an overlay under `%LOCALAPPDATA%/EWCR/sample-edits/`; the shipped fixtures are never modified. `new Requests(root, sampleEdits: true)` reads the overlay, so edits show up in every list. Profile has "Reset sample edits".
- **SQL modes (Sandbox and Live):**
  - Uses a separate read-write connection with one transaction per operation, and all SQL is parameterised.
  - Optimistic concurrency compares `lastUpdGMT`; a mismatch raises `ConcurrencyException`, shown as a snackbar.
  - Writes rows to `tblRequestMilestones` (on a status change) and to `tblHistory`.
  - New ids are MAX+1 under `UPDLOCK, HOLDLOCK`.
  - Delete is a hard delete; the removed rows are first copied to `%LOCALAPPDATA%/EWCR/deleted/`.
- **Audit.** `WriteAudit` appends each write to `%LOCALAPPDATA%/EWCR/writes.jsonl`. It records field **names only, never values**.
- **Nothing writes to GitHub.**

### Email notifications (`Core/Notifications/*`, `UI/Email/*`, `Desktop/OutlookMailSender.cs`)
- `NotificationPlanner` compares the request before and after a write and decides who gets which email.
  - Events: NewlyAssigned, Unassigned, Returned, ReadyForPeerReview, DueDateChanged, StatusChanged, Deleted.
  - Recipients come from ACRS `tblUsers.usrEMail`; the person who made the change is not emailed.
- **Template.** `NotificationEmail.razor` is rendered through `HtmlRenderer` (`EmailRenderer`).
  - Table-based layout with a `<style>` block, which email clients require.
  - Dark mode through `prefers-color-scheme` plus `[data-ogsc]` for Outlook.
  - Emoji icons, since Outlook does not support icon fonts.
- **Preview.** `EmailPreviewDialog` shows the email in an `<iframe sandbox="" srcdoc=…>`, so no script runs and nothing can navigate. Recipients can be deselected, or the emails skipped.
- **Delivery.** Live mode on Windows sends through classic Outlook via late-bound COM (`OutlookMailSender`). Every other mode writes `.eml` and `.html` files to `%LOCALAPPDATA%/EWCR/outbox/`.
- **Links.** `AcrsUrlTemplate` and `WorkbenchUrlTemplate` default to empty, and a link is emitted only for an `https://` template. Until they are set, the main button reads "View commits on GitHub".
- **Settings.** Profile has switches for enabling notifications and for preview-before-send.

### Break test (`tests/break/*`, `tests/Checks/BreakDataTests.cs`, `Core/Requests.cs`, `Core/SqlSources.cs`)
- `run-break.mjs` copies the DevHost build, applies one mutation from `mutations.mjs` per case (184 cases), starts the server, and drives every page with Playwright.
- A case FAILs on a server exception, page error, error UI, console error or executed script; it WARNs when a UI step can't complete.
- `Requests` gained `RowGuard` sanitising, `Warnings` and `UnavailableTables`, so a bad table degrades into a warning instead of crashing.

### Hosts
- `DevHost/Program.cs` reads `WORKBENCH_URL` (default `http://127.0.0.1:5287`), sets the snackbar defaults, and registers notifications and `EditMode`.
- `Desktop/Platforms/Windows/App.xaml.cs` registers the same services plus `OutlookMailSender`.

## 3. Design rules applied (check these)

- **CSS.** Scoped `.razor.css` only. Blazor adds the scope attribute only to raw elements, never to a Mud component's root. So every component with a `.razor.css` has exactly one plain root `<div class="…">`, and its rules are written as `.root ::deep …`.
- **Allowed raw HTML:**
  - those single wrapper divs;
  - the email template, whose tables are required for email clients;
  - the sandboxed preview `<iframe>`, which has no MudBlazor equivalent;
  - the standard `#blazor-error-ui` markup in `DevHost/Host.razor`.
- **No inline styles.** `grep -rnE '\b[sS]tyle="' --include=*.razor UI DevHost Desktop` (excluding `UI/Email/`) returns nothing.
- **No new global CSS.**

## 4. Decisions confirmed by the owner

Recorded in `tests/fixtures/contracts/assumptions.md` §8:

| # | Decision |
|---|---|
| W1 | Delete is **permanent** (hard delete with a local safety copy), not a soft delete. Confirmed 2026-12-19. |
| W2 | New EWCR numbers are the **current highest plus one** across all systems, which is how ACRS numbers them. Confirmed 2026-12-20. |
| — | Editing may write to **live ACRS** (the owner chose "Live ACRS too"), behind the switch and the Live-mode confirmation. |
| — | The email template design was left to the implementer. |

## 5. Pending and known gaps

- **PENDING (W3).** The `tblRequestMilestones` and `tblHistory` columns the writer inserts are guesses, including `seq`/`histId` as MAX+1 and the 50/15 sizes. They must be checked against the real ACRS schema before editing is used on live ACRS.
- **Live ACRS.** SQL writes were verified only against a SQL Server 2022 container with the mock schema, and on the owner's PC with LocalDB (12 checks passed). They were never run against a real ACRS.
- **Outlook.** The COM path has not been exercised end to end. Risks: the Outlook security prompt, a programmatic-access policy that blocks sending, and the new Outlook not supporting COM (classic Outlook is required).
- **Link templates.** The ACRS and Workbench URL templates are unset, so those links are hidden.
- **Reports on phones.** The grid shows all 6 columns per card, so the list is long. Fields beyond the first 6 columns can only be filtered through the advanced filters.
- **Windows deployment.** A signed install and a prompted upgrade from a same-PC UNC share passed. Check a clean second PC with standard-user share access, unattended updates, app icon, uninstall and data retention.
- **Desktop attachments.** Native Windows single and multiple file drops passed at 175% scaling after the [1.1.3.1 fix](WINDOWS-HANDOFF.md). Verify a physical Explorer drop in the installed MSIX.
- **Git Credential Manager.** Authenticated Windows reads passed without the GitHub CLI. Check signed-out behavior in a disposable Windows profile and organization SSO separately.
- **Windows regression tests.** See [Windows handoff](WINDOWS-HANDOFF.md) for the LocalDB fixture mismatch, six mobile landmark warnings and break-runner cleanup retest.

## 6. Bugs found and fixed during verification

- **Stale data after a write.** `Shell.HandleWritten` is a plain .NET event handler, not an `EventCallback`, so the shell never re-rendered after the post-write reload. An open detail page kept the old `Request` and its old `lastUpdGMT`, and a delete right after an edit failed with a false "Someone changed this request" conflict. Fix: an explicit `StateHasChanged()` after `Reload()` (`81b1b82`). Regression test: `ReloadedRequestCarriesTheFreshTokenAfterEachWrite`.
- **NaN chart paths.** Hours of `1e308` overflowed the chart sums and produced NaN SVG paths; found by break case `dt-types` (`8843e5f`).
- **App bar on phones.** The "Editing" label wrapped one letter per line. It is now hidden on xs, while the tooltip and `aria-label` still name the switch (`4a6c969`).
- **Break runner.** Its exact-text nav lookup broke when the nav links gained badges, which turned every case into a false WARN. It now matches `.mud-nav-link`. Late log writes at shutdown no longer throw (`41ec359`).

## 7. How it was verified (first review)

The current numbers are in §9 and §10 and the commands in §11.

| Check | Result |
|---|---|
| `dotnet build` (DevHost, Core, UI) | 0 warnings, 0 errors |
| `dotnet test tests/Checks` | 169 / 169 pass |
| Break suite, merged build (`tests/break/results-final.json`, `RESULTS.md`) | 184 cases: 171 PASS, 13 WARN, 0 FAIL; no injected script ran. Before hardening: 123 PASS, 54 WARN, 7 FAIL. All 13 WARNs are cases where `tblRequests` itself is unusable, so no row can be opened. |
| Playwright smoke: 7 pages + a detail page, light and dark, 1520 / 1280 / 390 px | No page errors, no error UI, no error alerts |
| End-to-end in Sample mode | Turn editing on → create a request → it appears in search → add an assignment for Priya Raman → preview lists her → `.eml` in the outbox → delete → "Deleted" email → request gone from search |
| SQL writer | Verified against a SQL Server 2022 container with the mock schema; on the owner's PC, 12 LocalDB checks pass |
| Desktop (MAUI, Windows) | Builds and launches on the owner's PC; it cannot be built on Linux |

Reproduce:

```powershell
dotnet test tests/Checks
dotnet run --project DevHost          # http://127.0.0.1:5287
node tests/break/run-break.mjs --bin DevHost/bin/Debug/net11.0 --port 5305 --label review --json review.json
```

The break runner needs Node and Playwright with Chromium.

## 8. Where to look hardest

1. **`Core/SqlRequestWriter.cs`**
   - Transaction scope and lock hints.
   - That every value is a parameter and every column name comes from a fixed list.
   - The `lastUpdGMT` check: the locked read compares the caller's token with `SameInstant()`, which is exact at whole-second resolution (the column is `datetime2(0)`). Each write stamps `NextStamp()`, which is always at least one second after the previous stamp. The `UPDATE … WHERE lastUpdGMT = @expected` then re-checks the exact value it read, and 0 rows affected means a conflict.
   - That deleting child rows covers every child table.
2. **`UI/EditMode.cs` and `EditSwitch.razor`.** Can editing ever start ON against Live without the confirmation, for example after a connection change, a restart or a mode switch?
3. **`Core/Notifications/NotificationPlanner.cs`.** Recipient rules: no email to the person who made the change, duplicate names (two "Chris Lee" users with different emails), and missing email addresses.
4. **`UI/Email/EmailPreviewDialog.razor` and `NotificationEmail.razor`.**
   - All user text is HTML-encoded.
   - The iframe sandbox stays empty.
   - Only `https://` links are emitted.
5. **`Core/Requests.cs` `RowGuard` and the sample-edits overlay.** The overlay applies only to `acrs` tables and only when `sampleEdits` is true.
6. **`WriteAudit`.** It must never log field values.
7. **Scoped CSS.** Confirm the rule from §3 holds in every new `.razor.css`.

## 9. Review round 1: findings and fixes

Every finding was reproduced before it was fixed. All 7 are fixed.

| Finding | Fix | Commit | Tests added |
|---|---|---|---|
| 🔴 `EditMode.cs`: switching to another Live server or database kept editing on without a new confirmation | Editing is confirmed per Live target. Changing the mode or the Live target turns editing off. A saved "on" is never restored in Live mode, so every restart asks again. | `42a2ada` | `EditModeTests` (4) |
| 🔴 `SqlSources.cs`: masked addresses meant other users were never emailed in SQL modes | The bulk load still masks other users' `usrEMail`, per the README PII rule. At send time, `ReadRecipientsAsync` reads just the planned recipients (parameterised `IN`, at most 50, read-only connection). If that lookup fails, nothing is sent and a snackbar says so. The preview shows "Email address on file in ACRS" instead of the address. | `3eb649b`, `a2040d2` | `SqlModesResolveMaskedAddressesFromTheSendTimeLookup` |
| 🔴 `SqlRequestWriter.cs`: two writes in the same second left the token unchanged | `NextStamp()` is always strictly later, by at least one whole second, than the previous stamp. `SameInstant()` is exact at second resolution. The sample writer uses both. | `e13c17f` | `WritesInTheSameSecondStillChangeTheToken`, `StampAlwaysMovesForwardAtWholeSeconds` |
| 🔴 `AttachmentStore.cs`: a reused EWCR number showed the deleted request's files | On delete, the attachment folder is moved to `_deleted/<id>-<utc timestamp>`. If that move fails, a warning snackbar is shown. | `76f2fa5` | `AttachmentArchiveTests` |
| 🟠 `SampleRequestWriter.cs`: multi-file writes were not atomic | Each write stages its `.json.staged` files and then writes `commit.journal` by temp file and rename, which is the commit point. Then the staged files are moved into place. `Recover()` runs on load and before each write: it rolls a journaled write forward and discards stray staged files. | `eed2097` | `InterruptedSampleWriteIsAllOrNothing`, `FailedSampleWriteLeavesNoPartialChanges` |
| 🟠 Scoped CSS written against Mud component roots never applied | Each component has one `display: contents` root element, and its rules go through `::deep`. The review named `CommitRow`, but the same bug was also in `DetailCard`, `DetailLink`, `Details`, `DiagnosticsPanel`, `EditSwitch`, `RequestActions`, `RequestEditorDialog`, `AttachmentPanel`, `Profile`, `EmailPreviewDialog` and `QueueView`'s panel rule. Checked in the browser: the commit SHA now renders monospace and the edit switch label no longer wraps. | `7d09dae`, `253c175` | — (browser check) |
| 🟠 `SqlWriteChecks.cs`: tests passed silently when their environment was missing | `[SqlFact]` reports the two SQL checks as **Skipped** unless `WORKBENCH_SQL_TEST=1` and the server and password variables are set. The GitHub live smoke test had the same pattern (it predates this branch) and now uses `[LiveSmokeFact]`. | `b473e7b` | — |

### UI changes requested alongside the review (`253c175`)

- **Request detail.** The cards are now tabs: Overview (ACRS and reconciliation), Git & GitHub, Timeline (with a count badge) and Attachments.
- **Dense fields.** `Margin.Dense` is set on the fields of the editor, report builder, connection editor and delete dialog. In the editor's assignment row, the Current switch and Remove button no longer overlap.
- **EWCR links.** In the queue and report grids, the EWCR number links are underlined and bold, with an open-in-new icon, a tooltip and an `aria-label`.
- **Back to top.** `MudScrollToTop` is on every page and appears after 400 px of scrolling.
- **Attachment drop.** `MudFileUpload` kept its input `hidden`, so dropped files never reached it. The input is now visible but transparent, laid over the drop zone, so a drop lands on it. This was verified in Chromium. On the Windows desktop app (WebView2), it still has to be retested.

### Verification after round 1

| Check | Result |
|---|---|
| `dotnet build` DevHost | 0 warnings, 0 errors |
| `dotnet test tests/Checks` | 178 passed, 3 skipped (2 SQL and the GitHub live smoke test, all env-gated), 0 failed |
| Playwright smoke: 7 pages + a detail page, light and dark, 1520 / 1280 / 390 px | No page errors, no error UI, no error alerts |
| Reports page | The back-to-top button appears after scrolling and returns the page to the top |
| Detail page | All 4 tabs render. The file input covers the drop zone (928 × 163 px at 1280 px wide). |
| Break suite, 4 shards | 183 cases plus a clean baseline per shard: 0 FAIL and the same 13 WARN as before (cases where `tblRequests` itself is unusable) |

## 10. After round 1

### Report filters inside the grid (`b704075`)
The separate "Report filters" card and the advanced-filter and column builder now live inside the results MudDataGrid's toolbar:
- Quick dates, active filter chips and Reset are always visible there.
- A **Filters** button with a count badge expands the field criteria, advanced filters and columns.
- Column filter menus are unchanged.

### Windows 11 installer and sign-in (`2aebd1d`, see `docs/INSTALL.md`)
- **Package.** `packaging/Build-Installer.ps1` builds a signed MSIX with `dotnet publish`, with no third-party installer or licence. It signs with a company certificate, or with a self-signed certificate for a pilot. With a share folder it also writes an `.appinstaller` for automatic updates, and it can produce the portable zip. `Install-Workbench.ps1` trusts a pilot certificate once, then installs or updates.
- **Icon.** The app icon is defined by `MauiIcon` SVGs.
- **Data folders.** The manifest keeps `%LOCALAPPDATA%\EWCR` and `EwcrWorkbench` out of MSIX virtualization, so settings, attachments and saved views survive a reinstall.
- **Sign-in.** SQL already used Windows authentication. GitHub evidence now reads the developer's own token from Git Credential Manager (Windows Credential Manager) before trying `gh`, and never prompts.
- **Windows follow-up.** The pilot installed and upgraded successfully after the [packaging fixes](WINDOWS-HANDOFF.md). Remaining checks are in §5.

### Accessibility (`tests/a11y`)
- **The suite.** axe-core 4.14.1, pinned, checks WCAG 2.2 AA, with custom checks for 1.4.10, 1.4.11, 1.4.12 and 2.4.7. It covers 14 views in light and dark mode, at 1280 and 320 px.
- **First run.** 54 of 54 view checks failed.
- **Now.** 0 of 54 fail. Four best-practice warnings remain: MudBlazor's popover container sits outside landmarks.
- **Fixes:**
  - Palette contrast. Light: error red. Dark: status colours, and dark contrast text on the light accents.
  - Field outline colour.
  - `MudMenu.AriaLabel` instead of `aria-label` on the wrapper.
  - A `main` landmark, and labelled navigation menus.
  - Value text that was marked up as headings.
  - Labels for the autocomplete adornment buttons, and a label for the file-drop input.
  - Drawer labels that wrap.
  - The invisible pencil icon on the checked Editing switch.

## 11. Test plan for a reviewing agent

### Documents
| Path | What it is |
|---|---|
| `docs/REVIEW-mudblazor-refactor.md` | This guide: what changed and why, decisions, gaps, verification. |
| `README.md` | User-facing overview: modes, editing, email, sign-in, test commands. |
| `docs/INSTALL.md` | Windows 11 installer: build, signing, install, auto-update, authentication per system, troubleshooting. |
| `tests/a11y/README.md`, `tests/a11y/RESULTS.md` | The accessibility suite and its latest results. |
| `tests/break/BREAK-TESTS.md`, `tests/break/RESULTS.md` | The bad-data break suite and its results. |
| `tests/fixtures/contracts/assumptions.md` §8 | The owner's decisions W1–W3. |
| `README-EWCR-Developer-Workbench-v1.1.md` | The product specification. The owner holds it; it is not in the repository. |

### Setup
```powershell
git fetch origin; git checkout mudblazor-refactor
dotnet build DevHost                       # Linux or Windows; Desktop (MAUI) builds only on Windows
cd tests/a11y; npm ci; cd ../..            # axe-core, pinned by package-lock.json
```
Playwright with Chromium must be available to Node, either as `require('playwright')` or under `/opt/node-tools`.

### Automated runs and expected results
| Step | Command | Expected |
|---|---|---|
| 1 | `dotnet test tests/Checks` | 245 passed, 3 skipped, 0 failed (178 before the 1.1.4 round). The skipped tests need `WORKBENCH_SQL_TEST=1` with SQL settings, or `WORKBENCH_GITHUB_LIVE_SMOKE=1`. |
| 2 | `node tests/a11y/run-a11y.mjs` | `0 of 54 view checks failing`. Exit code 0. The original run reported four `region` warnings on `.mud-popover-provider`. Windows Edge reported six. About 10 minutes. |
| 3 | `node tests/break/run-break.mjs --bin DevHost/bin/Debug/net11.0 --port 5305 --label review --json review.json` | 0 FAIL and 13 WARN. The 13 warnings involve missing or unusable request data. About an hour serially; shard with `--only <regex>` and merge with `--merge a.json b.json --json all.json`. |
| 4 (Windows) | `$env:WORKBENCH_SQL_ISOLATED='1'; dotnet run --project tests/SqlChecks` on a PC with LocalDB | 12 SQL checks pass against new `EwcrTest_*` databases, which are dropped afterwards. Without the variable it reads your own sandbox, where edited data can fail the ID comparison. See `tests/SqlChecks/README.md`. |
| 5 (Windows) | `.\packaging\Build-Installer.ps1 -SelfSigned` then `.\artifacts\installer\Install-Workbench.ps1` | A signed `.msix`, then the app in Start with the new icon. Uninstall from Settings > Apps leaves `%LOCALAPPDATA%\EWCR` in place. |

Both browser runners start a private copy of the DevHost build. The accessibility runner also refuses a port that is already in use and runs with its own empty data folder, so it never touches real settings. The break runner has neither guard, so give it a free port.

### Manual checks worth doing
Run `dotnet run --project DevHost`, which opens http://127.0.0.1:5287 with sample data.
1. **Reports.** The filters sit inside the grid toolbar. Setting System adds a chip and a badge on Filters. Metrics, charts and the "x of y" count follow the filtered rows. Reset clears everything.
2. **Editing.** Turn on the app-bar switch, create a request, edit it twice within one second (expect no false conflict), and delete it. A new request that reuses the number starts with no attachments.
3. **Live safety.** Switch Connections between two Live databases. Editing must turn off and ask again. After a restart in Live mode it must start off.
4. **Attachments.** On the Attachments tab, both dropping a file and Browse attach it. The drop zone covers the whole card.
5. **Themes.** Toggle light and dark. In dark mode, buttons and chips use dark text on light accents, and the Editing switch shows its pencil icon.
6. **Keyboard only.** Tab from the top of the page; every control should show focus, which the suite checks for the first 30 stops on each page. Also check by hand, since it is untested: menus open with Enter, focus stays inside open dialogs, and dialogs can be closed from the keyboard.

### Where bugs are most likely
- The installer and manifest on a second PC, especially directory exclusions and upgrades (§5).
- `SampleEdits.Commit`/`Recover`: try crashes between staging and journal.
- `NotificationCoordinator`'s send-time recipient lookup when ACRS fails mid-send.
- Duplicate display names in recipients.
- `GitHubEvidence.ReadCredentialAsync` on Windows with and without Git Credential Manager signed in.

## 12. Round for 1.1.4 (shipped as 1.1.6)

Everything here was run on Linux: DevHost in headless Chromium 1400 px and 390 px wide in light and dark themes, .NET tests, and SQL Server 2022 in Docker. The Desktop (MAUI) project cannot build on Linux, so nothing was run on Windows. The Windows checks still to do are listed in the [handoff](WINDOWS-HANDOFF.md#status-for-116-to-119-what-was-tested-and-where).

### UI changes and how each was checked
| Change | Files | Checked |
|---|---|---|
| Reports: the View, Saved ACRS report and Group by controls, the saved-report line and data warnings are in the grid toolbar. The page is split into **Results** and **Summary** tabs (`MudTabs`, panels kept alive). | `UI/Reports.razor`, `UI/ReportGrid.razor` | Screenshots in both themes; page height went from several screens to one. |
| Back-to-top appears after 150 px of scrolling (was 400), so it also appears on the Dashboard. | `UI/Shell.razor` | Shown at 1400 and 390 px. |
| Queue grids: each column has a toolbar quick filter. My role (or Developer on pages without roles), System, Status and Target (overdue, due in 7 or 30 days, no target date). Choices list only values in the current queue, each with its count. A toolbar **Reset filters** shows while any filter is active. The list search also matches the target date. | `UI/QueueView.razor(.cs)` | A scripted audit (below) applies every choice on every queue grid. |
| Dashboard tiles with a count of 0 are disabled and greyed out (dashed border, disabled colours), unless one is the current selection. | `UI/QueueView.razor(.css)` | Code review only: the sample data has no empty tile. Check with live data where Overdue is 0. |
| The desktop navigation toggle sits at the top of the drawer it collapses. On phones it stays in the app bar, because the drawer is hidden there. | `UI/Shell.razor(.css)` | Screenshots, expanded and collapsed. |
| App-bar search is a `MudAutocomplete`. As you type it suggests up to 8 requests (number, title, system, developer); choosing one opens it, and typing still fills the Search page. | `UI/Shell.razor(.cs)` | Typed `2050` and picked a suggestion: EWCR 90050 opened and the box cleared. |
| Dialogs are more compact: smaller title, padding and buttons, dense selects, a one-line description that grows to 4 lines, and a tighter grid. The delete confirmation is narrower. | `UI/RequestEditorDialog.razor`, `UI/DeleteRequestDialog.razor`, `UI/Email/EmailPreviewDialog.razor`, `UI/RequestActions.razor` | The New request dialog went from 484 to 468 px tall at 1400 px, with every field 40 px high. |
| Row-detail assignments use a `MudList` (role icon, name and role, Current or Past and due date), laid out in as many columns as fit. | `UI/QueueView.razor(.css)` | Screenshot, dark theme. |
| **Recently viewed** lists requests opened in ACRS (`tblUserMRV`, read only) and requests opened in the Workbench. The Workbench never writes to ACRS, so it keeps its own per-user history in `%LOCALAPPDATA%\EWCR\recent.json` (50 entries, newest first). | `UI/ViewHistory.cs`, `UI/Shell.razor.cs`, `UI/QueueView.razor.cs` | `ViewHistoryTests`. In the browser, opening 90030 and then 90007 put them first, and they were still there after a restart. |
| The running version shows at the foot of the drawer, in Diagnostics, and in **About** (app bar, or the ⋮ menu on phones). About shows the version, build number, Git commit, build date, distribution and update location, plus **Check for updates**. | `Directory.Build.targets`, `UI/AppVersion.cs`, `UI/AboutDialog.razor(.css)`, `Desktop/PackageVersionSource.cs` | `AppVersionTests`. In the browser the drawer, Diagnostics and About all showed the version from `Desktop.csproj` (then 1.1.4, build 1) with the commit. Update checks were run against a newer feed, the same version, a malformed file and a missing file. |
| The drawer's "EWCR" brand is a paragraph, not an `h6`, which fixes an axe `heading-order` warning when a dialog is open. | `UI/Shell.razor` | a11y suite. |

### How the version is found
- **Single source.** `ApplicationDisplayVersion` and `ApplicationVersion` in `Desktop/Desktop.csproj`, or the `-Version` value Build-Installer passes. There is no version literal in code.
- **Build stamp.** `Directory.Build.targets` stamps `WorkbenchVersion`, `WorkbenchBuild`, `WorkbenchCommit` (`git rev-parse HEAD`, or `-p:WorkbenchCommit=`), `WorkbenchBuildDate` (UTC) and, with `-ShareFolder`, `WorkbenchUpdateFeed` into the Desktop and DevHost executables as assembly metadata. DevHost reads the two version values from `Desktop.csproj`.
- **Installed MSIX.** `PackageVersionSource` replaces the version and build with `Package.Current.Id.Version`, and the update location with `Package.GetAppInstallerInfo()`. A portable (unpackaged) folder has no package identity, so it keeps the stamped values and reports "Portable".
- **Check for updates.** Reads the `.appinstaller` (UNC path, file or HTTP) and compares its `MainPackage Version` with `version.build`, with a 10-second limit. An installed package also asks Windows (`CheckUpdateAvailabilityAsync`) when the feed cannot be read. An installed package updates itself at the next launch. A portable copy is told where the share is. `EWCR_UPDATE_FEED` overrides the location, for testing.
- **Not verified.** `PackageVersionSource` has not been compiled or run: it uses the Windows package APIs, which only build on Windows.

### Quick-filter audit
A Playwright script, not committed, did the following:
- Opened each Dashboard tile (My current work, Overdue, Due in 7 days, Peer review, Findings) and each list page (All items, Associated with me, Peer review, Recently viewed).
- Set 100 rows per page.
- Chose every option of every toolbar filter.
- Read every row on every page.

It checked that:
- every row matches the choice;
- the toolbar count equals the number of rows;
- the count in the option equals the filtered result;
- the count matches a recount from the unfiltered list;
- the System, Status and Developer counts add up to the total;
- Reset restores the total.

The first run found that System, Status and Target offered values from the whole dataset, so many choices gave an empty list. For example, 8 of the 9 statuses on Peer review matched nothing. That is fixed: choices now come from the queue. The run also found that Reset was only reachable from the empty-results message.

The script judges Overdue the way the app does: past the target date, open and not implemented. Requests that are past their date but implemented are not overdue.

### Agent work merged in this round (reviewed before merging)
| Area | Commits | Result |
|---|---|---|
| Isolated SQL tests | `b108aa9` | `tests/SqlFixture/IsolatedSqlFixture.cs` and `tests/SqlChecks/README.md`. Run twice on SQL Server 2022 in Docker: 12/12 SqlChecks, 181 passed and 1 skipped in tests, and no `EwcrTest_*` databases left afterwards. Integrated authentication and LocalDB were not run. `SqlSources.IsSandbox` also accepts LocalDB `EwcrTest_<8 hex>`, and a SQL login only for `EwcrTest_` on a loopback host. Production is still refused. |
| GitHub edge cases | `9464bd7` | Distinct messages and tests (`GitHubAuthEdgeCaseTests`, fake `git`/`gh`). A helper is killed with its process tree after 15 s. The token never appears in any output. |
| Outlook outcomes | `b05aa2a` | `Core/Notifications/OutlookOutcome.cs` and `OutlookOutcomeTests`. No automatic retry. "Sent" only means Outlook accepted the message. `Desktop/OutlookMailSender.cs` was compiled on its own against Core. |
| W3 schema probe | `c11d6c1` | `tools/schema/verify-acrs-write-schema.sql` (read only), `writer-assumptions.json`, and `WriterSchemaAssumptionTests`, which fail if the writer and the json drift apart. The script has not been run against any server. |

### Results
- **.NET tests:** 245 passed, 3 skipped, 0 failed.
- **Accessibility:** 0 of 54 view checks failing. The run was before the version and recently-viewed changes; see `tests/a11y/RESULTS.md`.
- **Break suite:** not rerun in this round.

### Manual Outlook procedure (classic Outlook, test mailbox, sandbox data only)
1. Send a change that notifies one test user. Expect "Outlook accepted the email for sending". Check Sent Items.
2. Close Outlook and send. Note the exact outcome. The email must not be reported as sent unless it appears in Sent Items.
3. Use a Windows user with no Outlook profile. Expect "could not be reached or has no signed-in mail profile" and one `.eml` in the outbox.
4. Decline the programmatic-access prompt. Expect "blocked", and nothing in Sent Items.
5. On a PC without classic Outlook, expect "not installed". With only the new Outlook, expect "new Outlook … cannot be automated" or "not installed", and record which.
6. Leave a modal dialog open in Outlook and send. Expect a timeout after 45 s with "check Sent Items". Then close the dialog and see whether the email went out.
7. After each failure, check there is exactly one `.eml` in `%LOCALAPPDATA%\EWCR\outbox`, that nothing was retried, and that no address appears in a snackbar or log.


## 13. LocalDB shared between the installed app and the portable build (1.1.6)

### Symptom
The installed MSIX (1.1.5.1) showed "ACRS unavailable", "ERNIE unavailable" and "Request data unavailable" while the portable build worked. The Windows Application log had SQLLocalDB 17.0 error 575 (WaitForMultipleObjects).

### Root cause (hypothesis; the Windows results below are consistent with it)
- With `(localdb)\MSSQLLocalDB`, SqlClient uses the LocalDB instance API inside the calling process.
- That API reads the instance registry (`HKCU\Software\Microsoft\Microsoft SQL Server\UserInstances`) and the instance folder (`%LOCALAPPDATA%\Microsoft\Microsoft SQL Server Local DB`).
- In a full-trust MSIX both are write-virtualized, and the `sqlservr.exe` it starts runs inside the package container.
- So the installed app and the portable build, or any desktop tool, each see their own copy of the instance:
  - the installed app cannot find an instance started outside;
  - it tries to start a second `sqlservr.exe` on the same database files, which fails with 575;
  - an instance it starts is invisible outside.
- Codex's 1.1.5.1 pilot added the manifest exclusions alone. That helps only when no virtualized copy already exists, and it leaves SqlClient starting `sqlservr.exe` inside the package. This would explain why it only partly worked.
- The pilot's patch file (`LocalDB-pilot.patch`) was read on the Windows PC on 2026-12-20. It changes only `Package.appxmanifest`, in one hunk:
  - a `RegistryWriteVirtualization` exclusion of `HKCU\Software\Microsoft\Microsoft SQL Server\UserInstances`. c15caa0 has the same key, spelled `HKEY_CURRENT_USER\…`.
  - a `FileSystemWriteVirtualization` exclusion of only `…\Microsoft SQL Server Local DB\Instances\MSSQLLocalDB`. c15caa0 excludes the whole `…\Microsoft SQL Server Local DB` folder, which includes it.

  It has no code, no capability, connection-string, retry or data-folder change, and nothing that touches databases or processes. It does nothing that c15caa0 does not. Its narrower folder exclusion would leave the sibling LocalDB registration files virtualized.

### Fix
| Part | Files | What it does |
|---|---|---|
| Resolve the pipe ourselves | `Core/LocalDbResolver.cs`, `Core/SqlConnector.cs` | For a `(localdb)\…` server the Workbench never lets SqlClient manage LocalDB.<br>It runs `SqlLocalDB info <instance>`, and `start <instance>` if it is stopped. Nothing else is ever run: no create, stop, delete or share.<br>It then connects to the instance's current named pipe (`np:\\.\pipe\LOCALDB#…\tsql\query`), read afresh on every connection and never stored. Same database, Windows login and options.<br>A missing instance is reported, never created. Non-LocalDB servers (production ACRS and ERNIE) are unchanged and get no retries. |
| Run SqlLocalDB outside the package | `Desktop/LocalDbTool.cs` | Unpackaged: a plain `Process`.<br>Packaged: `CreateProcessW` starts `cmd.exe /d /s /c SqlLocalDB.exe …` with `PROC_THREAD_ATTRIBUTE_DESKTOP_APP_POLICY = PROCESS_CREATION_DESKTOP_APP_BREAKAWAY_ENABLE_PROCESS_TREE`. The flag applies to the children of the created process, so SqlLocalDB and the `sqlservr.exe` it starts run outside the package and see the real registry and folders.<br>Only `info`/`start` with a validated instance name are accepted. 30 s limit; on timeout only our own `cmd.exe` is ended, never SQL Server. |
| Exclusions (belt and braces) | `Desktop/Platforms/Windows/Package.appxmanifest` | `FileSystemWriteVirtualization` excludes `%LOCALAPPDATA%\Microsoft\Microsoft SQL Server Local DB`.<br>`RegistryWriteVirtualization` excludes `HKCU\Software\Microsoft\Microsoft SQL Server\UserInstances`.<br>Both use the `unvirtualizedResources` capability. The existing `%LOCALAPPDATA%\EWCR` exclusions, publisher and identity are unchanged. |
| Cold start, idle shutdown, concurrent launches | `Core/LocalDbResolver.cs` | Up to 4 attempts with exponential backoff (0.5 s, doubling, at most 4 s, 20% jitter), cancellable.<br>Concurrent calls in one process share one resolve. Starting is serialized across processes with the named mutex `Local\EwcrWorkbench.LocalDb.<instance>`, because a second start during the first is what raises 575.<br>An instance that went idle is started again on the next connection. Transient SQL errors (pipe gone, 233, 10054, a database still recovering) are retried with the same backoff. Login and permission errors are not. |
| Diagnostics and notices | `UI/LocalDbPanel.razor`, `UI/UnavailablePanel.razor`, `UI/ConnectionHealth.cs`, `UI/NotificationThrottle.cs`, `UI/Shell.razor(.cs)` | Diagnostics shows the instance, state, version, current pipe, whether the tool ran outside the package, attempts and last check, the problem and what to do, plus **Check again** and **Retry connection**.<br>It warns when a stale virtualized copy of the instance folder exists under the package's `LocalCache`, and says to leave it alone.<br>A failure shows one snackbar with **Open Diagnostics**. An identical message is not repeated within 30 s, and a newer one replaces the one on screen. When data cannot be loaded, the page says so and offers Retry; it never switches to sample data. |
| Registration | `Desktop/Platforms/Windows/App.xaml.cs` | Registers `LocalDbTool` and `ResolverConnectionHealth`, and sets `SqlConnector.LocalDb`. The manifest, WebView2 `AllowDrop`, English-only resources and DPI awareness are untouched. |

### Verified (Linux)
- `dotnet test tests/Checks`: 299 passed, 3 skipped, 0 failed.
  - `LocalDbResolverTests` and `ConnectionNoticeTests` use a fake `ILocalDbTool`. They cover running, stopped, then started, missing, tool missing, start failures, backoff limits, cancellation, eight concurrent calls sharing one start, the pipe being read afresh, and transient-error classification.
- The stress runs found a real race: a Retry immediately after a resolve could reuse the finished task and return an old pipe. It is fixed (a finished task is never reused). After the fix, 15 of 15 runs passed under build load.
- `Desktop/LocalDbTool.cs`, `Desktop/PackageVersionSource.cs` and the `ResolverConnectionHealth` registration were compiled on their own against Core and UI for `net11.0-windows10.0.19041.0`: 0 errors.
- In the browser (DevHost, LocalDB failure simulated with `WORKBENCH_FAKE_LOCALDB=failed`):
  - one snackbar after load, and still one after Retry;
  - the unavailable panel says the data is unchanged and does not fall back to sample data;
  - Diagnostics shows the LocalDB panel.
  - The run found that Retry added a second snackbar. Fixed: the newer one replaces the old one.
- Accessibility: 0 of 54 view checks failing.

### Verified (Windows 11 pilot PC, 2026-12-20, 1.1.6.1 from c15caa0)
- **Build and publish.** The whole Desktop project built in Release. The MSIX was signed with the existing `CN=EWCR Workbench` certificate (signature Valid) and published to the existing share feed. `makeappx` accepted both new manifest exclusions.
- **Upgrade.** The installed 1.1.5.1 updated itself to 1.1.6.1 at its next launch from Start. About shows Installed package (MSIX), 1.1.6, build 1, commit c15caa0.
- **Breakaway works.** In every scenario the `sqlservr.exe` started through the installed app had no package (`GetPackageFullName`: none). The Workbench process itself reported `com.ewcr.workbench_1.1.6.1_x64__9n991x30mhv16`. Diagnostics showed "Tool ran: Outside the package".
- **One shared instance.** The installed app, the portable build and a terminal always saw the same instance and pipe. There was never more than one `sqlservr.exe`, and the Application log had no error 575 in any scenario.
- **Pipe connection.** Pipe parsing against a real English `sqllocaldb info` worked. So did connecting over the pipe with the same options, `TrustServerCertificate` included: sessions showed `net_transport` Named pipe.
- **Concurrency.** The cross-process start lock held in scenarios 5 and 6, where both apps resolved LocalDB in the same second from a stopped instance. They shared one start, each with Attempts 1.
- **Idle shutdown.** After LocalDB stopped itself, the next refresh started it again on a new pipe and reconnected.
- **Data kept.** The upgrade kept all 159 requests. Every file in `%LOCALAPPDATA%\EWCR` (attachments, settings, saved views, sample-edit log) was byte-identical to the pre-upgrade backup. No virtualized LocalDB copy exists under the package's `LocalCache`.
- **Failure handling.** A deliberate wrong database name gave one snackbar, a per-source reason in Diagnostics, and no sample data. It was classified as non-transient (SQL 4060), so there was no retry storm.
- Full per-scenario evidence is in the [handoff table](WINDOWS-HANDOFF.md#localdb-checks-for-116).

### Found on Windows, not fixed
- **Any connection to LocalDB resets its idle timer**, even a read-only query. That only matters for testing idle shutdown.

### Fixed after the Windows run
- **Retry repeated the last attempted settings.** `RetryNow` loaded `tried`, the failed attempt, so after a wrong database name Retry failed again until the right settings were saved with Connect and save. A failed Connect never writes `connections.json`, so Retry now re-reads the saved settings, or uses the last settings that loaded if none are saved (`Connections.ForRetry`, `RetrySettingsTests`). It never uses unsaved form edits. Checked again on Windows on 2026-12-21: wrong ACRS and ERNIE names gave one snackbar (SQL 4060) with `connections.json` unchanged, and one Retry brought back the sandbox (9 items on the dashboard).
- **The break runner had no per-case limit**, so one hang stopped the whole run. Each case now has a limit (`--case-timeout`, default 180 s). When it runs out, the case is a WARN, the browser and server restart, and the run goes on. The Reports steps also wait for the grid toolbar and the View menu's items, which take longer than 250 ms with 6,400 rows.
- **The ERNIE line in `events.jsonl` repeated the ACRS error text** when both sources failed, because both lines got one combined reason. Each source now logs its own reason, or none (fc9c15f, `SourceReasonTests`).
- **`Build-Installer.ps1` lost its `-Output` default** under `powershell -File`. It is now resolved in the script body (f41c4cd).
- **The test runners wrote into the real `%LOCALAPPDATA%\EWCR`.** On Windows, `SpecialFolder.LocalApplicationData` ignores the `LOCALAPPDATA` variable the a11y runner set, and the break runner set nothing. Every data path now goes through `Core/DataFolder.cs`, which honours `EWCR_DATA`, and both runners set it to their temporary folder (093789f). Unset, the paths are unchanged. Saved report views keep their own folder, `%LOCALAPPDATA%\EwcrWorkbench\reports`, unless `EWCR_DATA` is set.

### Still not verified
- Pipe parsing on a non-English Windows. The regex matches the pipe text only, not the labels.
- The breakaway path on a second PC with a standard user.

## 14. Reports results tab and request editor redesign (after 1.1.6.1)

### Why
- **Results tab.** A filter could be set in six places: quick chips, eight field filters, an advanced builder, a column filter menu on every column, search, and the View / Saved ACRS report pickers.
  - Builder filters, column filters and search never appeared in the chip row or the Filters badge.
  - "Reset filters" cleared only the field filters, and switching view wiped filters silently.
  - Opening Filters took the page from 984 to 2,025 px and 39 to 147 controls, pushing the grid about 1,460 px down at 1440 px wide.
- **Request editor.** It was 960 px wide, so short values sat in very wide fields.

### What changed
| Area | Files | Now |
|---|---|---|
| Toolbar | `UI/ReportGrid.razor` | Search, then Filters, View, Layout and Export (five actions). The count is a polite live region. No per-column filter menus. The grid applies the search itself, so the Summary tab and exports see exactly the visible rows. 25 rows per page. |
| Applied filters | `UI/ReportApplied.cs`, `UI/Reports.razor` | One removable chip per filter of any kind (search, field filters, conditions), plus Clear all, which never touches the view, saved report, grouping, columns or sort. The Filters badge counts the same list. Tests: `ReportAppliedTests`. |
| Filter sheet | `UI/Reports.razor(.css)`, `UI/ReportFilters.razor`, `UI/ReportConditions.razor` | A right-hand temporary drawer, 420 px wide (full width on phones), with Target date (presets and a custom range), Request, People ("Programmer", matching the column) and More conditions. It applies live. It is `role="dialog"` with `aria-modal`, Esc closes it, focus moves in on open and back to Filters on close, and its contents render only while open. |
| Views | `UI/Reports.razor`, `UI/ReportSaveViewDialog.razor` | One View menu: Built-in, Saved ACRS reports, My views, Save current view. Switching asks first when filters are applied. Saving an existing name warns and says Replace. The saved-view JSON shape and path are unchanged. |
| Layout | `UI/ReportLayoutDialog.razor`, `UI/ReportLayout.cs` | Columns and Group rows by, applied on Apply. The Excel width is labelled as export-only. `ReportBuilder.razor` was removed. |
| Export | `UI/ReportGrid.razor` | One menu (CSV, Excel), stating that all filtered rows and columns are exported. |
| Request editor | `UI/RequestEditorDialog.razor`, `UI/RequestActions.razor` | 600 px (`MaxWidth.Small`), with a steady two-column grid (request fields, then people) and a three-line description. Full screen on phone-sized windows. |

### Verified (Windows, DevHost on sample data in headless Edge, 2026-12-21)
- **Toolbar and grid.** Exactly the five toolbar actions, no old controls, 25 rows. The first row now starts at 312 px at 1440 (was 420).
- **Filter sheet.** Filters apply live (160 to 60 rows). Esc closes the sheet and focus returns to Filters. The sheet is labelled "Filters".
- **Applied filters.** Chips for search and date presets, with the badge reading "Filters, 2 applied". Removing the search chip empties the search box, and Clear all clears everything.
- **View menu.** "Keep my filters" keeps them; "Switch view" switches and clears them. Saving a view lists it under My views, and saving the same name again warns with the existing name.
- **Layout.** Grouping by Status groups the grid; Cancel discards changes.
- **Export and Summary.** The Export menu shows its caption, and the Summary caption names the view.
- **Phones.** At 390 and 320 px there is no horizontal scroll and the sheet is full width.
- **Errors.** No console errors.
- **axe-core 4.14.1** (WCAG 2.2 AA plus best practice): no violations with the sheet open at 1440, 390 and 320 px.
  - The default view has one remaining best-practice `region` warning, for MudBlazor popover content rendered at body level while a menu is open.
- **Unit tests.** `dotnet test tests/Checks`: 289 passed, 20 skipped and 1 failed. The failure is `AppVersionTests.DevHostCarriesVersionFromDesktopProject`: it reads `DevHost/bin/Debug/net11.0/DevHost.dll`, which on this PC is a stale 13:27 build held open by a running DevHost. It is unrelated to this change.

### Verified afterwards (Windows, 2026-12-21, a58095f)
- **Break suite.** `tests/break/run-break.mjs` drives the View menu and the filter sheet instead of the two removed selects. Every case ran with 0 FAIL, and the 13 WARNs match the Linux baseline. When the field catalog is unusable, the page shows only its notice and these steps are skipped.
- **a11y suite.** 0 of 54 view checks failing, with best-practice `region` warnings only.
- **Installed MSIX.** 1.1.7.1 carries the redesign. Results shows Filters, View: All requests, Layout and Export, rows load, and no error snackbar appears.

### Not verified
- Screen readers (Narrator, NVDA) on the filter sheet and the View menu.
## 15. Setup and uninstall (after 1.1.8.1)

### Why
- Nothing set up the Local SQL sandbox. The Connections option appeared only if `sandbox.json` existed, and nothing in the repo wrote it, so a second developer could not get one.
- The Diagnostics GitHub row only checked that a repository was typed in, not that the user was signed in.
- The email link templates could only be set by editing `notifications.json` by hand.
- There was no uninstall guidance beyond Settings > Apps, and the installer checked no prerequisites.

### What changed
| Change | Files |
|---|---|
| **Create local sandbox.** This button on Connections appears in the desktop app while no `sandbox.json` exists. It creates two new LocalDB databases with fresh names (`EwcrSqlAcrs_<32 hex>`, `EwcrSqlErnie_<32 hex>`) from the four scripts, now embedded in `Core.dll`. It checks the row counts, builds a local Git repository for code evidence when Git is installed, and then writes `sandbox.json` atomically. It refuses if `sandbox.json` exists, if the server is not `(localdb)\MSSQLLocalDB`, or if a generated name already exists. The scripts' own `DROP DATABASE` batches are skipped. On failure it drops only the databases it created in that run, by name, and writes no `sandbox.json`. | `Core/SandboxProvisioner.cs`, `Core/SandboxGit.cs`, `Core/Core.csproj`, `UI/ConnectionEditor.razor` |
| **Setup check in Diagnostics.** The panel lists:<br>• Git for Windows and the GitHub CLI, with their versions.<br>• SQL Server Express LocalDB (`SqlLocalDB.exe`).<br>• Classic Outlook, from its registry ProgID; it never starts Outlook.<br>• The data folder and `sandbox.json`.<br>• The email link templates.<br>Each row shows its status in text and a one-line fix. **Check sign-in** makes one authenticated GitHub request through the same credential logic as code evidence, and the token is never shown. DevHost shows "Not checked" for the desktop-only probes. | `Core/SetupCheck.cs`, `Core/GitHubEvidence.cs` (`CheckSignInAsync`), `UI/SetupPanel.razor`, `UI/ConnectionHealth.cs`, `Desktop/OutlookProbe.cs`, `Desktop/Platforms/Windows/App.xaml.cs` |
| **Email links.** These are on Profile > Workbench settings, as two fields for the ACRS and Workbench links. They are validated as `https://` with `{id}` outside the host part, and an empty field leaves the link out. A live preview shows the link for EWCR 90001, and **Save links** saves both. Saving merges into the existing JSON and keeps unknown properties. A file that is not valid JSON is copied to `notifications.json.invalid` before it is replaced. | `UI/Email/NotificationSettings.razor`, `Core/Notifications/NotificationOptions.cs`, `Core/Notifications/NotificationText.cs` |
| **Uninstall script.** `Uninstall-Workbench.ps1` removes the package and keeps data by default. `-RemoveData` first zips both data folders to `Documents\EWCR-backups`. `-RemoveCertificate` removes the signing certificate from Trusted People, elevating for that step only. `-Portable <folder>` deletes a portable folder only if it holds `Ewcr.Workbench.exe`. The script never drops databases: it lists the sandbox databases and the command to remove them by hand. It also never ends the app; it asks the user to close it. Build-Installer copies the script to the output folder and the share. | `packaging/Uninstall-Workbench.ps1`, `packaging/Build-Installer.ps1` |
| **Installer prerequisite warnings.** After installing, the installer warns, without blocking, about Git for Windows, LocalDB, classic Outlook and GitHub sign-in. Each warning says what the item is needed for and how to fix it. | `packaging/Install-Workbench.ps1` |
| **Docs.** `INSTALL.md` has a first-time setup checklist (what is automatic and what is manual, and what to ask the team for) and an Uninstall section (what is kept, how to remove each item, the portable ZIP). | `docs/INSTALL.md` |
| **Small fixes.** The Connections text now says GitHub uses Git Credential Manager first, then the GitHub CLI. The Connections section headings are `h2`, fixing axe `heading-order`. The desktop page has a `<title>`, fixing axe `document-title`. | `UI/ConnectionEditor.razor`, `Desktop/wwwroot/index.html` |

### Verified (Windows, 2026-12-21)
- **Unit tests.** `dotnet test tests/Checks`: 360 passed, 21 skipped, 1 failed (the known stale-DLL `AppVersionTests` check). That includes the new `SandboxProvisionerTests`, `SetupCheckTests` and `NotificationLinkSettingsTests`.
- **Sandbox integration test.** It is opt-in through `WORKBENCH_SQL_TEST=1` and `WORKBENCH_SQL_ISOLATED=1`. It provisioned `EwcrTest_*` databases into a temp data folder, checked that a second run refuses, and dropped only its own names. `sys.databases` with creation dates was identical before and after, and the real `sandbox.json` was untouched.
- **Desktop build with an empty data folder (`EWCR_DATA`).** Connections shows the sandbox explanation and **Create local sandbox**. It was not clicked, so no `EwcrSql*` databases were created on this PC. Setup check found Git 2.56.1, gh 2.106.0, `SqlLocalDB.exe` (SQL Server 170) and classic Outlook. axe found no violations on Connections or Diagnostics after the two fixes above.
- **DevHost at 1440, 390 and 320 px.** Diagnostics and Profile have no horizontal scroll. Check sign-in reported "Signed in". An invalid ACRS link shows "Must start with https://" inline and disables **Save links**.
- **a11y suite.** 54 of 54 DevHost view checks pass (best-practice `region` warnings only).
- **Break suite.** The full run completed for the first time without a hang (184 cases in about 45 minutes, with per-case limits). It found a real crash that already existed: a saved ACRS report definition listing a field twice (`rd-def-dupfield`, `rd-def-long20k`, `rd-def-type-unknown`) gave two grid columns with the same `@key`, which ended the Blazor circuit. The earlier runs missed it because the View-menu step gave up before the menu items loaded. Columns from definitions, saved views and the Layout dialog now keep each field once, case-insensitively (`ReportColumns.DistinctFields`, `ReportColumnsTests`), sorts likewise, and Reports warns "Field listed more than once". After the fix, all 28 `rd-*` cases pass. The full run otherwise gave 168 PASS and the 13 baseline WARNs.
- **Uninstall script.** All three packaging scripts parse with 0 errors. `Uninstall-Workbench.ps1 -RemoveData -WhatIf` changed nothing, and the installed 1.1.8.1 and the data folders were unchanged.

### Not verified
- **Create local sandbox** run from the UI against LocalDB. The same code path ran in the integration test with `EwcrTest_*` names.
- A real uninstall, `-RemoveCertificate` (it needs UAC), and the installer warnings on a PC that is missing the prerequisites. These belong to the second-PC check.
