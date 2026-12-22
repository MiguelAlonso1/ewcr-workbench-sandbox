# Releasing the Workbench

How a release is built, published and rolled out. The Windows pilot uses the team share in section 3. The GitHub Releases workflow below is ready for its first owner-run validation. Verify signing, redirects and feed migration on a test PC before rollout. Build steps in more detail are in [INSTALL.md](INSTALL.md). Tests are in [TESTING-WINDOWS.md](TESTING-WINDOWS.md).

The repository must be **public** for unauthenticated downloads. Installed apps and the in-app update check fetch the release files without signing in, so a private repository makes every update fail with HTTP 404.

## 1. Raise the version

1. In `Desktop/Desktop.csproj`, raise `ApplicationDisplayVersion` (for example `1.1.8` to `1.1.9`). Windows only upgrades to a higher version.
2. The package version is `<display>.<ApplicationVersion>`, so `1.1.8` with `ApplicationVersion` 1 becomes `1.1.8.1`.
3. Add a `## [x.y.z] - date` section to [CHANGELOG](../CHANGELOG.md). Its text becomes the GitHub Release notes, and the workflow fails if the section is missing or empty.
4. **Commit first.** About shows the Git commit, so build from a clean, committed tree.

## 2. Release from GitHub (normal flow)

### One-time setup

The workflow signs with the `CN=EWCR Workbench` certificate, so the PFX must hold that same certificate. A different certificate would change the publisher and installed apps would refuse the update.

1. Export the certificate with its private key to a PFX with a strong password. Run this in Windows PowerShell 5.1 (reset `PSModulePath` first, see section 3). Replace the thumbprint placeholder; it is shown by `Get-ChildItem Cert:\CurrentUser\My`.

   ```powershell
   $signingPassword = Read-Host -AsSecureString 'PFX password (use a long random one)'
   Export-PfxCertificate -Cert Cert:\CurrentUser\My\<thumbprint> -FilePath "$env:TEMP\ewcr-signing.pfx" -Password $signingPassword
   ```

2. Store the two secrets in the repository (commands only; run them yourself, once):

   ```powershell
   [Convert]::ToBase64String([IO.File]::ReadAllBytes("$env:TEMP\ewcr-signing.pfx")) | gh secret set SIGNING_PFX_BASE64 --repo <owner>/<name>
   gh secret set SIGNING_PFX_PASSWORD --repo <owner>/<name>     # paste the password when asked
   ```

3. Delete `$env:TEMP\ewcr-signing.pfx` and keep one copy of the PFX and its password somewhere private (a password manager). Never commit it.

If the secrets are missing, the workflow stops at its first step with a message saying so.

### Each release

```powershell
# version bumped, CHANGELOG section added, committed on the branch you release from
git tag vX.Y.Z
git push origin vX.Y.Z
```

The tag must equal `ApplicationDisplayVersion` (`v1.1.9` for `1.1.9`); the workflow fails otherwise. [`.github/workflows/release.yml`](../.github/workflows/release.yml) then:

1. builds DevHost and runs `dotnet test tests/Checks`;
2. decodes the PFX to a temporary file (deleted at the end, even on failure);
3. runs `packaging/Build-Installer.ps1 -PfxPath ... -FeedBaseUrl https://github.com/<owner>/<name> -Zip`;
4. creates the release `vX.Y.Z` with the notes from CHANGELOG and these assets: the `.msix`, `EWCR-Workbench.appinstaller`, `EWCR-Workbench-signing.cer`, the portable zip, `Install-Workbench.ps1`, `Uninstall-Workbench.ps1`.

To re-run for an existing tag, use Actions > Release > Run workflow and enter the tag. It updates the release and replaces the assets.

### How the feed works

The installed app's update address is the fixed link `https://github.com/<owner>/<name>/releases/latest/download/EWCR-Workbench.appinstaller`. GitHub redirects it to the newest release's copy of that file, which lists `.../releases/download/vX.Y.Z/Ewcr.Workbench_X.Y.Z.1_x64.msix`. The file keeps the update settings: check at every launch, show a prompt, do not block startup, plus a background task. Prereleases are not "latest", so mark a test release as a prerelease to keep it away from users.

Nothing in the repository holds the real share path or certificate thumbprint. Never write them in documents or commits.

### First install and migration

- **New developers:** download `EWCR-Workbench.appinstaller` from the latest release page and double-click it. The certificate must be trusted first: `Install-Workbench.ps1` (also on the release) does that and installs; see [INSTALL.md](INSTALL.md).
- **Do not rely on an `ms-appinstaller:?source=<url>` link.** Microsoft disabled that protocol by default in December 2023 (it was abused for malware), so on most PCs the link does nothing unless an administrator enables it by policy. Link to the `.appinstaller` file itself instead.
- **Existing installs from the team share** remember the share's `.appinstaller` as their update address. Two ways to move them:
  1. Run `Build-Installer.ps1 ... -FeedBaseUrl <repo url> -ShareFolder <share>` once. The share copy of the `.appinstaller` then carries the GitHub update address and the GitHub package address (publish the matching GitHub release first, or those PCs find no package). Whether App Installer adopts a changed `Uri` on the next update is **not stated in Microsoft's documentation and has not been tested here**. Test it on one PC before relying on it.
  2. Reliable alternative: send developers the GitHub `.appinstaller` once. Same package identity, so installing it over the old install upgrades in place, keeps `%LOCALAPPDATA%\EWCR` data, and records the GitHub address from then on.

## 3. Release to a team share (alternative)

Use Windows PowerShell 5.1. If you launched it from another tool's PowerShell 7, reset the module path first. Otherwise the `Cert:` drive is missing and the build cannot find the certificate.

```powershell
$env:PSModulePath = "$env:windir\system32\WindowsPowerShell\v1.0\Modules;C:\Program Files\WindowsPowerShell\Modules"
powershell -NoProfile -ExecutionPolicy Bypass -File packaging\Build-Installer.ps1 `
  -CertificateThumbprint <thumbprint of CN=EWCR Workbench> `
  -ShareFolder <UNC share> -Zip
```

Use `-SelfSigned` instead of `-CertificateThumbprint` to create a first test certificate (it adds a certificate to your CurrentUser store). `-PfxPath <file> [-PfxPassword <SecureString>]` signs from a PFX instead (the password may come from the `EWCR_PFX_PASSWORD` environment variable); nothing is imported into a store. `-FeedBaseUrl https://github.com/<owner>/<name>` (or `-Repository <owner>/<name>`) writes the GitHub feed addresses instead of share paths.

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
- `Version=` in the `EWCR-Workbench.appinstaller` is the new package version.

### Rollout behaviour

Observed on the pilot:

- **Running app.** About > Check for updates says "Version X is available (this is Y). Close and reopen the Workbench to install it."
- **Next launch.** App Installer may show "Update EWCR Developer Workbench?" with Finish Updating, Open Now and Cancel. Or it installs silently within seconds.
- **After the update** the app starts by itself, seen anywhere from a few seconds to about 30 s later. Wait for it rather than launching it a second time.
- **Portable ZIP.** Unzip it and start `Ewcr.Workbench.exe`. About shows "Portable". It does not update itself.

Verify on the PC:

```powershell
(Get-AppxPackage com.ewcr.workbench).Version
```

About shows the new version, build, commit and "You have the latest version". Data under `%LOCALAPPDATA%\EWCR` is kept by an upgrade.

The in-app check reads the same `.appinstaller` over https or from a share, and for a GitHub feed it also reports the release page (`UpdateStatus.ReleasePage`).

## 4. Release checklist

- [ ] Version raised, CHANGELOG section added, committed; tree clean.
- [ ] `dotnet test tests/Checks` passes (only the known `AppVersionTests` failure while a DevHost runs).
- [ ] a11y suite: 0 of 54 failing.
- [ ] Break suite: 0 FAIL, only the 13 baseline WARNs.
- [ ] Isolated SQL tests, if any SQL code changed.
- [ ] Back up `%LOCALAPPDATA%\EWCR` on the test PC before the upgrade test.
- [ ] Tag pushed; the Release workflow is green; the release lists all six assets.
- [ ] Share flow only: build output says `signature: Valid`; share feed shows the new `Version=`.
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
