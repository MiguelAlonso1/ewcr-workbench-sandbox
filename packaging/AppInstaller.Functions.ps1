# Helpers shared by Build-Installer.ps1 and its tests. Dot-source this file; it only defines functions. ASCII only.

function Get-GitHubFeedUrls {
    <# Returns the stable .appinstaller URL and the versioned package URL for a GitHub repository URL
       (for example https://github.com/owner/name). The .appinstaller URL never changes, so installed apps keep finding it;
       the package URL points at the release tagged v<version>. #>
    param(
        [Parameter(Mandatory)] [string] $FeedBaseUrl,
        [Parameter(Mandatory)] [string] $Version,
        [Parameter(Mandatory)] [string] $PackageFileName,
        [string] $AppInstallerFileName = 'EWCR-Workbench.appinstaller'
    )
    $base = $FeedBaseUrl.TrimEnd('/')
    if ($base -notmatch '^https://') { throw "FeedBaseUrl must be an https URL (got '$FeedBaseUrl')." }
    [pscustomobject]@{
        AppInstallerUri = "$base/releases/latest/download/$AppInstallerFileName"
        PackageUri      = "$base/releases/download/v$Version/$PackageFileName"
        ReleasePageUri  = "$base/releases/tag/v$Version"
    }
}

function New-AppInstallerXml {
    <# The .appinstaller document. AppInstallerUri is where installed apps look for updates; PackageUri is the .msix. #>
    param(
        [Parameter(Mandatory)] [string] $AppInstallerUri,
        [Parameter(Mandatory)] [string] $PackageUri,
        [Parameter(Mandatory)] [string] $Name,
        [Parameter(Mandatory)] [string] $Publisher,
        [Parameter(Mandatory)] [string] $Version
    )
    $esc = { param($text) [System.Security.SecurityElement]::Escape($text) }
    @"
<?xml version="1.0" encoding="utf-8"?>
<AppInstaller Uri="$(& $esc $AppInstallerUri)" Version="$Version" xmlns="http://schemas.microsoft.com/appx/appinstaller/2021">
  <MainPackage Name="$(& $esc $Name)" Publisher="$(& $esc $Publisher)" Version="$Version" ProcessorArchitecture="x64" Uri="$(& $esc $PackageUri)" />
  <UpdateSettings>
    <OnLaunch HoursBetweenUpdateChecks="0" ShowPrompt="true" UpdateBlocksActivation="false" />
    <AutomaticBackgroundTask />
  </UpdateSettings>
</AppInstaller>
"@
}
