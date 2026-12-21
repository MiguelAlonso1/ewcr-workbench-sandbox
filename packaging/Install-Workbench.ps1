<#
.SYNOPSIS
  Installs or updates the EWCR Developer Workbench on this PC, for the signed-in Windows user.

.DESCRIPTION
  Run it from the folder (or share) that holds the .msix:
      powershell -ExecutionPolicy Bypass -File .\Install-Workbench.ps1

  1. If the package is signed with a certificate this PC does not trust yet (a pilot's self-signed certificate), it asks once
     for administrator rights to add EWCR-Workbench-signing.cer to the machine's Trusted People store. Packages signed with the
     company certificate skip this step.
  2. It installs from EWCR-Workbench.appinstaller when present (the app then updates itself from the share at launch),
     otherwise from the newest .msix in the folder.

  Nothing else needs to be installed: .NET and the Windows App SDK are inside the package, and Windows 11 ships WebView2.
  The app signs in to SQL Server with your Windows account; GitHub evidence uses your existing Git for Windows sign-in.
#>
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$cerPath = Join-Path $here 'EWCR-Workbench-signing.cer'
$appinstaller = Join-Path $here 'EWCR-Workbench.appinstaller'
$package = Get-ChildItem $here -Filter 'Ewcr.Workbench_*_x64.msix' | Sort-Object { [version]($_.BaseName -split '_')[1] } -Descending | Select-Object -First 1
if (-not $package) { throw "No Ewcr.Workbench_*_x64.msix next to this script ($here)." }

$signature = Get-AuthenticodeSignature $package.FullName
if ($signature.Status -ne 'Valid') {
    if (-not (Test-Path $cerPath)) { throw "The package signature is $($signature.Status) and there is no certificate file to trust." }
    $cer = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2 $cerPath
    if ($signature.SignerCertificate -and $signature.SignerCertificate.Thumbprint -ne $cer.Thumbprint) {
        throw 'The package was not signed with the certificate next to it. Ask the person who built it for a fresh copy.'
    }
    Write-Host "Trusting the Workbench signing certificate '$($cer.Subject)' (one time, needs administrator rights)..."
    $command = "Import-Certificate -FilePath '$cerPath' -CertStoreLocation Cert:\LocalMachine\TrustedPeople | Out-Null"
    $p = Start-Process powershell -Verb RunAs -Wait -PassThru -ArgumentList '-NoProfile', '-Command', $command
    if ($p.ExitCode) { throw 'The certificate was not trusted, so Windows will not install the package. Ask IT for the company-signed package instead.' }
}

if (Test-Path $appinstaller) {
    Write-Host 'Installing from EWCR-Workbench.appinstaller (automatic updates on)...'
    Add-AppxPackage -AppInstallerFile $appinstaller
} else {
    Write-Host "Installing $($package.Name)..."
    Add-AppxPackage -Path $package.FullName -ForceApplicationShutdown
}
$installed = Get-AppxPackage -Name 'com.ewcr.workbench'
Write-Host "Installed EWCR Developer Workbench $($installed.Version). Open it from Start." -ForegroundColor Green

# ---- Prerequisite check: warnings only, the install above has already succeeded ----
$warnings = New-Object System.Collections.Generic.List[string]
try {
    # Git for Windows: local checkouts and GitHub sign-in through Git Credential Manager.
    $gitPaths = @("$env:ProgramFiles\Git\cmd\git.exe", "${env:ProgramFiles(x86)}\Git\cmd\git.exe", "$env:LOCALAPPDATA\Programs\Git\cmd\git.exe")
    if (-not (Get-Command git.exe -ErrorAction SilentlyContinue) -and -not ($gitPaths | Where-Object { $_ -and (Test-Path $_) })) {
        $warnings.Add('Git for Windows was not found. It is needed for Code evidence (local checkouts and the GitHub sign-in). Install it from https://git-scm.com/download/win, or ask IT.')
    }

    # SQL Server Express LocalDB: only needed for the "Create local sandbox" practice databases.
    $localDb = [bool](Get-Command SqlLocalDB.exe -ErrorAction SilentlyContinue)
    if (-not $localDb) {
        $key = 'HKLM:\SOFTWARE\Microsoft\Microsoft SQL Server Local DB\Installed Versions'
        if ((Test-Path $key) -and @(Get-ChildItem $key -ErrorAction SilentlyContinue).Count) { $localDb = $true }
    }
    if (-not $localDb) {
        $pf = @($env:ProgramFiles, ${env:ProgramFiles(x86)}) | Where-Object { $_ }
        foreach ($root in $pf) {
            if (Get-ChildItem (Join-Path $root 'Microsoft SQL Server\*\Tools\Binn\SqlLocalDB.exe') -ErrorAction SilentlyContinue) { $localDb = $true }
        }
    }
    if (-not $localDb) {
        $warnings.Add('SQL Server Express LocalDB was not found. It is only needed for the local SQL sandbox (Connections > Create local sandbox). Real ACRS/ERNIE connections and Sample data do not need it. Install "SQL Server Express LocalDB" from Microsoft, or ask IT.')
    }

    # Classic Outlook: needed to send notification emails; without it the app writes .eml files to the outbox.
    $outlook = (Test-Path 'Registry::HKEY_CLASSES_ROOT\Outlook.Application') -or (Test-Path 'HKLM:\SOFTWARE\Classes\Outlook.Application')
    if (-not $outlook) {
        $warnings.Add('Classic Outlook was not found (the new Outlook has no automation support). Emails will be saved as .eml files in the outbox instead of being sent. Install Outlook desktop (Microsoft 365 Apps) if you need to send from the Workbench.')
    }
} catch {
    Write-Host "Prerequisite check skipped: $($_.Exception.Message)" -ForegroundColor DarkGray
}
if ($warnings.Count) {
    Write-Host "`nOptional items to check (the Workbench is installed and will run without them):" -ForegroundColor Yellow
    foreach ($w in $warnings) { Write-Warning $w }
}
Write-Host "GitHub sign-in: for Code evidence, sign in once with 'git credential-manager github login' or 'gh auth login', then use Diagnostics > Check sign-in in the app." -ForegroundColor Cyan
Write-Host 'To remove the app later, run Uninstall-Workbench.ps1 (next to this script) or use Settings > Apps.' -ForegroundColor Cyan
