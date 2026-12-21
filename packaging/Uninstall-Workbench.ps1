<#
.SYNOPSIS
  Removes the EWCR Developer Workbench from this PC, for the signed-in Windows user.

.DESCRIPTION
  Run it from any folder:
      powershell -ExecutionPolicy Bypass -File .\Uninstall-Workbench.ps1
      powershell -ExecutionPolicy Bypass -File .\Uninstall-Workbench.ps1 -RemoveData -WhatIf

  By default it only removes the installed package (the same as Settings > Apps). Your data is kept.
  It never closes the Workbench for you: if Ewcr.Workbench.exe is running it asks you to close it and stops.

  -RemoveData         Deletes %LOCALAPPDATA%\EWCR and %LOCALAPPDATA%\EwcrWorkbench (settings, saved report views, attachments,
                      email outbox, sample-mode edits and the SandboxGit folder). A timestamped zip backup is written to
                      Documents\EWCR-backups first and its path is printed.
  -RemoveCertificate  Removes the "CN=EWCR Workbench" signing certificate from the machine's Trusted People store.
                      Needs administrator rights; only that step asks for them.
  -Portable <folder>  Deletes a portable copy's folder, but only if it contains Ewcr.Workbench.exe.

  Databases are never dropped or deleted. The names of the LocalDB sandbox databases are printed, with the command to remove
  them yourself if you really want them gone.
#>
[CmdletBinding(SupportsShouldProcess, ConfirmImpact = 'High')]
param(
    [switch]$RemoveData,
    [switch]$RemoveCertificate,
    [string]$Portable,
    # Internal: used when this script re-launches itself elevated for the certificate step.
    [switch]$CertificateStepOnly
)
$ErrorActionPreference = 'Stop'

# Another tool's PowerShell 7 module folders can shadow the 5.1 modules (no Cert: drive, missing Appx cmdlets).
$env:PSModulePath = (Join-Path $env:USERPROFILE 'Documents\WindowsPowerShell\Modules'), (Join-Path $env:ProgramFiles 'WindowsPowerShell\Modules'), (Join-Path $env:windir 'System32\WindowsPowerShell\v1.0\Modules') -join ';'

# Load the Appx module now, so -WhatIf does not print its alias creation as if it were actions of this script.
$savedWhatIf = $WhatIfPreference
$WhatIfPreference = $false
try { Import-Module Appx -ErrorAction SilentlyContinue } finally { $WhatIfPreference = $savedWhatIf }

$here = $PSScriptRoot
if (-not $here) { $here = Split-Path $MyInvocation.MyCommand.Path }
$scriptPath = Join-Path $here 'Uninstall-Workbench.ps1'

$certSubject = 'CN=EWCR Workbench'
$store = 'Cert:\LocalMachine\TrustedPeople'

function Remove-WorkbenchCertificate {
    $found = @(Get-ChildItem $store | Where-Object { $_.Subject -eq $certSubject })
    if (-not $found.Count) { Write-Host "No '$certSubject' certificate in $store."; return }
    foreach ($c in $found) {
        if ($PSCmdlet.ShouldProcess("$store\$($c.Thumbprint)", "Remove certificate $($c.Subject)")) {
            Remove-Item $c.PSPath -Force
            Write-Host "Removed certificate $($c.Thumbprint)."
        }
    }
}

# Elevated re-launch: do only the certificate step.
if ($CertificateStepOnly) {
    Remove-WorkbenchCertificate
    exit 0
}

$dataFolders = @((Join-Path $env:LOCALAPPDATA 'EWCR'), (Join-Path $env:LOCALAPPDATA 'EwcrWorkbench'))

# ---- 1. The Workbench must be closed; we never end it ourselves ----
$running = @(Get-Process -Name 'Ewcr.Workbench' -ErrorAction SilentlyContinue)
if ($running.Count) {
    Write-Warning 'Ewcr.Workbench.exe is running. Close the Workbench (all windows), then run this script again. Nothing was changed.'
    exit 1
}

# ---- 2. Installed package ----
$package = Get-AppxPackage -Name 'com.ewcr.workbench'
if ($package) {
    if ($PSCmdlet.ShouldProcess("EWCR Developer Workbench $($package.Version)", 'Remove the installed package')) {
        $package | Remove-AppxPackage
        Write-Host "Removed EWCR Developer Workbench $($package.Version)." -ForegroundColor Green
    }
} else {
    Write-Host 'The installed package (com.ewcr.workbench) is not present for this user.'
}

# ---- 3. Databases are never touched: report them ----
$sandboxFile = Join-Path $env:LOCALAPPDATA 'EWCR\sandbox.json'
if (Test-Path $sandboxFile) {
    try {
        $sandbox = Get-Content $sandboxFile -Raw | ConvertFrom-Json
        $names = @($sandbox.AcrsDatabase, $sandbox.ErnieDatabase) | Where-Object { $_ }
        if ($names.Count) {
            $server = if ($sandbox.AcrsServer) { $sandbox.AcrsServer } else { '(localdb)\MSSQLLocalDB' }
            Write-Host "`nLocalDB sandbox databases (left in place, not dropped):" -ForegroundColor Yellow
            $names | ForEach-Object { Write-Host "  $_" }
            Write-Host "If you really want them gone, run this yourself (it cannot be undone):"
            foreach ($n in $names) { Write-Host "  sqlcmd -S `"$server`" -E -Q `"DROP DATABASE [$n]`"" }
        }
    } catch {
        Write-Host "Could not read $sandboxFile to list the sandbox databases: $($_.Exception.Message)" -ForegroundColor DarkGray
    }
} else {
    Write-Host "`nNo local SQL sandbox is recorded ($sandboxFile not found), so there are no sandbox databases to mention."
}

# ---- 4. Data folders ----
if ($RemoveData) {
    $existing = @($dataFolders | Where-Object { Test-Path $_ })
    if (-not $existing.Count) {
        Write-Host 'No data folders to remove.'
    } elseif ($PSCmdlet.ShouldProcess(($existing -join ', '), 'Back up to Documents\EWCR-backups, then delete (includes SandboxGit)')) {
        $backupDir = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'EWCR-backups'
        New-Item -ItemType Directory -Force -Path $backupDir | Out-Null
        $backup = Join-Path $backupDir ("EWCR-data-{0}.zip" -f (Get-Date -Format 'yyyyMMdd-HHmmss'))
        Compress-Archive -Path $existing -DestinationPath $backup -CompressionLevel Optimal
        if (-not (Test-Path $backup)) { throw "The backup was not created, so nothing was deleted." }
        Write-Host "Backup written to: $backup" -ForegroundColor Green
        foreach ($folder in $existing) {
            Remove-Item $folder -Recurse -Force
            Write-Host "Deleted $folder"
        }
    }
} else {
    Write-Host "`nData kept: $($dataFolders -join ' and ') (settings, saved report views, attachments, outbox, SandboxGit). Use -RemoveData to delete them (a backup zip is made first)."
}

# ---- 5. Portable copy ----
if ($Portable) {
    $folder = $Portable.TrimEnd('\')
    if (-not (Test-Path (Join-Path $folder 'Ewcr.Workbench.exe'))) {
        Write-Warning "'$folder' does not contain Ewcr.Workbench.exe, so it was not touched."
    } elseif ($PSCmdlet.ShouldProcess($folder, 'Delete the portable Workbench folder')) {
        Remove-Item $folder -Recurse -Force
        Write-Host "Deleted portable folder $folder"
    }
}

# ---- 6. Signing certificate (administrator rights, this step only) ----
if ($RemoveCertificate) {
    $isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    if ($isAdmin) {
        Remove-WorkbenchCertificate
    } elseif ($PSCmdlet.ShouldProcess("$certSubject in $store", 'Remove the signing certificate (asks for administrator rights)')) {
        $p = Start-Process powershell -Verb RunAs -Wait -PassThru -ArgumentList '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$scriptPath`"", '-CertificateStepOnly', '-Confirm:$false'
        if ($p.ExitCode) { Write-Warning 'The certificate was not removed.' } else { Write-Host 'Certificate step finished.' }
    }
}
Write-Host "`nDone." -ForegroundColor Green
