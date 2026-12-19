<#
.SYNOPSIS
  Creates, checks or drops the two LOCAL mock databases EwcrMockAcrs and EwcrMockErnie on (localdb)\MSSQLLocalDB.

.DESCRIPTION
  -Create  runs 01..04 (drops and re-creates the two databases first), then prints row counts per table.
  -Verify  cross-checks the golden files against the real SQL Server engine (counts, My Current Work, status counts, peer-review queue,
           due counts, and EVERY saved report: report SQL is built from the catalog in the database, GETDATE() is replaced by the anchor time,
           row order and the first rows' cell values must equal expected\saved-reports.json).
  -Drop    drops both databases.
  -Counts  prints row counts only.
  Works with System.Data.SqlClient (Windows PowerShell 5.1 and PowerShell 7) or Microsoft.Data.SqlClient. No sqlcmd / Invoke-Sqlcmd needed.

  SAFETY: refuses any server that is not (localdb)\<instance>, and only ever touches the databases EwcrMockAcrs and EwcrMockErnie.
  A read-only login is not possible on LocalDB: the application's integration tests must still go through the app's own read-only guard
  (SELECT/WITH only, always-rollback transaction) exactly as against the real sources.

.EXAMPLE
  pwsh -File .\sql\Invoke-MockDb.ps1 -Create
  pwsh -File .\sql\Invoke-MockDb.ps1 -Verify
  pwsh -File .\sql\Invoke-MockDb.ps1 -Drop
#>
[CmdletBinding()]
param(
    [switch]$Create,
    [switch]$Drop,
    [switch]$Verify,
    [switch]$Counts,
    [string]$Server = '(localdb)\MSSQLLocalDB'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$AllowedDbs = @('EwcrMockAcrs', 'EwcrMockErnie')
if ($Server -notmatch '^\(localdb\)\\[A-Za-z0-9_.-]+$') { throw "Refusing server '$Server': only (localdb)\<instance> is allowed for the mock databases." }
if (-not ($Create -or $Drop -or $Verify -or $Counts)) { $Counts = $true }

# ---- SqlClient flavour ----
$ns = $null
foreach ($candidate in 'System.Data.SqlClient', 'Microsoft.Data.SqlClient') {
    if ([type]::GetType("$candidate.SqlConnection, $candidate", $false)) { $ns = $candidate; break }
    try { Add-Type -AssemblyName $candidate -ErrorAction Stop; if ([type]::GetType("$candidate.SqlConnection, $candidate", $false)) { $ns = $candidate; break } } catch { }
}
if (-not $ns) { throw 'Neither System.Data.SqlClient nor Microsoft.Data.SqlClient could be loaded in this PowerShell.' }

function New-Conn([string]$Db) {
    $cs = "Server=$Server;Integrated Security=true;Initial Catalog=$Db;Connect Timeout=30;TrustServerCertificate=true"
    $c = New-Object ($ns + '.SqlConnection') $cs
    $c.Open()
    return $c
}
function Invoke-NonQuery($Conn, [string]$Sql) {
    $cmd = $Conn.CreateCommand(); $cmd.CommandText = $Sql; $cmd.CommandTimeout = 180
    [void]$cmd.ExecuteNonQuery()
}
function Invoke-Scalar($Conn, [string]$Sql) {
    $cmd = $Conn.CreateCommand(); $cmd.CommandText = $Sql; $cmd.CommandTimeout = 60
    return $cmd.ExecuteScalar()
}
function Invoke-Rows($Conn, [string]$Sql, [hashtable]$Params = @{}) {
    $cmd = $Conn.CreateCommand(); $cmd.CommandText = $Sql; $cmd.CommandTimeout = 60
    foreach ($k in $Params.Keys) {
        $p = $cmd.CreateParameter(); $p.ParameterName = $k
        $v = $Params[$k]
        if ($v -is [datetime]) { $p.DbType = [System.Data.DbType]::DateTime2 }
        elseif ($v -is [string]) { $p.DbType = [System.Data.DbType]::String }
        $p.Value = $v
        [void]$cmd.Parameters.Add($p)
    }
    $r = $cmd.ExecuteReader()
    $rows = New-Object System.Collections.ArrayList
    try {
        while ($r.Read()) {
            $vals = New-Object object[] $r.FieldCount
            [void]$r.GetValues($vals)
            [void]$rows.Add($vals)
        }
    } finally { $r.Dispose() }
    return , $rows
}
function Invoke-SqlFile([string]$Path) {
    $text = [System.IO.File]::ReadAllText($Path)
    $batches = [regex]::Split($text, '(?im)^\s*GO\s*$') | Where-Object { $_.Trim() }
    $conn = New-Conn 'master'
    try {
        $n = 0
        foreach ($b in $batches) { Invoke-NonQuery $conn $b; $n++ }
        Write-Host ("  ran {0} ({1} batches)" -f (Split-Path -Leaf $Path), $n)
    } finally { $conn.Dispose() }
}
function Show-Counts {
    foreach ($db in $AllowedDbs) {
        $exists = $false
        $m = New-Conn 'master'
        try { $id = Invoke-Scalar $m "SELECT DB_ID(N'$db')"; $exists = ($null -ne $id) -and ($id -isnot [System.DBNull]) } finally { $m.Dispose() }
        if (-not $exists) { Write-Host "  [$db] does not exist"; continue }
        $c = New-Conn $db
        try {
            $names = Invoke-Rows $c "SELECT name FROM sys.tables ORDER BY name"
            Write-Host "  [$db]"
            foreach ($row in $names) { $cnt = Invoke-Scalar $c ("SELECT COUNT(*) FROM dbo.[" + $row[0] + "]"); Write-Host ("    {0,-24} {1,6}" -f $row[0], $cnt) }
        } finally { $c.Dispose() }
    }
}
function Drop-Dbs {
    $m = New-Conn 'master'
    try {
        foreach ($db in $AllowedDbs) {
            $id = Invoke-Scalar $m "SELECT DB_ID(N'$db')"
            if ($id -isnot [System.DBNull] -and $null -ne $id) {
                Invoke-NonQuery $m "ALTER DATABASE [$db] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [$db];"
                Write-Host "  dropped [$db]"
            } else { Write-Host "  [$db] was not there" }
        }
    } finally { $m.Dispose() }
}

if ($Create) {
    Write-Host "Creating mock databases on $Server (driver: $ns)"
    foreach ($f in '01-create-acrs.sql', '02-seed-acrs.sql', '03-create-ernie.sql', '04-seed-ernie.sql') { Invoke-SqlFile (Join-Path $PSScriptRoot $f) }
    Show-Counts
}

if ($Verify) {
    . (Join-Path $root 'generator\lib\Common.ps1')
    . (Join-Path $root 'generator\lib\Schema.ps1')
    . (Join-Path $root 'generator\lib\Report-Engine.ps1')
    $null = Load-Schema (Join-Path $root 'contracts')
    function Read-Json([string]$p) {
        $raw = Get-Content -LiteralPath $p -Raw -Encoding UTF8
        if ((Get-Command ConvertFrom-Json).Parameters.ContainsKey('DateKind')) { return $raw | ConvertFrom-Json -DateKind String }
        return $raw | ConvertFrom-Json
    }
    $script:pass = 0; $script:fail = 0
    function Check([string]$name, [bool]$ok, [string]$detail = '') {
        if ($ok) { $script:pass++; Write-Host "  PASS  $name" } else { $script:fail++; Write-Host "  FAIL  $name  $detail" -ForegroundColor Red }
    }
    $manifest = Read-Json (Join-Path $root 'json\manifest.json')
    $acrs = New-Conn 'EwcrMockAcrs'
    $ernie = New-Conn 'EwcrMockErnie'
    try {
        # 1. counts
        foreach ($p in $manifest.tables.PSObject.Properties) {
            $c = if ($p.Name -eq 'tblUserNew') { $ernie } else { $acrs }
            $n = [int](Invoke-Scalar $c "SELECT COUNT(*) FROM dbo.[$($p.Name)]")
            Check "row count $($p.Name) = $($p.Value)" ($n -eq [int]$p.Value) "got $n"
        }
        # 2. My Current Work (port of acrs\my-current-work.sql)
        $golden = Read-Json (Join-Path $root 'expected\my-current-work.json')
        $sql = @"
SELECT r.reqId, m.role, m.currentRole FROM dbo.tblRequests r
JOIN (SELECT a.intSysId, a.role, a.currentRole FROM dbo.tblRequestAssignments a WHERE a.usrName = (SELECT TOP 1 usrName FROM dbo.tblUsers WHERE loginName LIKE N'%' + @login)) m ON m.intSysId = r.intSysId
WHERE r.dateImplemented IS NULL ORDER BY m.currentRole DESC, r.targetDate, r.reqId
"@
        $rows = Invoke-Rows $acrs $sql @{ '@login' = 'N900001' }
        $got = @($rows | ForEach-Object { [string][int]$_[0] + '/' + $_[1] }) -join ','
        $want = @($golden.rows | ForEach-Object { [string]$_.reqId + '/' + $_.role }) -join ','
        Check 'My Current Work rows and order (port of my-current-work.sql)' ($got -eq $want) "got [$got] want [$want]"
        # 3. status counts
        $bs = Read-Json (Join-Path $root 'expected\by-status.json')
        $rows = Invoke-Rows $acrs 'SELECT [system], [status], COUNT(*), SUM(CASE WHEN reqState = N''Open'' THEN 1 ELSE 0 END) FROM dbo.tblRequests GROUP BY [system], [status]'
        $sqlMap = @{}; foreach ($r in $rows) { $sqlMap[$r[0] + '|' + $r[1]] = [int]$r[2] }
        $okAll = $true; $detail = ''
        foreach ($sys in $bs.perSystem.PSObject.Properties) { foreach ($s in $sys.Value) { $k = $sys.Name + '|' + $s.status; $g = if ($sqlMap.ContainsKey($k)) { $sqlMap[$k] } else { 0 }; if ($g -ne [int]$s.total) { $okAll = $false; $detail += " $k sql=$g golden=$($s.total);" } } }
        Check 'status counts per system equal expected\by-status.json' $okAll $detail
        # 4. due counts (open requests)
        $dc = Read-Json (Join-Path $root 'expected\due-counts.json')
        $q = "SELECT SUM(CASE WHEN targetDate < '2026-12-18' THEN 1 ELSE 0 END), SUM(CASE WHEN targetDate = '2026-12-18' THEN 1 ELSE 0 END), SUM(CASE WHEN targetDate > '2026-12-18' AND targetDate <= '2026-12-25' THEN 1 ELSE 0 END), SUM(CASE WHEN targetDate > '2026-12-25' THEN 1 ELSE 0 END), SUM(CASE WHEN targetDate IS NULL THEN 1 ELSE 0 END) FROM dbo.tblRequests WHERE reqState = N'Open'"
        $r = (Invoke-Rows $acrs $q)[0]
        $a = $dc.allOpenRequests
        Check 'due counts overdue/today/within7/later/noDate' (([int]$r[0] -eq $a.overdue.count) -and ([int]$r[1] -eq $a.dueToday.count) -and ([int]$r[2] -eq $a.dueWithin7Days.count) -and ([int]$r[3] -eq $a.later.count) -and ([int]$r[4] -eq $a.noDate.count)) ("sql: " + (($r | ForEach-Object { $_ }) -join ','))
        # 5. peer review queue
        $pq = Read-Json (Join-Path $root 'expected\peer-review-queue.json')
        $q = @"
SELECT r.reqId, DATEDIFF(hour, m.enteredDateGMT, CONVERT(datetime2(0), '2026-12-18T13:00:00')) / 24 AS waitingDays
FROM dbo.tblRequests r
JOIN dbo.tblRequestMilestones m ON m.intSysId = r.intSysId AND m.status = r.status AND m.seq = (SELECT MAX(seq) FROM dbo.tblRequestMilestones x WHERE x.intSysId = r.intSysId AND x.status = r.status)
WHERE r.status = N'Pending Programming Peer Review' AND r.reqState = N'Open' ORDER BY waitingDays DESC, r.reqId
"@
        $rows = Invoke-Rows $acrs $q
        $got = @($rows | ForEach-Object { [string][int]$_[0] + ':' + [int]$_[1] }) -join ','
        $want = @($pq.rows | ForEach-Object { [string]$_.reqId + ':' + $_.waitingDays }) -join ','
        Check 'peer-review queue reqIds and waiting days' ($got -eq $want) "got [$got]"
        # 6. saved reports against the real engine
        $catalog = @{}
        foreach ($row in (Invoke-Rows $acrs 'SELECT fldName, fldType, sqlFldName FROM dbo.tblReportFields')) {
            $catalog[[string]$row[0]] = @{ Fld = [string]$row[0]; Type = [string]$row[1]; Sql = [string]$row[2]; Verdict = (Test-SqlExpr ([string]$row[2])) }
        }
        $reports = (Read-Json (Join-Path $root 'expected\saved-reports.json')).reports
        $users = @{}; foreach ($u in (Invoke-Rows $acrs 'SELECT usrId, usrName FROM dbo.tblUsers')) { $users[[int]$u[0]] = [string]$u[1] }
        $from = 'FROM dbo.tblRequests r LEFT JOIN dbo.tblRequestDateTime dt ON dt.intSysId = r.intSysId LEFT JOIN dbo.tblReleases rl ON rl.releaseDesc = r.releaseDesc'
        foreach ($def in (Invoke-Rows $acrs 'SELECT rptId, rptType, usrId, rptDef FROM dbo.tblReportDefs ORDER BY rptId')) {
            $id = [int]$def[0]; $type = [string]$def[1]; $usr = [int]$def[2]; $text = if ($def[3] -is [System.DBNull]) { '' } else { [string]$def[3] }
            $g = $reports | Where-Object { [int]$_.rptId -eq $id }
            if ($g.status -ne 'Ok') { Check "report $id ($($g.rptDesc)) is $($g.status): the engine must not run it" $true; continue }
            $parsed = Parse-RptDef $text
            $b = Build-ReportSql $parsed $catalog '2026-12-18T08:00:00' $users[$usr] $type
            $params = @{ '@asOf' = [datetime]::new(2026, 12, 18, 8, 0, 0) }
            foreach ($k in $b.Params.Keys) { $params[$k] = $b.Params[$k] }
            $ex = [regex]::Replace((($b.Select | ForEach-Object { $_ }) -join ', '), '(?i)GETDATE\(\)', '@asOf')
            $where = [regex]::Replace((($b.Where) -join ' AND '), '(?i)GETDATE\(\)', '@asOf')
            $order = [regex]::Replace((($b.Order) -join ', '), '(?i)GETDATE\(\)', '@asOf')
            $baseFrom = $from
            $defaultOrder = $order
            if ($type -eq 'M') {
                $baseFrom = "FROM dbo.tblRequests r JOIN (SELECT intSysId, MAX(CAST(currentRole AS int)) AS cur FROM dbo.tblRequestAssignments WHERE usrName = @owner GROUP BY intSysId) mm ON mm.intSysId = r.intSysId LEFT JOIN dbo.tblRequestDateTime dt ON dt.intSysId = r.intSysId LEFT JOIN dbo.tblReleases rl ON rl.releaseDesc = r.releaseDesc"
                $where = if ($where) { "r.dateImplemented IS NULL AND $where" } else { 'r.dateImplemented IS NULL' }
                if ($parsed.Sort.Count -eq 0) { $order = 'mm.cur DESC, r.[targetDate] ASC, r.[reqId] ASC' }
                $params['@owner'] = $users[$usr]
            }
            elseif ($type -eq 'A') {
                $baseFrom = "FROM dbo.tblRequests r JOIN (SELECT DISTINCT intSysId FROM dbo.tblRequestAssignments WHERE usrName = @owner) mm ON mm.intSysId = r.intSysId LEFT JOIN dbo.tblRequestDateTime dt ON dt.intSysId = r.intSysId LEFT JOIN dbo.tblReleases rl ON rl.releaseDesc = r.releaseDesc"
                $params['@owner'] = $users[$usr]
            }
            $stmt = 'SELECT r.[reqId] AS __id' + $(if ($ex) { ', ' + $ex } else { '' }) + " $baseFrom" + $(if ($where) { " WHERE $where" } else { '' }) + " ORDER BY $order"
            try {
                $rows = Invoke-Rows $acrs $stmt $params
                $gotIds = @($rows | ForEach-Object { [int]$_[0] })
                $wantIds = @($g.rows | ForEach-Object { [int]$_ })
                $same = ($gotIds -join ',') -eq ($wantIds -join ',')
                Check "report $id '$($g.rptDesc)' rows and order ($($wantIds.Count) rows)" $same ("sql: [" + ($gotIds -join ',') + "]")
                # first rows' cells
                if ($same -and $g.firstRows) {
                    $cols = @($g.columns | ForEach-Object { $_.field }); $cellOk = $true; $why = ''
                    for ($ri = 0; $ri -lt @($g.firstRows).Count; $ri++) {
                        for ($ci = 0; $ci -lt $cols.Count; $ci++) {
                            $fld = $catalog[$cols[$ci]]; $sv = $rows[$ri][$ci + 1]; $gv = $g.firstRows[$ri].cells.($cols[$ci])
                            $a = if ($sv -is [System.DBNull]) { $null } else { $sv }
                            $match = $false
                            if ($null -eq $a -or $null -eq $gv) { $match = ($null -eq $a -and $null -eq $gv) }
                            elseif ($fld.Type -eq 'D') { $match = ((([datetime]$a).ToString('yyyy-MM-dd')) -eq ([string]$gv).Substring(0, 10)) }
                            elseif ($fld.Type -eq 'B') { $match = ([bool]$a -eq [bool]$gv) }
                            elseif ($fld.Type -eq 'I' -or $fld.Type -eq 'R') { $match = ([math]::Abs([double]$a - [double]$gv) -lt 0.000001) }
                            else { $match = ([string]$a -ceq [string]$gv) }
                            if (-not $match) { $cellOk = $false; $why += " row$ri $($cols[$ci]): sql=[$a] golden=[$gv];" }
                        }
                    }
                    Check "report $id first rows cell values (types, calculated fields)" $cellOk $why
                }
            } catch { Check "report $id '$($g.rptDesc)' runs on SQL Server" $false $_.Exception.Message }
        }
    } finally { $acrs.Dispose(); $ernie.Dispose() }
    Write-Host ("Verify: {0} passed, {1} failed" -f $script:pass, $script:fail)
    if ($script:fail -gt 0) { exit 1 }
}

if ($Counts -and -not $Create) { Write-Host "Row counts on $Server"; Show-Counts }

if ($Drop) {
    Write-Host "Dropping mock databases on $Server"
    Drop-Dbs
}
