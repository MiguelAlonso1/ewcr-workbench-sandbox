# EWCR Developer Workbench · Windows preview

**Start here for production integration** with the [agent handoff](docs/PRODUCTION-HANDOFF.md). It covers the tested baseline, setup, SQL validation, release checks and outstanding work. The [review guide](docs/REVIEW-mudblazor-refactor.md) covers design decisions and the full test plan.

**New PC or external agent?** This repository is public. A normal clone checks out `mudblazor-refactor`, the default branch containing the application.

```powershell
git clone https://github.com/MiguelAlonso1/ewcr-workbench-sandbox.git
cd ewcr-workbench-sandbox
git branch --show-current
git ls-files --error-unmatch EWCR.slnx Desktop/Desktop.csproj docs/PRODUCTION-HANDOFF.md
```

If an older clone shows only a README, [switch the existing checkout](docs/PRODUCTION-HANDOFF.md#existing-clones-on-main). For a read-only agent, open the [plain-text handoff](https://raw.githubusercontent.com/MiguelAlonso1/ewcr-workbench-sandbox/mudblazor-refactor/docs/PRODUCTION-HANDOFF.md).

Install it on Windows 11 from the signed MSIX package: run `Install-Workbench.ps1` from the team share, or double-click the `.msix`. [docs/INSTALL.md](docs/INSTALL.md) covers building the installer, signing, automatic updates and how the app signs in with each developer's Windows account. A portable zip (`Build-Installer.ps1 -Zip`) is still available: extract it to a writable folder and launch Ewcr.Workbench.exe.

Dashboard shows open requests with a current assignment for your ACRS account. The sample maps the Windows profile to Test Developer. The sample has ten active requests, including six as programmer. Choose Programmer only to limit the queue to coding assignments. Associated with me includes past roles. Saved ACRS layouts follow their own assignment rules.

Use the navigation button to toggle the drawer in normal or fullscreen mode. Expand a grid row for additional fields. Reports supports EWCR, developer, status and target date filters, metrics, pie and bar charts, saved views and CSV or Excel export. Export includes expanded fields even when the grid is collapsed.

Open a request and use Add files to attach up to ten files per selection, 20 MB each. Attachments are private to the local Windows user and separated by source and request ID under %LOCALAPPDATA%\EWCR\attachments. Use Save attachment for a separate copy. Search includes a separate 20500 illustration based on the specification. F11 toggles fullscreen. Escape exits. Diagnostics can simulate an ACRS outage and show cached results. Retry clears the simulation.

## Docs

- [Install, update and uninstall](docs/INSTALL.md)
- [Contributing](CONTRIBUTING.md)
- [Release process](docs/RELEASE.md)
- [Testing on Windows](docs/TESTING-WINDOWS.md)
- [Windows handoff](docs/WINDOWS-HANDOFF.md)
- [Review guide](docs/REVIEW-mudblazor-refactor.md)
- [Changelog](CHANGELOG.md)

## Development

Install .NET SDK 11.0.101 and the maui-windows workload. Open EWCR.slnx or run these commands from this folder.

```powershell
dotnet test tests/Checks
dotnet run --project DevHost
dotnet run --project Desktop
dotnet publish Desktop -c Release -o ../publish
```

DevHost listens on http://127.0.0.1:5287. The desktop host embeds the same UI directly. Tests use the JSON under tests/fixtures. The SQL and generator scripts are supplied reference materials and are unnecessary to run the preview.

## Connections and profile

The Windows desktop host saves settings and the personal profile under %LOCALAPPDATA%\EWCR for the current Windows user. A new PC defaults to the December 18, 2026 sample files. Profile accepts JPG, PNG and WebP uploads up to 5 MB. ACRS tblUsers and ERNIE tblUserNew supply the work identity for the selected data source.

On the configured development PC, Local SQL sandbox uses two separate seeded LocalDB databases, the mock work login and a generated Git clone. EWCR 90004 has a merged commit, 90005 has branch-only evidence and 90012 matches the GitHub sandbox pull request. The public GitHub sandbox contains the synthetic Git history plus review steps for 90021 and 90020. The local clone contains those commits under GitHub tracking refs. GitHub links in the local checkout section use the resolved commit SHA. A search link is available when the repository cannot confirm the SHA. The tracker uses recorded data in sandbox mode. Choose Sample files to inspect the separate 20500 illustration.

To connect to work servers, open Connections, select SQL Server and enter the ACRS and ERNIE servers and databases. The app uses Windows integrated authentication as the signed-in developer and encrypted SQL connections. Reads are fixed SELECT queries with read-only application intent; the request tables load into memory at refresh. Writes happen only when editing is switched on (see below). Production schemas, volumes, permissions and identity mapping need validation in the work environment.

Enter the local checkout root and GitHub owner/repository to check code when opening a request. Local Git reads existing refs including origin/master. GitHub uses the developer's own sign-in: first Git Credential Manager (Git for Windows, stored in Windows Credential Manager), then the GitHub CLI. The app never prompts; run `git credential-manager github login` once if the panel says you are not signed in. The panel names the exact problem: no Git or GitHub CLI, signed out, expired token (401), SSO not authorized (403), rate limited, or no access (404). Nothing is ever written to GitHub. Opening details loads matching EWCR/<number>- branches, reviews, comments and checks. Findings in connected mode reflect requests viewed since refresh.

## Version and updates

The running version (from the installed package, or from the build for portable and development copies) is shown at the foot of the drawer, in Diagnostics and in About. About also shows the build number, Git commit and build date, and has **Check for updates**, which compares with the team share's `.appinstaller`. Recently viewed combines ACRS's own list with requests opened in the Workbench, which are kept per user on this PC.

## LocalDB sandbox

The installed app and the portable build share the same LocalDB sandbox. For a `(localdb)\…` server the Workbench asks SqlLocalDB (run outside the package) for the instance's current pipe, starts the instance if it has stopped, and retries briefly. It never creates, stops or deletes an instance. Problems show once, with details and recovery steps in Diagnostics. Not yet verified on Windows; see [docs/WINDOWS-HANDOFF.md](docs/WINDOWS-HANDOFF.md#localdb-checks-for-116).

## Editing and email notifications

Editing is off by default. The Editing switch in the app bar turns on create, edit and delete for EWCR requests.
- **Safeguards.** In Live mode, every new server or database needs a fresh confirmation, and editing never turns itself back on after a restart. Saves use optimistic concurrency on `lastUpdGMT`: a change by someone else is reported as a conflict, not overwritten. Delete is permanent; a local safety copy and an audit line, holding names only and no field values, are kept under %LOCALAPPDATA%\EWCR.
- **Sample mode.** Edits go to a local overlay. Each save is committed as one journaled unit.
- **Email.** After a save, the people on the request are offered an Outlook email (classic Outlook, sent as you), with a preview first. In SQL modes their addresses are read from ACRS at send time and are not shown in the preview.

## Verification

The standard test suite requires Git and PowerShell 7. Set WORKBENCH_GITHUB_LIVE_SMOKE to 1 to include authenticated personal repository checks. For isolated SQL validation set `WORKBENCH_SQL_ISOLATED=1` and run `dotnet run --project tests/SqlChecks`. It creates, seeds and drops its own `EwcrTest_*` databases and never touches your sandbox (see `tests/SqlChecks/README.md`). Without that variable it reads sandbox.json from the local EWCR settings folder. Local settings, the portrait and WebView cache stay outside the distribution.

| Suite | Command | What it covers |
|---|---|---|
| Unit and integration | `dotnet test tests/Checks` | Data layer, writers, concurrency, notifications, edit mode, attachments. Environment-gated SQL and GitHub checks report as Skipped. |
| Accessibility (WCAG 2.2 AA) | `cd tests/a11y; npm ci; cd ../..; node tests/a11y/run-a11y.mjs` | axe-core plus reflow, non-text contrast, text spacing and focus. 14 views, light and dark, 1280 and 320 px. See [tests/a11y/README.md](tests/a11y/README.md). |
| Break (bad data) | `node tests/break/run-break.mjs --bin DevHost/bin/Debug/net11.0 --port 5305 --label review --json review.json` | 183 mutations of the sample data, with every page driven in a browser. See [tests/break/BREAK-TESTS.md](tests/break/BREAK-TESTS.md). |

The browser suites need Node and Playwright with Chromium, plus a built DevHost (`dotnet build DevHost`). Reviewers start from [docs/REVIEW-mudblazor-refactor.md](docs/REVIEW-mudblazor-refactor.md).

`packaging/Build-Installer.ps1` signs the package, with a company certificate or a self-signed one for a pilot. Production access and installation on a second PC are unverified.
