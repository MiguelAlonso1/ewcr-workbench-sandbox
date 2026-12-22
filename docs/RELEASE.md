# Releasing the Workbench

How a release is built, published to the team share and rolled out, as done on the Windows pilot PC. Build steps in more detail are in [INSTALL.md](INSTALL.md). Tests are in [TESTING-WINDOWS.md](TESTING-WINDOWS.md).

## 1. Raise the version

1. In `Desktop/Desktop.csproj`, raise `ApplicationDisplayVersion` (for example `1.1.8` to `1.1.9`). Windows only upgrades to a higher version.
2. The package version is `<display>.<ApplicationVersion>`, so `1.1.8` with `ApplicationVersion` 1 becomes `1.1.8.1`.
3. **Commit first.** About shows the Git commit, so build from a clean, committed tree.

## 2. Build, sign and publish

Use Windows PowerShell 5.1. If you launched it from another tool's PowerShell 7, reset the module path first. Otherwise the `Cert:` drive is missing and the build cannot find the certificate.

```powershell
$env:PSModulePath = "$env:windir\system32\WindowsPowerShell\v1.0\Modules;C:\Program Files\WindowsPowerShell\Modules"
powershell -NoProfile -ExecutionPolicy Bypass -File packaging\Build-Installer.ps1 `
  -CertificateThumbprint <thumbprint of CN=EWCR Workbench> `
  -ShareFolder <UNC share> -Zip
```

Use `-SelfSigned` instead of `-CertificateThumbprint` to create a first test certificate.

Output is in `artifacts\installer`:

| File | What it is |
|---|---|
| `*.msix` | The signed package. |
| portable zip | Unpackaged build (with `-Zip`). |
| `*.cer` | The public signing certificate. |
| `EWCR-Workbench.appinstaller` | The update feed. |
| `Install-Workbench.ps1` | Trusts the certificate and installs. |
| `Uninstall-Workbench.ps1` | Removes the app; see [INSTALL.md](INSTALL.md). |

Check after the build:
- The output says `signature: Valid`.
- `Version=` in the share's `EWCR-Workbench.appinstaller` is the new package version.

Never write the real share path or certificate thumbprint in documents or commits.

## 3. Rollout

The `.appinstaller` checks at launch (`OnLaunch`, `HoursBetweenUpdateChecks="0"`, `ShowPrompt="true"`, `UpdateBlocksActivation="false"`) and has `AutomaticBackgroundTask`. Observed on the pilot:

- **Running app.** About > Check for updates says "Version X is available (this is Y). Close and reopen the Workbench to install it."
- **Next launch.** App Installer may show "Update EWCR Developer Workbench?" with Finish Updating, Open Now and Cancel. Or it installs silently within seconds.
- **After the update** the app starts by itself, seen anywhere from a few seconds to about 30 s later. Wait for it rather than launching it a second time.
- **Portable ZIP.** Unzip it and start `Ewcr.Workbench.exe`. About shows "Portable". It does not update itself.

Verify on the PC:

```powershell
(Get-AppxPackage com.ewcr.workbench).Version
```

About shows the new version, build, commit and "You have the latest version". Data under `%LOCALAPPDATA%\EWCR` is kept by an upgrade.

## 4. Release checklist

- [ ] Version raised and committed; tree clean.
- [ ] `dotnet test tests/Checks` passes (only the known `AppVersionTests` failure while a DevHost runs).
- [ ] a11y suite: 0 of 54 failing.
- [ ] Break suite: 0 FAIL, only the 13 baseline WARNs.
- [ ] Isolated SQL tests, if any SQL code changed.
- [ ] Back up `%LOCALAPPDATA%\EWCR` on the test PC before the upgrade test.
- [ ] Build output says `signature: Valid`; share feed shows the new `Version=`.
- [ ] Upgrade test: the older installed version updates; requests and settings are unchanged.
- [ ] Manual checks: Dashboard, Reports, Connections, Diagnostics, About.
- [ ] Docs updated (handoff, review guide, [CHANGELOG](../CHANGELOG.md)) and the version table below.

## 5. Version history

| Package | Commit | What |
|---|---|---|
| 1.1.5.1 | | Starting point of the pilot. |
| 1.1.6.1 | c15caa0 | LocalDB shared between installed and portable builds. |
| 1.1.7.1 | a58095f | Reports and request editor redesign, per-source ERNIE log reason, build script fix, `EWCR_DATA`. |
| 1.1.8.1 | 9411f93 | Retry loads saved settings; break runner time limit. |
| 1.1.9.1 | b838456 | Setup and uninstall round; Reports duplicate-column crash fix. |
