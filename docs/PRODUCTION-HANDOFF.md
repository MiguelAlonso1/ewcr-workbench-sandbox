# EWCR Developer Workbench • Production integration handoff

**Start with [mudblazor-refactor](https://github.com/MiguelAlonso1/ewcr-workbench-sandbox/tree/mudblazor-refactor).** The tested application baseline is [bf2a1a4](https://github.com/MiguelAlonso1/ewcr-workbench-sandbox/commit/bf2a1a4a8c8478000ccc3059263e2311667c615f). The pilot is ready for integration work. Production data, write compatibility, enterprise sign-in and rollout still need owner validation.

| What you are running | How to recognize it |
|---|---|
| Installed Windows pilot | MSIX 1.1.9.1 from the team share. Check **About** for the actual commit and feed. |
| Source at the tested commit | Version 1.1.9, build 1, commit `bf2a1a4`. Includes unreleased Feedback, What's new, GitHub release support and CI. |
| DevHost | Browser test host for the shared UI. Windows integration and installation checks require Desktop. |

The default branch is `mudblazor-refactor`. The legacy `main` branch contains only the initial README. For a reproducible checkout, run `git switch --detach bf2a1a4` after cloning. For new work, start from the reviewed development branch in the approved repository. See [contributing](../CONTRIBUTING.md). The same version number can identify different code. Record the **commit, distribution and data mode** with each finding. [Changes by version](../CHANGELOG.md) and [Windows pilot results](WINDOWS-HANDOFF.md) distinguish prior installs from this source check. The product specification is external. Obtain the current approved copy privately.

### Existing clones on main

GitHub's default branch affects new clones. An older checkout stays on its current branch. From the repository root, check `git status --short` and preserve any local edits before switching. If the clone tracks only `main`, first run `git remote set-branches --add origin mudblazor-refactor`.

```powershell
git fetch origin
git remote set-head origin --auto
git switch mudblazor-refactor
git pull --ff-only origin mudblazor-refactor
git ls-files --error-unmatch EWCR.slnx Desktop/Desktop.csproj docs/PRODUCTION-HANDOFF.md
```

The last command should print all three paths. Continue with the .NET commands below. For a fresh clone, start with the next section.

## 1. Run the tested code

Use Windows 11 x64, Git, PowerShell 7 and the [.NET SDK pinned in global.json](../global.json) with the MAUI Windows workload. Use a fresh directory to avoid stale assemblies or locks from another running DevHost.

```powershell
git clone https://github.com/MiguelAlonso1/ewcr-workbench-sandbox.git
cd ewcr-workbench-sandbox
git status -sb
git rev-parse HEAD
dotnet --version
dotnet workload install maui-windows
dotnet build DevHost
dotnet test tests/Checks
dotnet publish Desktop -c Release -p:WindowsPackageType=None -o ./artifacts/review
```

For an isolated first run, open PowerShell at the repo root. The following override applies to that shell and its child processes. Keep the test directory outside Git.

```powershell
$env:EWCR_DATA = Join-Path $env:TEMP ("EWCR-review-" + [guid]::NewGuid().ToString("N"))
./artifacts/review/Ewcr.Workbench.exe
```

For the browser version, run `dotnet run --project DevHost` from the repo root and open [localhost](http://127.0.0.1:5287). If busy, set `$env:WORKBENCH_URL = "http://127.0.0.1:5297"` first and open that URL. Leave other running hosts alone.

**Missing profile picture?** A fresh `EWCR_DATA` has its own empty profile. Close the test copy and use Start → EWCR Developer Workbench to return to the installed profile. For a normal portable run, use a fresh shell with the override unset. Maximize the window and expand the drawer to see the profile at the bottom. Profile → Upload picture accepts PNG, JPEG and WebP up to 5 MB. Personal images and settings stay on the user's PC.

## 2. Understand the application

| Area | Implementation and behavior |
|---|---|
| Windows and UI | [Desktop](../Desktop) hosts a .NET MAUI Blazor Hybrid WebView2 app. [UI](../UI) uses MudBlazor 9.16.0 and scoped styles. Fullscreen, collapsible navigation, responsive grids, expandable details and search highlighting are implemented. |
| Requests | Dashboard limits current work to the assigned account. Associated with me includes past roles. All items is broader. Check Overview, Git & GitHub, Timeline and Attachments. Profile includes ACRS and ERNIE account data. |
| Reports | Results has a filter sheet, chips, saved views, layout, CSV and Excel. Summary follows filters. Duplicate fields are deduplicated. Check large datasets separately. |
| Files | Browse or drop up to ten files per selection, 20 MB each. Local attachments are scoped by source and request. Windows native drop and DPI support were fixed. A shared attachment service would be separate work. |
| Reliability | [Core](../Core) handles data sources, editing and evidence. LocalDB resolves the current pipe through SqlLocalDB outside the package. Retry rereads saved settings. Diagnostics reports source failures and prerequisites. Keep the package exclusions and native drop settings. |
| Notifications | Profile → Workbench settings → Email links accepts approved HTTPS templates containing `{id}`. Check recipient selection with test accounts. Classic Outlook handles sending. Inspect the local outbox for saved `.eml` files when sending is unavailable. |
| Developer tooling | About shows build and update details. Source includes What's new and Send feedback. **Send creates a public GitHub issue.** Free text can contain sensitive information. Use synthetic examples, review the preview and do not submit test issues. |

## 3. Connect the real systems

This repository is public. Use the organization's approved private workspace for production configuration and any proprietary changes. Keep credentials, real records, schema output, internal addresses, screenshots, certificate material and database exports out of public commits, issues and CI logs.

1. **Request inputs privately.** Obtain the approved ACRS and ERNIE server and database names, Windows access groups, trusted SQL certificates, identity mapping, expected reference requests and report totals, Git clone paths, repository access, SSO requirements, link templates, mail routing and retention policy. Use sanitized fixtures for tests.
2. **Establish the baseline.** Start in Sample files. On a clean practice PC with SQL Server Express LocalDB, Connections → Create local sandbox provisions mock databases and a Git example. Skip this on a machine that already has a sandbox. Never reset a user's data to make fixture comparisons pass.
3. **Validate reads first.** Use a Windows identity limited to SELECT. Connections → SQL Server → enter both server/database pairs → Connect and save. Leave Editing off. Validate both sources and the mapped user in Diagnostics. Compare assigned roles, status, dates, history, user preferences, report totals and a known EWCR against the source systems. Confirm planned outage and Retry behavior in staging. Preserve encrypted integrated authentication and explicit failure reporting. SQL read intent alone is insufficient for access control.
4. **Review the code contracts.** Start with [Connections](../UI/Connections.cs), [SQL source queries](../Core/SqlSources.cs), [the writer](../Core/SqlRequestWriter.cs), [contracts](../tests/fixtures/contracts/assumptions.md) and [schema verification](../tools/schema/README.md). Check SQL types, nullability, keys, permissions, time zones and expected volume. The current refresh loads request tables into memory.
5. **Resolve W3 before any live edit.** Have the database owner review and run the [read-only schema script](../tools/schema/verify-acrs-write-schema.sql) privately. Section 7 includes counts and maxima. Compare with [writer assumptions](../tools/schema/writer-assumptions.json), especially milestone and history columns, lengths, sequence allocation, constraints and triggers. Reconcile code, contracts and tests. W1 specifies hard deletion with a local recovery copy. W2 uses locked MAX+1 numbering. Reconfirm both with the owner. Exercise create, edit, stale-update rejection, simultaneous creates, history, milestones, deletion and recovery on disposable staging data. Require owner approval and a recovery plan before granting write access. The app relies on the owner to enforce this rollout decision.
6. **Configure evidence and mail.** In Connections set the local checkout and GitHub `owner/repository`. Use Git Credential Manager or `gh auth login` and organization SSO. Diagnostics → Check sign-in makes an authenticated request. Verify a known branch, commit URL and PR. Test Outlook with a controlled mailbox before enabling real delivery.

## 4. Install, update and remove

- **Install** from an approved signed package bundle. Verify its publisher with the owner. Run `.\Install-Workbench.ps1` from the distribution folder, or open `EWCR-Workbench.appinstaller` once the signer is trusted. Trusting a pilot certificate may require administrator approval. A bare MSIX does not establish the same update feed. Launch from Start. Leave WindowsApps permissions alone.
- **Portable** users extract the entire ZIP to a writable folder, then run `Ewcr.Workbench.exe`. Replace the full extracted folder for an upgrade. The portable copy and installed app normally share user data.
- **Before upgrades** close the app, back up `%LOCALAPPDATA%\EWCR` and `%LOCALAPPDATA%\EwcrWorkbench` privately, and arrange separate database backups. The local folders do not back up SQL Server.
- **Update** using About → Check for updates and reopen the app to accept the Windows prompt. Verify the version, commit, feed, profile and previously saved data. A Git push alone does not update an installation.
- **Release owners** follow [RELEASE.md](RELEASE.md). Increase `ApplicationDisplayVersion`, move the release notes out of Unreleased, use the approved signing identity and publish the package before switching feeds. The installed pilot uses a share. The first GitHub release, signing workflow, redirect handling and migration from the share still need testing. Do not tag, merge to main or switch feeds as part of onboarding.
- **Uninstall** via Settings → Apps → Installed apps → EWCR Developer Workbench, or close the app and preview `.\Uninstall-Workbench.ps1 -WhatIf` before running the script without switches. Default removal retains user data. Optional data, portable-folder and certificate removal are separate decisions. The script does not drop databases. See [installation and recovery details](INSTALL.md).

```powershell
$pkg = Get-AppxPackage com.ewcr.workbench
$pkg | Select-Object Version, Status
Get-AppxPackageAutoUpdateSettings -PackageFamilyName $pkg.PackageFamilyName |
    Select-Object Version, CheckForUpdatesOnLaunch, LastCheckedForUpdates
```

## 5. Test and sign off

Follow [Windows test procedures](TESTING-WINDOWS.md) for the browser and desktop suites. Use a disposable test shell with `EWCR_DATA` set as above and no inherited SQL credentials. Run this block only on a test PC with LocalDB.

```powershell
$env:WORKBENCH_SQL_SERVER = '(localdb)\MSSQLLocalDB'
$env:WORKBENCH_SQL_ISOLATED = '1'
$env:WORKBENCH_SQL_TEST = '1'
dotnet run --project tests/SqlChecks
dotnet test tests/Checks --filter "FullyQualifiedName~SqlWriteTests|FullyQualifiedName~SandboxProvisionerTests"
```

Only the isolated fixture may create and drop its own `EwcrTest_*` databases. Compare the database inventory before and after. Do not end SQL Server processes. Check the desktop profile, request filters, attachment isolation and persistence, summary totals, export contents, editing safeguards, diagnostics and update path. Use the [Windows evidence](WINDOWS-HANDOFF.md) and [review guide sections 13–15](REVIEW-mudblazor-refactor.md) for earlier tests.

## 6. Verification of bf2a1a4 on Windows 11

Run date 2026-12-22 UTC. Clean worktree, .NET 11.0.101, Edge Chromium, separate test profile. [GitHub CI](https://github.com/MiguelAlonso1/ewcr-workbench-sandbox/actions/runs/50940975780) also passed both jobs. The accessibility job is non-blocking.

| Area | Observed result |
|---|---|
| Build and packaging | DevHost built with zero warnings and errors. Release Desktop published. The local MSIX signature was valid. The portable ZIP contained 544 entries including the executable. Optional symbol packaging warned that mspdbcmf.exe was missing. No installation or release of this candidate. |
| Default tests | 405 passed, 21 skipped, zero failed. The version check passed after a fresh Debug DevHost build. Skips included 17 Bash-based GitHub helper scenarios and four opt-in integrations. |
| Opt-in tests | All 12 SQL comparisons passed. All 23 tests selected by the SQL write and sandbox provisioner filter passed, including the gated cases. User database names, creation times and aggregate sizes matched before and after. No test databases remained. The authenticated GitHub read test also passed separately. Counts overlap with the default run. |
| Accessibility | [54 views](verification/2026-12-22-accessibility.md) with zero failures. Two landmark warnings on All items at 320 px, one per theme. |
| Bad data | [184 unique cases](verification/2026-12-22-bad-data.csv) across eight runs. 171 passed, 13 expected warnings for unusable request data, zero failed. Each clean baseline passed and each runner completed cleanup. |
| Portable desktop | About showed the expected commit. Sample dashboard showed 10 current assignments. All items moved from 160 to 119 to 18 with system and status filters, then back to 160 after clearing. Reports returned EWCR 90012 alone, offered CSV and Excel, and Summary returned to 160 after clearing. File upload, reopen and removal passed. A PNG profile photo persisted across navigation and could be removed. Drawer toggle, Connections, Diagnostics and feedback preview opened. No issue, email or production request was sent. |
| Installed pilot | Confirmed 1.1.9.1, launch checks enabled and file-based feed. Opened successfully in Local SQL mock mode with the saved portrait and populated assignment grid. Installed data can differ from pristine sample counts. |

**Remaining acceptance work.** Complete W3 and read-only owner reconciliation first. Exercise organization SSO, staging email, export contents with realistic volumes and the Reports View menu at 6,400 rows. Check Narrator or NVDA, high contrast, 400% zoom, Explorer drops across mixed DPI monitors and a second standard-user PC. Validate the first GitHub release, automatic background update, migration from the share and actual uninstall with retention on that test PC. Do not use production records as public test evidence.
