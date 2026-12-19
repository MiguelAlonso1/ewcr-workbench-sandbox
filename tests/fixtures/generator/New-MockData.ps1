<#
.SYNOPSIS
  Deterministic generator of the EWCR Developer Workbench mock-data package (invented data only).

.DESCRIPTION
  Same seed + same anchor date = byte-identical output (except that git SHAs depend on the installed git for the commit encoding only).
  Writes under -OutDir (default: the folder above this script):
    sql\01-create-acrs.sql 02-seed-acrs.sql 03-create-ernie.sql 04-seed-ernie.sql
    json\acrs\*.json  json\ernie\tblUserNew.json  json\status-pages\{data,config}.json  json\github\*  json\manifest.json
    expected\*.json   scenarios\reconciliation-scenarios.{json,md}
  It also runs git\New-MockRepo.ps1 into a temp folder (about 2-3 minutes on a managed PC) to obtain the real, deterministic
  SHAs for the git golden file and the recorded GitHub responses. Use -SkipGit to reuse git\expected-commits.json.
  It never connects to ACRS, ERNIE or GitHub and never touches a real repository.

  Requires PowerShell 7.5 or later (pwsh).

.EXAMPLE
  pwsh -File .\generator\New-MockData.ps1
#>
[CmdletBinding()]
param(
    [string]$OutDir = (Split-Path -Parent $PSScriptRoot),
    [int]$Seed = 20261218,
    [switch]$SkipGit,
    [string]$GitTempPath = (Join-Path ([System.IO.Path]::GetTempPath()) 'ewcr-mock-repo-gen')
)

$ErrorActionPreference = 'Stop'
if ($PSVersionTable.PSVersion -lt [version]'7.5') { throw 'PowerShell 7.5 or later is required (pwsh).' }
$lib = Join-Path $PSScriptRoot 'lib'
foreach ($f in 'Common', 'Schema', 'Model-People', 'Model-Requests', 'Report-Engine', 'Model-Reports', 'Model-Integrations', 'Cases', 'Golden', 'GridCases', 'SqlWriter') { . (Join-Path $lib "$f.ps1") }

$sw = [Diagnostics.Stopwatch]::StartNew()
function Log([string]$m) { Write-Host ('[{0,6:N1}s] {1}' -f $sw.Elapsed.TotalSeconds, $m) }

Initialize-Rng $Seed
$script:T = @{}
$null = Load-Schema (Join-Path $OutDir 'contracts')

# ---------------------------------------------------------------- model ----------
Build-People
Build-UserTables
Build-Requests
Build-RequestTables
Build-TimelineTables
Build-DataIndex
Build-Catalog
Build-ReportTables
Build-Tracker
Log ("model built: {0} requests, {1} assignments, {2} milestones, {3} history notes" -f @($T.tblRequests).Count, @($T.tblRequestAssignments).Count, @($T.tblRequestMilestones).Count, @($T.tblHistory).Count)

# ---------------------------------------------------------------- git fixture ----------
$expectedGit = Join-Path $OutDir 'git\expected-commits.json'
if (-not $SkipGit) {
    if (Test-Path -LiteralPath $GitTempPath) { Remove-Item -LiteralPath $GitTempPath -Recurse -Force }
    Log 'creating the throwaway git repository (slow on managed PCs)...'
    $null = & (Join-Path $OutDir 'git\New-MockRepo.ps1') -Path $GitTempPath -ExpectedOut $expectedGit -Quiet
    Remove-Item -LiteralPath $GitTempPath -Recurse -Force -ErrorAction SilentlyContinue
}
if (-not (Test-Path -LiteralPath $expectedGit)) { throw "Missing $expectedGit (run without -SkipGit once)." }
$script:GitExpected = Get-Content -LiteralPath $expectedGit -Raw | ConvertFrom-Json -DateKind String
$script:GitExpectedByEwcr = @{}
foreach ($p in $script:GitExpected.byEwcr.PSObject.Properties) { $script:GitExpectedByEwcr[$p.Name] = $p.Value }
$script:GitCommitByRef = @{}
foreach ($c in $script:GitExpected.commits) { $script:GitCommitByRef[$c.ref] = $c }
Build-GitHub
Log 'git and GitHub fixtures ready'

# ---------------------------------------------------------------- SQL ----------
$sqlDir = Join-Path $OutDir 'sql'
Write-TextFile (Join-Path $sqlDir '01-create-acrs.sql') (New-CreateSql 'EwcrMockAcrs' $script:AcrsTables 'EwcrMockAcrs: schema-compatible copy of the ACRS tables used by the Workbench') -Bom
Write-TextFile (Join-Path $sqlDir '02-seed-acrs.sql') (New-SeedSql 'EwcrMockAcrs' $script:AcrsTables 'EwcrMockAcrs seed data') -Bom
Write-TextFile (Join-Path $sqlDir '03-create-ernie.sql') (New-CreateSql 'EwcrMockErnie' $script:ErnieTables 'EwcrMockErnie: copy of ERNIE tblUserNew (developer profiles)') -Bom
Write-TextFile (Join-Path $sqlDir '04-seed-ernie.sql') (New-SeedSql 'EwcrMockErnie' $script:ErnieTables 'EwcrMockErnie seed data') -Bom
Log 'SQL written'

# ---------------------------------------------------------------- JSON tables ----------
$counts = [ordered]@{}
foreach ($tn in $script:AcrsTables) { $counts["acrs/$tn.json"] = Write-TableJson (Join-Path $OutDir 'json\acrs') $tn }
foreach ($tn in $script:ErnieTables) { $counts["ernie/$tn.json"] = Write-TableJson (Join-Path $OutDir 'json\ernie') $tn }
Write-JsonFile (Join-Path $OutDir 'json\status-pages\data.json') $script:TrackerData 8
Write-JsonFile (Join-Path $OutDir 'json\status-pages\config.json') $script:TrackerConfig 8
$counts['status-pages/data.json'] = @($script:TrackerItems).Count
$counts['status-pages/config.json'] = @($script:TrackerConfig.apps).Count
$ghIndex = @()
foreach ($e in $script:GitHubExchanges) {
    Write-JsonFile (Join-Path $OutDir "json\github\exchanges\$($e.name).json") $e 8
    $ghIndex += [ordered]@{ name = $e.name; method = $e.request.method; path = $e.request.path; query = $e.request.query; status = $e.response.status; description = $e.description; file = "exchanges/$($e.name).json" }
}
Write-JsonFile (Join-Path $OutDir 'json\github\index.json') ([ordered]@{
    description = 'Recorded GitHub REST exchanges (own simple format, not WireMock-native: register one stub per file; match method + path + the query keys listed in request.query; headers in response.headers are returned as-is). Base URL https://api.github.test, repository mock-org/mock-ernie-web. All data invented.'
    baseUrl = 'https://api.github.test'; repository = 'mock-org/mock-ernie-web'; exchanges = $ghIndex }) 8
$counts['github/exchanges'] = $ghIndex.Count
Log 'JSON written'

# ---------------------------------------------------------------- static cases (self-checked) ----------
$matching = Build-EwcrMatchingCases
$guard = Build-ReadOnlyGuardCases
$parser = Build-RptDefParserCases
Assert-StaticCases $matching $guard $parser
Log 'static case sets self-checked (matching, read-only guard, rptDef parser)'

# ---------------------------------------------------------------- golden ----------
$exp = Join-Path $OutDir 'expected'
$work = Build-WorkGolden
Write-JsonFile (Join-Path $exp 'my-current-work.json') $work.myCurrentWork
Write-JsonFile (Join-Path $exp 'associated-with.json') $work.associatedWith
Write-JsonFile (Join-Path $exp 'recently-viewed.json') $work.recentlyViewed
Write-JsonFile (Join-Path $exp 'due-counts.json') $work.dueCounts
Write-JsonFile (Join-Path $exp 'dashboard-tracker.json') (Build-TrackerGolden)
Write-JsonFile (Join-Path $exp 'by-developer.json') (Build-ByDeveloper)
Write-JsonFile (Join-Path $exp 'by-status.json') (Build-ByStatus)
Write-JsonFile (Join-Path $exp 'peer-review-queue.json') (Build-PeerQueue)
Write-JsonFile (Join-Path $exp 'identity-mapping.json') (Build-IdentityGolden)
$saved = Build-SavedReportGolden
Write-JsonFile (Join-Path $exp 'saved-reports.json') ([ordered]@{
    description = 'Golden result of every saved report (tblReportDefs): parsed definition, plain-words fragments, resolved columns in order, unsupported parts, runnable flag and the Req # of every row in order. M/A rows follow My Current Work / Associated With of the owner (distinct requests); U/O rows apply the criteria to all requests. Sorting: the OB segments in priority order, then Req # ascending as the final tie-break (rule of the report engine); NULL sorts first ascending. status: Ok | EmptyDefinition | NotRunnable (criterion on an unknown or rejected field: refuse to run, never widen the result) | NoRunnableColumns. clockDependentColumns use GETDATE(): values are computed for 2026-12-18T08:00 local (inject the clock into the SQL builder).'
    anchor = '2026-12-18T08:00:00'; reports = $saved }) 10
Write-JsonFile (Join-Path $exp 'report-catalog.json') ([ordered]@{
    description = 'The mock tblReportFields catalog: 3 fields are deliberately invalid (BADCHAIN, BADSUBQ, BADXP) and must be rejected by the expression validator.'
    count = @($script:Catalog).Count
    groups = [ordered]@{ B = 'Contributors'; C = 'Calculated'; D = 'Development'; H = 'Overview'; I = 'Impacts'; O = 'Other / Accounts'; P = 'Deploy'; R = 'Release / due dates'; S = 'Stage'; T = 'Testing'; U = 'UAT'; W = 'Workaround' }
    fields = @($script:Catalog | ForEach-Object { [ordered]@{ fldName = $_.Fld; fldType = $_.Type; displayFldName = $_.Disp; sqlFldName = $_.Sql; rptGrp = $_.Grp; isDefault = $_.Def; memoFld = $_.Memo; clockDependent = $_.Volatile; valid = $_.Verdict.valid } })
}) 8
Write-JsonFile (Join-Path $exp 'validator-verdicts.json') (Build-ValidatorGolden)
Write-JsonFile (Join-Path $exp 'grid-cases.json') (Build-GridCases)
$recon = Build-Reconciliation
Write-JsonFile (Join-Path $exp 'reconciliation.json') ([ordered]@{
    description = 'Reconciliation findings per scenario (see scenarios\reconciliation-scenarios.md for the rule definitions). The rule oracle in generator\lib\Golden.ps1 produced these and the generator refuses to write them if they differ from the intended result of each scenario.'
    scenarios = $recon }) 10
Write-JsonFile (Join-Path $exp 'ewcr-matching-cases.json') $matching
Write-JsonFile (Join-Path $exp 'read-only-guard-cases.json') $guard
Write-JsonFile (Join-Path $exp 'rptdef-parser-cases.json') $parser
Write-JsonFile (Join-Path $exp 'due-date-cases.json') (Build-DueDateCases)
Write-JsonFile (Join-Path $exp 'export-cases.json') (Build-ExportCases)
Write-JsonFile (Join-Path $exp 'status-role-mapping.json') (Build-StatusRoleMapping)
Log 'golden files written'

# ---------------------------------------------------------------- scenarios doc ----------
. (Join-Path $lib 'ScenarioDoc.ps1')
Write-ScenarioDocs $OutDir $recon

# ---------------------------------------------------------------- manifest ----------
$tableCounts = [ordered]@{}
foreach ($tn in ($script:AcrsTables + $script:ErnieTables)) { $tableCounts[$tn] = @($script:T[$tn]).Count }
$manifest = [ordered]@{
    description = 'Mock data package for the EWCR Developer Workbench. All data is invented. Used by Ewcr.Infrastructure.Fakes (this folder as tests/fixtures/).'
    anchorDate = '2026-12-18'; anchorLocalTime = '2026-12-18T08:00:00'; anchorUtc = '2026-12-18T13:00:00Z'; utcOffsetAssumed = '-05:00 (America/New_York, standard time)'
    currentUser = [ordered]@{ login = $script:CurrentUserLogin; usrName = $script:CurrentUserName }
    seed = $Seed; generator = 'generator/New-MockData.ps1'; ewcrRange = '90001-90160 (plus 90161 = tracker-only EWCR that is deliberately not in ACRS)'
    tables = $tableCounts
    jsonFiles = $counts
    people = @($script:People).Count
    requests = @($script:T.tblRequests).Count
    gitCommits = $script:GitExpected.counts.commits
}
Write-JsonFile (Join-Path $OutDir 'json\manifest.json') $manifest 6
Log ("done. {0} files written. Tables: {1}" -f $script:WrittenFiles.Count, (($tableCounts.GetEnumerator() | ForEach-Object { "$($_.Key)=$($_.Value)" }) -join ', '))
