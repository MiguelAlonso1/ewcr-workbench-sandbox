# EWCR Developer Workbench · Windows preview

Install it on Windows 11 from the signed MSIX package: run `Install-Workbench.ps1` from the team share, or double-click the `.msix`. [docs/INSTALL.md](docs/INSTALL.md) covers building the installer, signing, automatic updates and how the app signs in with each developer's Windows account. A portable zip (`Build-Installer.ps1 -Zip`) is still available: extract it to a writable folder and launch Ewcr.Workbench.exe.

Dashboard shows open requests with a current assignment for your ACRS account. The sample maps the Windows profile to Test Developer. The sample has ten active requests, including six as programmer. Choose Programmer only to limit the queue to coding assignments. Associated with me includes past roles. Saved ACRS layouts follow their own assignment rules.

Use the navigation button to toggle the drawer in normal or fullscreen mode. Expand a grid row for additional fields. Reports supports EWCR, developer, status and target date filters, metrics, pie and bar charts, saved views and CSV or Excel export. Export includes expanded fields even when the grid is collapsed.

Open a request and use Add files to attach up to ten files per selection, 20 MB each. Attachments are private to the local Windows user and separated by source and request ID under %LOCALAPPDATA%\EWCR\attachments. Use Save attachment for a separate copy. Search includes a separate 20500 illustration based on the specification. F11 toggles fullscreen. Escape exits. Diagnostics can simulate an ACRS outage and show cached results. Retry clears the simulation.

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

On the configured development PC, Local SQL sandbox uses two separate seeded LocalDB databases, the mock work login and a generated Git clone. EWCR 90004 has a merged commit, 90005 has branch-only evidence and 90012 matches the private GitHub sandbox pull request. The private GitHub sandbox contains the synthetic Git history plus review steps for 90021 and 90020. The local clone contains those commits under GitHub tracking refs. GitHub links in the local checkout section use the resolved commit SHA. A search link is available when the repository cannot confirm the SHA. The tracker uses recorded data in sandbox mode. Choose Sample files to inspect the separate 20500 illustration.

To connect to work servers, open Connections, select SQL Server and enter the ACRS and ERNIE servers and databases. The app uses Windows integrated authentication, encrypted SQL connections, fixed SELECT queries and read-only application intent. It loads the request tables into memory at refresh. Production schemas, volumes, permissions and identity mapping need validation in the work environment.

Enter the local checkout root and GitHub owner/repository to check code when opening a request. Local Git reads existing refs including origin/master. GitHub uses the GitHub CLI account signed in to github.com. Opening details loads matching EWCR/<number>- branches, reviews, comments and checks. Findings in connected mode reflect requests viewed since refresh.

## Verification

The standard test suite requires Git and PowerShell 7. Set WORKBENCH_GITHUB_LIVE_SMOKE to 1 to include authenticated personal repository checks. Run `dotnet run --project tests/SqlChecks` on the provisioned development PC for isolated SQL validation. The test runner reads sandbox.json from the local EWCR settings folder. Local settings, the portrait and WebView cache stay outside the distribution.

`packaging/Build-Installer.ps1` signs the package, with a company certificate or a self-signed one for a pilot. Production access and installation on a second PC are unverified.
