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
