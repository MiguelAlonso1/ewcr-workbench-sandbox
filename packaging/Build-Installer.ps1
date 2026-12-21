<#
.SYNOPSIS
  Builds the Windows 11 installer for the EWCR Developer Workbench: a signed MSIX package, plus an App Installer file for
  automatic updates from a shared folder.

.DESCRIPTION
  MSIX is the Windows 11 package format, built by the .NET SDK itself (no third-party installer tool or licence). It gives a
  Start menu entry with the app icon, a clean uninstall from Settings > Apps, in-place upgrades, and per-user installation
  without administrator rights. Every package must be signed, and every PC that installs it must trust the signing certificate:

    -CertificateThumbprint  a code-signing certificate from your company's PKI in Cert:\CurrentUser\My. Its PCs already trust
                            it, so developers just double-click the package. This is the right choice for sharing widely.
    -SelfSigned             creates (once) a "CN=EWCR Workbench" certificate for a pilot. Each developer trusts its .cer once,
                            which needs administrator rights; Install-Workbench.ps1 does that step.

.EXAMPLE
  # Pilot with a self-signed certificate, published to a team share with automatic updates:
  .\packaging\Build-Installer.ps1 -SelfSigned -ShareFolder \\fileserver\team\EWCR-Workbench

.EXAMPLE
  # Company certificate, version 1.2.0, local output only, plus the portable zip:
  .\packaging\Build-Installer.ps1 -CertificateThumbprint 0123ABCD... -Version 1.2.0 -Zip
#>
[CmdletBinding(DefaultParameterSetName = 'SelfSigned')]
param(
    [Parameter(ParameterSetName = 'Company', Mandatory)] [string] $CertificateThumbprint,
    [Parameter(ParameterSetName = 'SelfSigned')] [switch] $SelfSigned,
    # Three-part app version (major.minor.patch). Defaults to ApplicationDisplayVersion in Desktop.csproj. Raise it for every release:
    # Windows only upgrades to a higher version.
    [string] $Version,
    # Optional UNC folder the team installs from. The package, certificate, installer script and an .appinstaller file are
    # copied there; apps installed from the .appinstaller check it at every launch and update themselves.
    [string] $ShareFolder,
    # Defaults to ..\artifacts\installer next to this script (resolved below: $PSScriptRoot is unreliable in param() defaults on 5.1).
    [string] $Output,
    # Also produce the portable, unpackaged zip (no install; unzip and run Ewcr.Workbench.exe).
    [switch] $Zip
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if ($PSVersionTable.PSEdition -eq 'Core' -and -not $IsWindows) { throw 'The Windows installer can only be built on Windows.' }

$here = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
if (-not $Output) { $Output = Join-Path $here '..\artifacts\installer' }
$root = Resolve-Path (Join-Path $here '..')
$project = Join-Path $root 'Desktop\Desktop.csproj'
$manifestPath = Join-Path $root 'Desktop\Platforms\Windows\Package.appxmanifest'
$framework = 'net11.0-windows10.0.19041.0'
$subjectDefault = 'CN=EWCR Workbench'
New-Item -ItemType Directory -Force -Path $Output | Out-Null
$Output = (Resolve-Path $Output).Path

if (-not $Version) { $Version = ([xml](Get-Content $project -Raw)).SelectSingleNode('//ApplicationDisplayVersion').InnerText }
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Version must look like 1.2.0 (got '$Version')." }

# ---- signing certificate ----
if ($PSCmdlet.ParameterSetName -eq 'Company') {
    $cert = Get-Item "Cert:\CurrentUser\My\$CertificateThumbprint" -ErrorAction SilentlyContinue
    if (-not $cert) { throw "No certificate with thumbprint $CertificateThumbprint in Cert:\CurrentUser\My." }
    if (-not $cert.HasPrivateKey) { throw 'The certificate has no private key on this PC, so it cannot sign.' }
} else {
    $cert = Get-ChildItem Cert:\CurrentUser\My | Where-Object { $_.Subject -eq $subjectDefault -and $_.HasPrivateKey -and $_.NotAfter -gt (Get-Date).AddDays(30) } |
        Sort-Object NotAfter -Descending | Select-Object -First 1
    if (-not $cert) {
        Write-Host "Creating self-signed signing certificate '$subjectDefault' in Cert:\CurrentUser\My"
        $cert = New-SelfSignedCertificate -Type Custom -Subject $subjectDefault -FriendlyName 'EWCR Workbench package signing' `
            -KeyUsage DigitalSignature -KeyAlgorithm RSA -KeyLength 3072 -HashAlgorithm SHA256 -NotAfter (Get-Date).AddYears(3) `
            -CertStoreLocation Cert:\CurrentUser\My -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')
    }
}
$publisher = $cert.Subject
Write-Host "Signing with $publisher (thumbprint $($cert.Thumbprint), expires $($cert.NotAfter.ToString('yyyy-MM-dd')))"

# The manifest's Publisher must equal the certificate subject exactly, or signing fails.
$manifest = Get-Content $manifestPath -Raw
$current = [regex]::Match($manifest, '<Identity [^>]*Publisher="([^"]*)"').Groups[1].Value
if ($current -ne $publisher) {
    $escaped = [System.Security.SecurityElement]::Escape($publisher)
    $manifest = $manifest -replace '(<Identity [^>]*Publisher=")[^"]*(")', "`${1}$escaped`${2}"
    Set-Content -Path $manifestPath -Value $manifest -Encoding utf8 -NoNewline
    Write-Warning "Package.appxmanifest Publisher changed from '$current' to '$publisher'. Commit that change so every build uses it."
}

# MAUI caches the generated manifest without tracking ApplicationDisplayVersion.
(Get-Item -LiteralPath $manifestPath).LastWriteTimeUtc = [DateTime]::UtcNow

# ---- build the MSIX ----
# The About dialog's "Check for updates" reads the share's .appinstaller; portable copies only know it from this build property.
$feedArgs = @()
if ($ShareFolder) { $feedArgs = @("-p:WorkbenchUpdateFeed=$($ShareFolder.TrimEnd('\'))\EWCR-Workbench.appinstaller") }
$packages = Join-Path $Output 'build'
Remove-Item $packages -Recurse -Force -ErrorAction SilentlyContinue
dotnet publish $project -c Release -f $framework `
    -p:WindowsPackageType=MSIX -p:RuntimeIdentifierOverride=win-x64 `
    -p:ApplicationDisplayVersion=$Version `
    -p:PackageCertificateThumbprint=$($cert.Thumbprint) `
    -p:AppxPackageDir="$packages\\" @feedArgs
if ($LASTEXITCODE) { throw "dotnet publish failed ($LASTEXITCODE)." }

$built = Get-ChildItem $packages -Recurse -Filter *.msix | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (-not $built) { throw "No .msix was produced under $packages." }

# Read the real identity back from the package so the App Installer file always matches it.
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [System.IO.Compression.ZipFile]::OpenRead($built.FullName)
try { $reader = New-Object System.IO.StreamReader(($archive.Entries | Where-Object FullName -eq 'AppxManifest.xml').Open()); $appx = [xml]$reader.ReadToEnd(); $reader.Dispose() }
finally { $archive.Dispose() }
$identity = $appx.Package.Identity
if (([version]$identity.Version).ToString(3) -ne $Version) {
    throw "Requested $Version but the MSIX contains $($identity.Version). Refusing to publish."
}
$fileName = "Ewcr.Workbench_$($identity.Version)_x64.msix"
Copy-Item $built.FullName (Join-Path $Output $fileName) -Force
$signature = Get-AuthenticodeSignature (Join-Path $Output $fileName)
Write-Host "Package: $fileName  ($($identity.Name) $($identity.Version), signature: $($signature.Status))"

# Public half of the certificate, for PCs that do not trust it yet. Never the private key.
$cerName = 'EWCR-Workbench-signing.cer'
Export-Certificate -Cert $cert -FilePath (Join-Path $Output $cerName) -Type CERT | Out-Null
Copy-Item (Join-Path $here 'Install-Workbench.ps1') $Output -Force
Copy-Item (Join-Path $here 'Uninstall-Workbench.ps1') $Output -Force

# ---- App Installer file: install from the share and update automatically ----
if ($ShareFolder) {
    $share = $ShareFolder.TrimEnd('\')
    $appinstaller = @"
<?xml version="1.0" encoding="utf-8"?>
<AppInstaller Uri="$share\EWCR-Workbench.appinstaller" Version="$($identity.Version)" xmlns="http://schemas.microsoft.com/appx/appinstaller/2021">
  <MainPackage Name="$($identity.Name)" Publisher="$([System.Security.SecurityElement]::Escape($identity.Publisher))" Version="$($identity.Version)" ProcessorArchitecture="x64" Uri="$share\$fileName" />
  <UpdateSettings>
    <OnLaunch HoursBetweenUpdateChecks="0" ShowPrompt="true" UpdateBlocksActivation="false" />
    <AutomaticBackgroundTask />
  </UpdateSettings>
</AppInstaller>
"@
    Set-Content -Path (Join-Path $Output 'EWCR-Workbench.appinstaller') -Value $appinstaller -Encoding utf8
    if (Test-Path $share) {
        Copy-Item (Join-Path $Output $fileName), (Join-Path $Output $cerName), (Join-Path $Output 'Install-Workbench.ps1'), (Join-Path $Output 'Uninstall-Workbench.ps1'), (Join-Path $Output 'EWCR-Workbench.appinstaller') $share -Force
        Write-Host "Published to $share"
    } else { Write-Warning "$share is not reachable from this PC; copy the files in $Output there yourself." }
}

# ---- optional portable zip (unpackaged) ----
if ($Zip) {
    $portable = Join-Path $Output 'portable'
    Remove-Item $portable -Recurse -Force -ErrorAction SilentlyContinue
    dotnet publish $project -c Release -f $framework -p:WindowsPackageType=None -p:ApplicationDisplayVersion=$Version @feedArgs -o $portable
    if ($LASTEXITCODE) { throw "Portable publish failed ($LASTEXITCODE)." }
    $zipPath = Join-Path $Output "Ewcr.Workbench_$($Version)_portable_x64.zip"
    Remove-Item $zipPath -Force -ErrorAction SilentlyContinue
    Compress-Archive -Path (Join-Path $portable '*') -DestinationPath $zipPath
    Write-Host "Portable zip: $(Split-Path $zipPath -Leaf)"
}

Write-Host "`nDone. Share these with developers:" -ForegroundColor Green
Get-ChildItem $Output -File | ForEach-Object { Write-Host "  $($_.Name)" }
