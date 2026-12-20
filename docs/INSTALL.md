# Installing the EWCR Developer Workbench on Windows 11

The Workbench ships as an **MSIX package**, the Windows 11 app package format. The .NET SDK builds it directly, with no third-party installer tool or licence. An MSIX install gives each developer:

- a Start menu entry and taskbar icon;
- an uninstall entry in **Settings > Apps**;
- in-place upgrades;
- per-user installation that needs no administrator rights once the signing certificate is trusted.

.NET and the Windows App SDK are inside the package, and Windows 11 already includes WebView2, so nothing else needs to be installed.

## Who signs in where

The app has no passwords or shared accounts of its own. It runs as the developer who is signed in to Windows and reuses that person's existing access.

| System | How the app authenticates | What each developer needs |
|---|---|---|
| ACRS and ERNIE (SQL Server) | Windows authentication (Integrated Security, Kerberos/NTLM) as `DOMAIN\user`. Connections are encrypted. Reads use a read-only intent. | The same SQL Server access they already use with ACRS. |
| GitHub (`cvs-legacy-source-code`) | The developer's own GitHub sign-in. The app first asks **Git Credential Manager** (part of Git for Windows), which keeps the token in **Windows Credential Manager**; this is the same credential `git push` uses. It then falls back to the GitHub CLI (`gh auth token`). The app never shows a sign-in prompt; if no sign-in is found, the evidence panel says so. A credential helper that does not answer within 15 seconds is stopped and the GitHub CLI is tried. | Git for Windows, signed in once to github.com (`git credential-manager github login`, or any `git push` that triggers the browser sign-in). If the organization uses SSO, the token must also be authorized for it. |
| Local repositories (ERNIE Web and submodules) | The `git` command line on the developer's own clones. | Their usual clones. |
| Outlook notifications | Classic Outlook on the same PC, as that user. | Classic Outlook (the new Outlook has no automation support). |

GitHub accounts are separate from Windows accounts, so there is no Windows-only sign-in for GitHub. Windows Credential Manager is where Windows keeps that GitHub sign-in.

## Building the installer (maintainer, on a Windows PC)

Prerequisites: the .NET 11 SDK with the MAUI workload (`dotnet workload install maui-windows`).

```powershell
cd ewcr-workbench-sandbox
git pull

# Pilot: self-signed certificate (created once in your certificate store), published to a team share with auto-update.
.\packaging\Build-Installer.ps1 -SelfSigned -ShareFolder \\fileserver\team\EWCR-Workbench

# Wider rollout: a code-signing certificate from the company PKI, already trusted by managed PCs.
.\packaging\Build-Installer.ps1 -CertificateThumbprint <thumbprint> -Version 1.2.0 -ShareFolder \\fileserver\team\EWCR-Workbench
```

The output goes to `artifacts\installer\`, and to the share when one is given:

| File | Purpose |
|---|---|
| `Ewcr.Workbench_<version>_x64.msix` | The signed package. |
| `EWCR-Workbench.appinstaller` | Present only with `-ShareFolder`. Installing from it turns on automatic updates: at each launch the app checks the share and offers the newer version. |
| `EWCR-Workbench-signing.cer` | The public certificate. Only needed on PCs that don't trust the signer yet. |
| `Install-Workbench.ps1` | Installs or updates the app for developers. |
| `Ewcr.Workbench_<version>_portable_x64.zip` | Present only with `-Zip`. The unpackaged folder build, for running without installing. |

For every release, raise `-Version`, because Windows only upgrades to a higher version. Keep the same certificate, because a package signed by a different publisher is treated as a different app. The first run of the script writes the certificate subject into `Desktop\Platforms\Windows\Package.appxmanifest`; commit that change.

**Choosing a certificate.**
- **A company code-signing certificate** is the way to share widely: developers just double-click the package.
- **A self-signed certificate** works for a pilot, but each PC must trust its `.cer` once, which needs administrator rights. If company policy blocks sideloaded apps or local certificate imports, ask IT to sign the package or to deploy the MSIX through Intune or Configuration Manager; both deploy MSIX directly.

## Language resources

The Windows build keeps US English WinUI resources and uses the default English strings for MAUI and SQL Client. To retain all dependency translations, set `$env:IncludeAllLanguages = "true"` in the build shell before packaging. Use a fresh output folder when comparing builds. Windows manages the installed package directories.

## Verifying an upgrade

The [Windows pilot](WINDOWS-HANDOFF.md) installed 1.1.1.1 from a machine-name UNC share and upgraded to 1.1.2.1. The file-drop fix subsequently upgraded the pilot to 1.1.3.1. The English-only package is 1.1.4.1. A local pilot, 1.1.5.1, added experimental LocalDB virtualization exclusions that are not in the repository. This branch builds 1.1.6, which shares the LocalDB sandbox between the installed app and the portable build (see the [Windows handoff](WINDOWS-HANDOFF.md#localdb-checks-for-116); not yet verified on Windows). For another upgrade choose a higher three-part version, such as `1.1.7`. Use the same publisher and feed. Keep the share available. The pilot failed with 0x80070003 using the localhost alias, then succeeded with the computer name. Use a normal team share with read access for testers.

1. Install the baseline through the share's `.appinstaller` to register the feed. Close the app.
2. Publish the next version with the same `-ShareFolder`. The build refreshes the MAUI manifest and rejects a package whose first three version components differ from the requested version.
3. Launch from Start and choose **Finish Updating** when offered. Check both the installed version and the registered update location.

```powershell
$pkg = Get-AppxPackage com.ewcr.workbench
$pkg | Select-Object Version, Status
Get-AppxPackageAutoUpdateSettings -PackageFamilyName $pkg.PackageFamilyName |
    Select-Object AppInstallerUri, Version, LastCheckedForUpdates
```

## Which version is running, and updates

The running version is shown at the foot of the navigation drawer, in **Diagnostics** and in **About** (the ⓘ button in the app bar, or **About** in the ⋮ menu on a phone-sized window). About lists the version, build number, Git commit, build date, whether this is the installed package or a portable copy, and the update location.

- **Installed package.** The version comes from the MSIX identity Windows registered (`Get-AppxPackage com.ewcr.workbench` shows the same number). The update location is the `.appinstaller` the package was installed from.
- **Portable copy.** The version and update location are stamped into the executable at build time. Build-Installer stamps the share path when `-ShareFolder` is given.
- **Check for updates.** Reads the share's `.appinstaller` and says whether a newer version is published. An installed package installs it the next time the Workbench starts. A portable copy has to be replaced by hand from the share.

To raise the version, change `ApplicationDisplayVersion` in `Desktop/Desktop.csproj` (or pass `-Version`). Nothing else holds a version number.

## Installing (each developer)

From the share (or the folder you were sent):

```powershell
powershell -ExecutionPolicy Bypass -File \\fileserver\team\EWCR-Workbench\Install-Workbench.ps1
```

Or double-click `EWCR-Workbench.appinstaller` (or the `.msix`) once the signing certificate is trusted.

Then open **EWCR Developer Workbench** from Start.

Uninstall from **Settings > Apps > Installed apps**.

## Where data is kept

Settings, saved report views, attachments, the email outbox and the sample-mode edits stay in the developer's own `%LOCALAPPDATA%\EWCR` and `%LOCALAPPDATA%\EwcrWorkbench` folders. The package manifest excludes these folders from MSIX file virtualization, which is why the installed app and the portable build share them and an uninstall or reinstall does not delete them.

## Troubleshooting

| Symptom | Cause and fix |
|---|---|
| "The publisher certificate could not be verified" / error 0x800B010A | The PC does not trust the signing certificate. Run `Install-Workbench.ps1`, or ask IT to sign or deploy the package. |
| "App installation is blocked by your organization" | Policy blocks sideloading. Ask IT to deploy the MSIX, or use the portable zip if allowed. |
| GitHub panel: "Not signed in to github.com" | Sign in once with `git credential-manager github login` (or `gh auth login`), then refresh. |
| GitHub panel: "rejected the stored sign-in … (HTTP 401)" | The token expired or was revoked. Sign in again as above. |
| GitHub panel: "requires SAML single sign-on (HTTP 403)" | Authorize your token for the organization: GitHub, Settings, Developer settings, your token, Configure SSO, Authorize. Or run `gh auth login` and approve SSO. |
| GitHub panel: "rate limited" | Wait until the time shown, then refresh. |
| GitHub panel: "Repository or resource not found (HTTP 404)" | Check the owner/repository in Connections. GitHub reports private repositories you cannot see as not found. |
| GitHub panel: "Neither Git for Windows nor the GitHub CLI was found" or "sign-in helper did not answer" | Install Git for Windows. If the helper hangs, sign in once in a terminal. |
| About says "Could not read the update location" | The team share is not reachable from this PC (VPN, permissions). The installed app still updates at its next launch once the share is reachable. |
| "You don't currently have permission to access this folder" (WindowsApps) | Something opened the installed package folder under `C:\Program Files\WindowsApps`, for example "Open file location" on the app. Choose **Cancel**. **Continue** permanently changes that protected folder's permissions and can break package updates. Nothing you need is there: data, settings and logs are in `%LOCALAPPDATA%\EWCR`. To inspect the package without changing permissions, run `Get-AppxPackage com.ewcr.workbench | Select-Object Version, InstallLocation`. |
| "ACRS unavailable", "ERNIE unavailable" or "Request data unavailable" with a LocalDB sandbox | Open **Diagnostics**: the LocalDB panel shows the instance, its state and what to do. Usually choosing **Retry connection** is enough (LocalDB stops itself when idle and the Workbench starts it again). If it still fails, run `sqllocaldb info MSSQLLocalDB` and `sqllocaldb start MSSQLLocalDB` in a terminal, then Retry. Do not delete or recreate the instance and do not end `sqlservr.exe`: your databases are unchanged. The Workbench never switches to sample data on its own. |
| SQL "Login failed for user DOMAIN\user" | That Windows account has no access to the ACRS or ERNIE database. Request access as you would for ACRS itself. |
