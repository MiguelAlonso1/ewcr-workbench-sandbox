<#
.SYNOPSIS
  Creates a throwaway git repository for the EWCR Workbench git-adapter tests (mock data, no real code).

.DESCRIPTION
  Builds, under -Path:
    origin.git   bare "remote" (this is what 'origin/master' points at)
    work         the developer clone  (master tracking origin/master)  <- point the git adapter here
    work2        a second clone used only to create commits "made by someone else" on origin/master
  Every commit uses fixed author/committer names, e-mails, dates and time zone, so the SHAs are the same on every run
  (they only depend on the git version for the commit encoding, which has been stable for years).
  The script NEVER touches any other repository: it refuses a -Path inside an existing git work tree, ignores the
  user's and system git config (GIT_CONFIG_GLOBAL = empty file, GIT_CONFIG_NOSYSTEM=1) and never runs a network command
  (origin is a local folder).

  Prints a summary and writes the expected results to -ExpectedOut (default: git\expected-commits.json).

.EXAMPLE
  pwsh -File .\New-MockRepo.ps1 -Path $env:TEMP\ewcr-mock-repo
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Path,
    [string]$ExpectedOut = (Join-Path $PSScriptRoot 'expected-commits.json'),
    [switch]$Quiet
)

$ErrorActionPreference = 'Stop'
$inv = [System.Globalization.CultureInfo]::InvariantCulture

# ---------- safety ----------
$full = [System.IO.Path]::GetFullPath($Path)
if (Test-Path -LiteralPath $full) {
    if (@(Get-ChildItem -LiteralPath $full -Force).Count -gt 0) { throw "Refusing to use a non-empty folder: $full" }
}
$probe = $full
while ($probe) {
    if (Test-Path -LiteralPath (Join-Path $probe '.git')) { throw "Refusing to create a repository inside another git work tree: $probe" }
    $parent = Split-Path -Parent $probe
    if ($parent -eq $probe) { break }
    $probe = $parent
}
New-Item -ItemType Directory -Force -Path $full | Out-Null
$originPath = Join-Path $full 'origin.git'
$workPath   = Join-Path $full 'work'
$work2Path  = Join-Path $full 'work2'

# ---------- git isolation ----------
$emptyCfg = Join-Path $full 'empty.gitconfig'
[System.IO.File]::WriteAllText($emptyCfg, '')
$saved = @{}
foreach ($k in 'GIT_CONFIG_GLOBAL','GIT_CONFIG_NOSYSTEM','GIT_TERMINAL_PROMPT','GIT_AUTHOR_NAME','GIT_AUTHOR_EMAIL','GIT_AUTHOR_DATE','GIT_COMMITTER_NAME','GIT_COMMITTER_EMAIL','GIT_COMMITTER_DATE') {
    $saved[$k] = [Environment]::GetEnvironmentVariable($k, 'Process')
}
$env:GIT_CONFIG_GLOBAL = $emptyCfg
$env:GIT_CONFIG_NOSYSTEM = '1'
$env:GIT_TERMINAL_PROMPT = '0'

function Invoke-Git {
    param([string]$Dir, [string[]]$GitArgs, [switch]$AllowFail)
    $out = & git -C $Dir @GitArgs 2>&1
    $code = $LASTEXITCODE
    $text = (@($out) | ForEach-Object { "$_" }) -join "`n"
    if ($code -ne 0 -and -not $AllowFail) { throw "git $($GitArgs -join ' ') failed ($code): $text" }
    if ($AllowFail) { return [pscustomobject]@{ Code = $code; Out = $text } }
    return $text
}

$authors = @{
    dev  = @{ Name = 'Test Developer'; Email = 'n900001@example.test' }
    jose = @{ Name = 'Jose Munoz';     Email = 'n900002@example.test' }
    sean = @{ Name = "Sean O'Brien";   Email = 'n900003@example.test' }
    anne = @{ Name = 'Anne-Marie Dupont'; Email = 'n900004@example.test' }
}
$labels = [ordered]@{}   # sha -> ref label

function Set-CommitEnv([string]$who, [string]$when) {
    $a = $authors[$who]
    $env:GIT_AUTHOR_NAME = $a.Name;    $env:GIT_AUTHOR_EMAIL = $a.Email;    $env:GIT_AUTHOR_DATE = $when
    $env:GIT_COMMITTER_NAME = $a.Name; $env:GIT_COMMITTER_EMAIL = $a.Email; $env:GIT_COMMITTER_DATE = $when
}

function New-MockCommit {
    param([string]$Dir, [string]$Ref, [string]$Subject, [string]$When, [string]$Who, [hashtable]$Files, [string]$Gitlink, [string]$Body)
    Set-CommitEnv $Who $When
    $paths = @()
    foreach ($rel in $Files.Keys | Sort-Object) {
        $abs = Join-Path $Dir $rel
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $abs) | Out-Null
        [System.IO.File]::AppendAllText($abs, $Files[$rel])   # UTF-8 without BOM, LF only
        $paths += $rel
    }
    if ($paths.Count -gt 0) { Invoke-Git $Dir (@('add', '--') + $paths) | Out-Null }
    if ($Gitlink) { Invoke-Git $Dir @('update-index', '--add', '--cacheinfo', "160000,$Gitlink,Mock.ERNIE_V4") | Out-Null }
    $msgArgs = @('commit', '--quiet', '--no-gpg-sign', '-m', $Subject)
    if ($Body) { $msgArgs += @('-m', $Body) }
    Invoke-Git $Dir $msgArgs | Out-Null
    $sha = (Invoke-Git $Dir @('rev-parse', 'HEAD')).Trim()
    $script:labels[$sha] = $Ref
    return $sha
}

function Merge-Origin {
    param([string]$Dir, [string]$Ref, [string]$Subject, [string]$When, [string]$Who)
    Set-CommitEnv $Who $When
    Invoke-Git $Dir @('fetch', '--quiet', 'origin') | Out-Null
    Invoke-Git $Dir @('merge', '--quiet', '--no-ff', '--no-gpg-sign', '-m', $Subject, 'origin/master') | Out-Null
    $sha = (Invoke-Git $Dir @('rev-parse', 'HEAD')).Trim()
    $script:labels[$sha] = $Ref
    return $sha
}

function Line([string]$s) { return $s + "`n" }
function FormFile([string]$n) { return "src/MockForm$n.txt" }

try {
    # ---------- remote + developer clone ----------
    Invoke-Git $full @('init', '--quiet', '--bare', '-b', 'master', $originPath) | Out-Null
    Invoke-Git $full @('init', '--quiet', '-b', 'master', $workPath) | Out-Null
    foreach ($d in $workPath) {
        Invoke-Git $d @('config', 'core.autocrlf', 'false') | Out-Null
        Invoke-Git $d @('config', 'commit.gpgsign', 'false') | Out-Null
        Invoke-Git $d @('config', 'user.useConfigOnly', 'false') | Out-Null
        Invoke-Git $d @('remote', 'add', 'origin', $originPath) | Out-Null
    }
    New-Item -ItemType Directory -Force -Path (Join-Path $workPath 'Mock.ERNIE_V4') | Out-Null   # empty = not-initialised submodule

    $gitmodules = (Line '[submodule "Mock.ERNIE_V4"]') + (Line "`tpath = Mock.ERNIE_V4") + (Line "`turl = https://example.test/mock/ERNIE_V4.git") + (Line "`tbranch = mock_r2701")
    $sub1 = '1111111111111111111111111111111111111111'
    $sub2 = '2222222222222222222222222222222222222222'

    # c0 root
    $c0 = New-MockCommit $workPath 'c-root' 'Initial mock repository' '2026-11-02T09:00:00-05:00' 'dev' @{
        'README.md' = (Line '# Mock ERNIE Web repository') + (Line 'Throwaway repository for the EWCR Workbench tests. Contains no real code.')
        '.gitmodules' = $gitmodules
    } $sub1

    # first batch on master
    $c1 = New-MockCommit $workPath 'c-90006-a' 'EWCR 90006 - Run Phase III review process prompt on frmMockForm006' '2026-12-08T10:00:00-05:00' 'sean' @{ (FormFile '006') = (Line 'phase III first pass') }
    $c2 = New-MockCommit $workPath 'c-90019-a' 'EWCR 90019 - Run Phase III review process prompt on frmMockForm019' '2026-12-09T11:30:00-05:00' 'dev' @{ (FormFile '019') = (Line 'phase III') }
    $c3 = New-MockCommit $workPath 'c-90001-a' 'EWCR 90001 - Run Phase III review process prompt on frmMockForm001' '2026-12-10T09:15:00-05:00' 'dev' @{ (FormFile '001') = (Line 'phase III') }
    $c4 = New-MockCommit $workPath 'c-90002-a' 'EWCR 90002: Run Phase III review process prompt on frmMockForm002' '2026-12-11T14:20:00-05:00' 'jose' @{ (FormFile '002') = (Line 'phase III') }
    $c5 = New-MockCommit $workPath 'c-90003-a' 'EWCR 90003 : Run Phase III review process prompt on frmMockForm003' '2026-12-11T16:45:00-05:00' 'sean' @{ (FormFile '003') = (Line 'phase III') }
    Invoke-Git $workPath @('push', '--quiet', '-u', 'origin', 'master') | Out-Null

    # someone else pushes to origin/master (second clone)
    Invoke-Git $full @('clone', '--quiet', $originPath, $work2Path) | Out-Null
    Invoke-Git $work2Path @('config', 'core.autocrlf', 'false') | Out-Null
    Invoke-Git $work2Path @('config', 'commit.gpgsign', 'false') | Out-Null
    $w1 = New-MockCommit $work2Path 'c-90008-a' 'EWCR 90008 - Run Phase III review process prompt on frmMockForm008' '2026-12-12T10:10:00-05:00' 'anne' @{ (FormFile '008') = (Line 'phase III') }
    $w2 = New-MockCommit $work2Path 'c-90014-a' 'EWCR 90014 - Run Phase III review process prompt on frmMockForm014' '2026-12-12T15:30:00-05:00' 'anne' @{ (FormFile '014') = (Line 'phase III') }
    Invoke-Git $work2Path @('push', '--quiet', 'origin', 'master') | Out-Null

    # developer: local commit (lower case, no space), then merge origin/master
    $c6 = New-MockCommit $workPath 'c-90004-a' 'ewcr90004 Run Phase III review process prompt on frmMockForm004' '2026-12-14T09:40:00-05:00' 'dev' @{ (FormFile '004') = (Line 'phase III') }
    $m1 = Merge-Origin $workPath 'm-origin-1' 'Merge origin/master into master' '2026-12-14T10:05:00-05:00' 'dev'
    Invoke-Git $workPath @('push', '--quiet', 'origin', 'master') | Out-Null

    # local commits (not pushed yet)
    $c7 = New-MockCommit $workPath 'c-90009-90010' 'EWCR 90009 and EWCR 90010 - Extract shared MockGrid helper' '2026-12-14T13:00:00-05:00' 'dev' @{ 'src/MockGrid.txt' = (Line 'shared helper') } $null 'One commit that references two EWCRs.'
    $c8 = New-MockCommit $workPath 'c-90011-a' 'EWCR 90011 - Update Mock.ERNIE_V4 submodule pointer and run Phase III review process prompt on frmMockForm011' '2026-12-15T09:00:00-05:00' 'jose' @{ (FormFile '011') = (Line 'phase III') } $sub2
    $c9 = New-MockCommit $workPath 'c-90006-b' 'EWCR 90006 - Rework after review round 1 on frmMockForm006' '2026-12-15T15:10:00-05:00' 'sean' @{ (FormFile '006') = (Line 'rework round 1') }

    # someone else pushes a commit without an EWCR in the subject
    Invoke-Git $work2Path @('pull', '--quiet', '--ff-only', 'origin', 'master') | Out-Null
    $w3 = New-MockCommit $work2Path 'c-docs-a' 'Update mock documentation index' '2026-12-15T12:00:00-05:00' 'anne' @{ 'docs/index.txt' = (Line 'index') }
    Invoke-Git $work2Path @('push', '--quiet', 'origin', 'master') | Out-Null

    # developer: another local commit, then merge origin/master (merge subject mentions an EWCR)
    $c10 = New-MockCommit $workPath 'c-90015-a' 'EWCR 90015 - Run Phase III review process prompt on frmMockForm015' '2026-12-16T10:00:00-05:00' 'dev' @{ (FormFile '015') = (Line 'phase III') }
    $m2 = Merge-Origin $workPath 'm-origin-2' 'Merge origin/master into EWCR 90004 rework' '2026-12-16T16:30:00-05:00' 'dev'
    Invoke-Git $workPath @('push', '--quiet', 'origin', 'master') | Out-Null

    # branch-only commits (never merged)
    Invoke-Git $workPath @('checkout', '--quiet', '-b', 'EWCR/90005-MockForm-P3') | Out-Null
    $b1 = New-MockCommit $workPath 'c-90005-a' 'EWCR 90005 - Run Phase III review process prompt on frmMockForm005' '2026-12-17T09:00:00-05:00' 'dev' @{ (FormFile '005') = (Line 'phase III on branch') }
    Invoke-Git $workPath @('push', '--quiet', '-u', 'origin', 'EWCR/90005-MockForm-P3') | Out-Null
    Invoke-Git $workPath @('checkout', '--quiet', 'master') | Out-Null
    Invoke-Git $workPath @('checkout', '--quiet', '-b', 'EWCR/90012-MockForm-review') | Out-Null
    $b2 = New-MockCommit $workPath 'c-90012-a' 'EWCR 90012 - Peer review notes for frmMockForm012' '2026-12-17T10:30:00-05:00' 'jose' @{ 'docs/review/MockForm012/review.txt' = (Line 'review notes') }
    Invoke-Git $workPath @('push', '--quiet', '-u', 'origin', 'EWCR/90012-MockForm-review') | Out-Null
    Invoke-Git $workPath @('checkout', '--quiet', 'master') | Out-Null
    Invoke-Git $workPath @('fetch', '--quiet', 'origin') | Out-Null

    # ---------- collect facts from the real repository ----------
    $matchRx = [regex]'(?i)(?<![A-Za-z0-9])EWCR\s*[:#-]?\s*(\d{5})(?!\d)'
    $sep = [string][char]0x1f
    $logLines = (Invoke-Git $workPath @('log', '--all', '--date-order', "--format=%H$sep%P$sep%an$sep%aI$sep%s")) -split "`n"
    $commits = @()
    foreach ($line in $logLines) {
        if (-not $line.Trim()) { continue }
        $p = $line -split [regex]::Escape($sep)
        $sha = $p[0]
        $parents = @(); if ($p[1]) { $parents = @($p[1] -split ' ') }
        $subject = $p[4]
        $ewcrs = @($matchRx.Matches($subject) | ForEach-Object { $_.Groups[1].Value } | Select-Object -Unique)
        $anc = Invoke-Git $workPath @('merge-base', '--is-ancestor', $sha, 'origin/master') -AllowFail
        $brOut = Invoke-Git $workPath @('branch', '-a', '--contains', $sha, '--format=%(refname:short)')
        $branches = @(($brOut -split "`n") | ForEach-Object { $_.Trim() } | Where-Object { $_ -and $_ -ne 'origin' -and $_ -ne 'origin/HEAD' } | Sort-Object)
        $raw = Invoke-Git $workPath @('diff-tree', '-r', '--root', '--no-commit-id', $sha)
        $sm = $null
        foreach ($rl in ($raw -split "`n")) {
            if ($rl -match '^:(\d{6}) (\d{6}) ([0-9a-f]{40}) ([0-9a-f]{40}) (\w)\t(.+)$' -and ($Matches[1] -eq '160000' -or $Matches[2] -eq '160000')) {
                $old = $Matches[3]; $new = $Matches[4]
                $sm = [ordered]@{ path = $Matches[6]; change = $(if ($Matches[5] -eq 'A') { 'added' } else { 'modified' }); oldSha = $(if ($old -match '^0+$') { $null } else { $old }); newSha = $new }
            }
        }
        $commits += [ordered]@{
            ref = $labels[$sha]; sha = $sha; parents = $parents; isMerge = ($parents.Count -gt 1)
            authorName = $p[2]; authorDate = $p[3]; subject = $subject
            ewcrs = $ewcrs; onMaster = ($anc.Code -eq 0); branches = $branches; submoduleChange = $sm
        }
    }
    $commits = @($commits | Sort-Object { $_.authorDate }, { $_.ref })

    $byEwcr = [ordered]@{}
    $allNums = @($commits | ForEach-Object { $_.ewcrs } | Sort-Object -Unique)
    foreach ($n in $allNums) {
        $cs = @($commits | Where-Object { $_.ewcrs -contains $n } | Sort-Object { $_.authorDate })
        # commit sets: consecutive referencing commits more than 2 days apart start a new set
        $sets = @(); $cur = @(); $prev = $null
        foreach ($c in ($cs | Where-Object { -not $_.isMerge })) {
            $d = [datetimeoffset]::Parse($c.authorDate, $inv)
            if ($prev -and (($d - $prev).TotalDays -gt 2)) { $sets += , @($cur); $cur = @() }
            $cur += $c.ref; $prev = $d
        }
        if ($cur.Count) { $sets += , @($cur) }
        $byEwcr[$n] = [ordered]@{
            commitRefs  = @($cs | ForEach-Object { $_.ref })
            anyOnMaster = [bool](@($cs | Where-Object { $_.onMaster }).Count)
            newestCommitDate = $cs[-1].authorDate
            commitSetsOnWorkCommits = $sets
        }
    }

    $headRefs = [ordered]@{}
    foreach ($r in 'master', 'origin/master', 'origin/EWCR/90005-MockForm-P3', 'origin/EWCR/90012-MockForm-review') {
        $headRefs[$r] = (Invoke-Git $workPath @('rev-parse', $r)).Trim()
    }

    $result = [ordered]@{
        description = 'Expected results for the git adapter tests against the repository created by New-MockRepo.ps1. SHAs are deterministic (fixed names, e-mails, dates, offsets).'
        anchorDate  = '2026-12-18'
        defaultBranch = 'master'
        matcher     = 'case-insensitive, not preceded by a letter/digit: EWCR, optional spaces, optional one of : # -, optional spaces, exactly 5 digits not followed by a digit'
        commitSetRule = 'work (non-merge) commits referencing the EWCR; a gap of more than 2 days between consecutive commits starts a new set'
        headRefs    = $headRefs
        counts      = [ordered]@{ commits = $commits.Count; merges = @($commits | Where-Object { $_.isMerge }).Count; onMaster = @($commits | Where-Object { $_.onMaster }).Count }
        commits     = $commits
        byEwcr      = $byEwcr
        notes       = @(
            'Mock.ERNIE_V4 is a gitlink (mode 160000) with no checked-out repository; it stands in for a real submodule pointer. Commit c-90011-a changes it (old 1111..., new 2222...).',
            'm-origin-1 is a merge of origin/master whose subject has no EWCR; m-origin-2 is a merge of origin/master whose subject mentions EWCR 90004 and must still be reported as a merge, not as work.',
            'c-90005-a and c-90012-a exist only on origin branches (onMaster = false).',
            'c-90009-90010 references two EWCRs and must be returned for both.'
        )
    }
    $json = $result | ConvertTo-Json -Depth 8
    [System.IO.File]::WriteAllText($ExpectedOut, $json + "`n", (New-Object System.Text.UTF8Encoding($false)))

    if (-not $Quiet) {
        Write-Host "Mock repository created: $workPath"
        Write-Host ("Commits: {0} (merges: {1}), on master: {2}" -f $commits.Count, $result.counts.merges, $result.counts.onMaster)
        Write-Host "Expected results written to: $ExpectedOut"
    }
    [pscustomobject]@{ Work = $workPath; Origin = $originPath; Commits = $commits.Count; ExpectedOut = $ExpectedOut }
}
finally {
    foreach ($k in $saved.Keys) { [Environment]::SetEnvironmentVariable($k, $saved[$k], 'Process') }
}
