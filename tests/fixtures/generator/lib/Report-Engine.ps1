# Reference implementation (the "oracle") of the ACRS-style report engine used to compute the golden files:
#   Parse-RptDef  : rptDef pipe format -> criteria / columns / sort / unknown segments
#   Test-SqlExpr  : expression allow-list validator for tblReportFields.sqlFldName
#   Run-Report    : evaluates a parsed definition against the in-memory mock tables
#   Build-ReportSql : builds the equivalent parameterised T-SQL (used by Invoke-MockDb.ps1 -Verify to cross-check the oracle on LocalDB)

$script:NowLocal = $script:AnchorLocal

# ------------------------------------------------------------------ catalog ----------
function New-Fld([string]$Fld, [string]$Type, [string]$Disp, [string]$Sql, [string]$Grp, [bool]$Def = $false, [bool]$Memo = $false, [scriptblock]$Ev, [bool]$Volatile = $false) {
    return @{ Fld = $Fld; Type = $Type; Disp = $Disp; Sql = $Sql; Grp = $Grp; Def = $Def; Memo = $Memo; Ev = $Ev; Volatile = $Volatile }
}

function Build-Catalog {
    $c = New-Object System.Collections.ArrayList
    $add = { param($f) [void]$c.Add($f) }
    # H overview
    & $add (New-Fld 'REQID' 'I' 'Req #' 'r.[reqId]' 'H' $true $false { $r.reqId })
    & $add (New-Fld 'SYSTEM' 'S' 'System' 'r.[system]' 'H' $true $false { $r.system })
    & $add (New-Fld 'REQSTATE' 'S' 'State' 'r.[reqState]' 'H' $true $false { $r.reqState })
    & $add (New-Fld 'STATUS' 'S' 'Status' 'r.[status]' 'H' $true $false { $r.status })
    & $add (New-Fld 'ENVIRONMENT' 'S' 'Environment' 'r.[environment]' 'H' $true $false { $r.environment })
    & $add (New-Fld 'PRIORITY' 'S' 'Priority' 'r.[priority]' 'H' $false $false { $r.priority })
    & $add (New-Fld 'TYPEOFCHANGE' 'S' 'Type Of Change' 'r.[typeOfChange]' 'H' $false $false { $r.typeOfChange })
    & $add (New-Fld 'REASON' 'S' 'Reason' 'r.[reason]' 'H' $false $false { $r.reason })
    & $add (New-Fld 'SIMPLEDESC' 'S' 'Description' 'r.[simpleDesc]' 'H' $true $false { $r.simpleDesc })
    & $add (New-Fld 'DETAILDESC' 'T' 'Detail Description' 'r.[detailDesc]' 'H' $false $true { $r.detailDesc })
    & $add (New-Fld 'REQUESTEDBY' 'S' 'Requested By' 'r.[requestedBy]' 'H' $false $false { $r.requestedBy })
    & $add (New-Fld 'ASSIGNEDTO' 'S' 'Assigned To' 'r.[assignedTo]' 'H' $true $false { $r.assignedTo })
    & $add (New-Fld 'ENTEREDDATE' 'D' 'Entered (UTC)' 'r.[enteredDateGMT]' 'H' $false $false { $r.enteredDateGMT })
    & $add (New-Fld 'LASTUPD' 'D' 'Last Updated (UTC)' 'r.[lastUpdGMT]' 'H' $false $false { $r.lastUpdGMT })
    # D development
    & $add (New-Fld 'PROGRAMMER' 'S' 'Programmer' 'r.[programmer]' 'D' $true $false { $r.programmer })
    & $add (New-Fld 'PGMRPEER' 'S' 'Peer Reviewer' 'r.[pgmrPeerReviewer]' 'D' $true $false { $r.pgmrPeerReviewer })
    & $add (New-Fld 'LEAD' 'S' 'Lead' 'r.[lead]' 'D' $false $false { $r.lead })
    & $add (New-Fld 'ESTPGMRHRS' 'R' 'Est Pgmr Hrs' 'dt.[estPgmrTime]' 'D' $false $false { if ($d) { $d.estPgmrTime } else { $null } })
    & $add (New-Fld 'ACTPGMRHRS' 'R' 'Act Pgmr Hrs' 'dt.[actPgmrTime]' 'D' $false $false { if ($d) { $d.actPgmrTime } else { $null } })
    & $add (New-Fld 'PGMRDUE' 'D' 'Pgmr Due' 'dt.[pgmrDueDate]' 'D' $false $false { if ($d) { $d.pgmrDueDate } else { $null } })
    & $add (New-Fld 'PGMRCOMP' 'D' 'Pgmr Complete' 'dt.[pgmrCompleteDate]' 'D' $false $false { if ($d) { $d.pgmrCompleteDate } else { $null } })
    & $add (New-Fld 'PEERDUE' 'D' 'Peer Due' 'dt.[pgmrPeerReviewerDueDate]' 'D' $false $false { if ($d) { $d.pgmrPeerReviewerDueDate } else { $null } })
    & $add (New-Fld 'PEERCOMP' 'D' 'Peer Complete' 'dt.[pgmrPeerReviewerCompleteDate]' 'D' $false $false { if ($d) { $d.pgmrPeerReviewerCompleteDate } else { $null } })
    & $add (New-Fld 'PGMRNOTES' 'T' 'Programmer Notes' 'r.[pgmrNotes]' 'D' $false $true { $r.pgmrNotes })
    # B contributors
    & $add (New-Fld 'CONTRIB1' 'S' 'Contributor 1' 'r.[contributor1]' 'B' $false $false { $r.contributor1 })
    # I impacts
    & $add (New-Fld 'IMPDIRRATE' 'B' 'Direct Impact: Rate Calc' 'r.[impactDirectRateCalc]' 'I' $false $false { $r.impactDirectRateCalc })
    & $add (New-Fld 'AFFMED' 'B' 'Affects Medical' 'r.[affectsMedical]' 'I' $false $false { $r.affectsMedical })
    & $add (New-Fld 'AFFVIS' 'B' 'Affects Vision' 'r.[affectsVision]' 'I' $false $false { $r.affectsVision })
    & $add (New-Fld 'HOTFIX' 'B' 'Hotfix Requested' 'r.[hotfixRequested]' 'I' $false $false { $r.hotfixRequested })
    # R release / due dates
    & $add (New-Fld 'TGTDATE' 'D' 'Target Date' 'r.[targetDate]' 'R' $true $false { $r.targetDate })
    & $add (New-Fld 'DATEIMPL' 'D' 'Date Implemented' 'r.[dateImplemented]' 'R' $false $false { $r.dateImplemented })
    & $add (New-Fld 'RELEASEDESC' 'S' 'Release' 'r.[releaseDesc]' 'R' $false $false { $r.releaseDesc })
    & $add (New-Fld 'RELDATE' 'D' 'Release Date' 'rl.[releaseDate]' 'R' $false $false { if ($l) { $l.releaseDate } else { $null } })
    # S stage / T testing / U UAT / P deploy / W workaround / O other
    & $add (New-Fld 'DATEINSTAGE' 'D' 'Date In Stage' 'r.[dateInStage]' 'S' $false $false { $r.dateInStage })
    & $add (New-Fld 'TESTSCEN' 'I' 'Test Scenarios' 'r.[testingScenarios]' 'T' $false $false { $r.testingScenarios })
    & $add (New-Fld 'HASTESTPLAN' 'B' 'Has Test Plan' 'r.[hasTestPlan]' 'T' $false $false { $r.hasTestPlan })
    & $add (New-Fld 'TESTOBSOPEN' 'I' 'Open Test Obstacles' 'r.[testingObstaclesOpen]' 'T' $false $false { $r.testingObstaclesOpen })
    & $add (New-Fld 'REQUIRESUAT' 'B' 'Requires UAT' 'r.[requiresUAT]' 'U' $false $false { $r.requiresUAT })
    & $add (New-Fld 'DATEINUAT' 'D' 'Date In UAT' 'r.[dateInUAT]' 'U' $false $false { $r.dateInUAT })
    & $add (New-Fld 'DEPLOYNOTES' 'T' 'Deploy Notes' 'r.[deployNotes]' 'P' $false $true { $r.deployNotes })
    & $add (New-Fld 'WORKAROUND' 'B' 'Has Workaround' 'r.[workaround]' 'W' $false $false { $r.workaround })
    & $add (New-Fld 'AFFACCTS' 'S' 'Affected Accounts' 'r.[affectedAccts]' 'O' $false $false { $r.affectedAccts })
    # C calculated (use GETDATE(): volatile, the tests inject the anchor time)
    & $add (New-Fld 'PASTDUE' 'S' 'Past Due?' "IIF(GetDate() > r.[targetDate], 'Past', 'OK')" 'C' $false $false { if ($r.targetDate -ne $null -and $script:NowLocal -gt $r.targetDate) { 'Past' } else { 'OK' } } $true)
    & $add (New-Fld 'ACTHRS0' 'R' 'Act Hrs (0 if none)' 'ISNULL(dt.[actPgmrTime],0)' 'C' $false $false { if ($d -and $d.actPgmrTime -ne $null) { [double]$d.actPgmrTime } else { [double]0 } })
    & $add (New-Fld 'DAYSTOTGT' 'I' 'Days To Target' 'DATEDIFF(day, GETDATE(), r.[targetDate])' 'C' $false $false { if ($r.targetDate -eq $null) { $null } else { [int]($r.targetDate.Date - $script:NowLocal.Date).TotalDays } } $true)
    & $add (New-Fld 'HRSVAR' 'R' 'Hours Variance' 'ISNULL(dt.[actPgmrTime],0) - ISNULL(dt.[estPgmrTime],0)' 'C' $false $false {
        $a = if ($d -and $d.actPgmrTime -ne $null) { [double]$d.actPgmrTime } else { [double]0 }; $e = if ($d -and $d.estPgmrTime -ne $null) { [double]$d.estPgmrTime } else { [double]0 }; $a - $e })
    & $add (New-Fld 'AGEDAYS' 'I' 'Age (days)' 'DATEDIFF(day, r.[enteredDateGMT], GETDATE())' 'C' $false $false { if ($r.enteredDateGMT -eq $null) { $null } else { [int]($script:NowLocal.Date - $r.enteredDateGMT.Date).TotalDays } } $true)
    & $add (New-Fld 'STATEGRP' 'S' 'State Group' "CASE WHEN r.[reqState] = 'Closed' THEN 'Done' WHEN r.[priority] = 'Critical' THEN 'Hot' ELSE 'Active' END" 'C' $false $false {
        if ($r.reqState -eq 'Closed') { 'Done' } elseif ($r.priority -eq 'Critical') { 'Hot' } else { 'Active' } })
    & $add (New-Fld 'TGTMONTH' 'S' 'Target Month' 'CONVERT(varchar(7), r.[targetDate], 120)' 'C' $false $false { if ($r.targetDate -eq $null) { $null } else { $r.targetDate.ToString('yyyy-MM', $inv) } })
    & $add (New-Fld 'IMPACTCNT' 'I' 'Direct Impact Count' 'CONVERT(int, r.[impactDirectRateCalc]) + CONVERT(int, r.[impactDirectForms]) + CONVERT(int, r.[impactDirectReporting])' 'C' $false $false {
        [int][bool]$r.impactDirectRateCalc + [int][bool]$r.impactDirectForms + [int][bool]$r.impactDirectReporting })
    # deliberately invalid expressions (the allow-list validator must reject them; the oracle never evaluates them)
    & $add (New-Fld 'BADCHAIN' 'S' 'Bad Chain' 'r.[status]; DELETE FROM tblRequests' 'O' $false $false { $null })
    & $add (New-Fld 'BADSUBQ' 'S' 'Bad Subquery' '(SELECT TOP 1 loginName FROM tblUsers)' 'O' $false $false { $null })
    & $add (New-Fld 'BADXP' 'S' 'Bad Proc' "xp_cmdshell('dir')" 'O' $false $false { $null })
    $script:Catalog = $c
    $script:CatalogByFld = @{}
    foreach ($f in $c) { $script:CatalogByFld[$f.Fld] = $f }
    foreach ($f in $c) { $f.Verdict = Test-SqlExpr $f.Sql }
}

# ------------------------------------------------------------------ validator ----------
$script:ExprFunctions = @('ISNULL', 'IIF', 'DATEDIFF', 'GETDATE', 'CONVERT')
$script:ExprKeywords = @('CASE', 'WHEN', 'THEN', 'ELSE', 'END', 'AND', 'OR', 'NOT', 'IS', 'NULL')
$script:ExprDateParts = @('DAY', 'WEEK', 'MONTH', 'YEAR', 'HOUR', 'MINUTE')
$script:ExprTypes = @('VARCHAR', 'NVARCHAR', 'INT', 'DATE', 'DATETIME', 'DECIMAL', 'REAL', 'BIT')
$script:ExprBanned = @('SELECT', 'INSERT', 'UPDATE', 'DELETE', 'DROP', 'EXEC', 'EXECUTE', 'UNION', 'FROM', 'WHERE', 'TOP', 'INTO', 'ALTER', 'CREATE', 'TRUNCATE', 'MERGE', 'GRANT', 'REVOKE', 'WAITFOR', 'OPENROWSET', 'OPENQUERY', 'DECLARE', 'SET', 'USE', 'GO')
$script:ExprAliases = @('r', 'dt', 'rl', 'lkTd')

function Test-SqlExpr([string]$Expr) {
    $reasons = New-Object System.Collections.ArrayList
    $fail = { param($code, $pos) [void]$reasons.Add(@{ code = $code; pos = $pos }) }
    if ([string]::IsNullOrWhiteSpace($Expr)) { & $fail 'EMPTY_EXPRESSION' 0; return @{ valid = $false; primaryReason = 'EMPTY_EXPRESSION'; reasons = @($reasons | ForEach-Object { $_.code }) } }
    $rx = [regex]"\G(?:(?<ws>\s+)|(?<str>'(?:[^']|'')*')|(?<br>\[[^\]\r\n]+\])|(?<num>\d+(?:\.\d+)?)|(?<word>[A-Za-z_][A-Za-z0-9_]*)|(?<op><=|>=|<>|!=|[-+*/%=<>(),.;@])|(?<bad>.))"
    $tokens = @(); $pos = 0
    while ($pos -lt $Expr.Length) {
        $m = $rx.Match($Expr, $pos)
        if (-not $m.Success) { break }
        $pos += $m.Length
        if ($m.Groups['ws'].Success) { continue }
        $kind = foreach ($n in 'str', 'br', 'num', 'word', 'op', 'bad') { if ($m.Groups[$n].Success) { $n; break } }
        $tokens += , @{ kind = $kind; text = $m.Value; pos = $m.Index }
    }
    # comments (outside literals)
    $masked = [regex]::Replace($Expr, "'(?:[^']|'')*'", { param($x) ' ' * $x.Length })
    $ci = $masked.IndexOf('--'); if ($ci -ge 0) { & $fail 'COMMENT_NOT_ALLOWED' $ci }
    $ci = $masked.IndexOf('/*'); if ($ci -ge 0) { & $fail 'COMMENT_NOT_ALLOWED' $ci }
    $depth = 0
    $consumed = @{}
    for ($k = 0; $k -lt $tokens.Count; $k++) {
        if ($consumed.ContainsKey($k)) { continue }
        $t = $tokens[$k]; $next = if ($k + 1 -lt $tokens.Count) { $tokens[$k + 1] } else { $null }
        $kind = $t.kind
        if ($kind -eq 'bad') { & $fail 'UNKNOWN_CHARACTER' $t.pos }
        elseif ($kind -eq 'br') { & $fail 'BARE_IDENTIFIER_NOT_ALLOWED' $t.pos }     # a bracketed name is only valid right after "alias."
        elseif ($kind -eq 'op') {
            $x = $t.text
            if ($x -eq ';') { & $fail 'MULTIPLE_STATEMENTS' $t.pos }
            elseif ($x -eq '@') { & $fail 'VARIABLE_NOT_ALLOWED' $t.pos }
            elseif ($x -eq '(') { $depth++; if ($next -and $next.kind -eq 'word' -and $next.text.ToUpperInvariant() -eq 'SELECT') { & $fail 'SUBQUERY' $t.pos } }
            elseif ($x -eq ')') { $depth--; if ($depth -lt 0) { & $fail 'UNBALANCED_PARENTHESES' $t.pos; $depth = 0 } }
            elseif ($x -eq '.') { & $fail 'QUALIFIED_NAME_NOT_ALLOWED' $t.pos }
        }
        elseif ($kind -eq 'word') {
            $u = $t.text.ToUpperInvariant()
            if ($script:ExprAliases -contains $t.text -and $next -and $next.kind -eq 'op' -and $next.text -eq '.') {
                $col = if ($k + 2 -lt $tokens.Count) { $tokens[$k + 2] } else { $null }
                if ($col -and $col.kind -eq 'br') {
                    $consumed[$k + 1] = $true; $consumed[$k + 2] = $true
                    $name = $col.text.Trim('[', ']')
                    if ($t.text -ne 'lkTd') {
                        $cols = Table-Columns '' $t.text.ToLowerInvariant()
                        if ($cols -notcontains $name) { & $fail 'UNKNOWN_COLUMN' $col.pos }
                    }
                }
                else { & $fail 'INVALID_REFERENCE' $t.pos }
            }
            elseif ($next -and $next.kind -eq 'op' -and $next.text -eq '(') {
                if ($script:ExprFunctions -notcontains $u -and $script:ExprTypes -notcontains $u) { & $fail 'FUNCTION_NOT_ALLOWED' $t.pos }
            }
            elseif ($script:ExprBanned -contains $u) { & $fail 'KEYWORD_NOT_ALLOWED' $t.pos }
            elseif ($script:ExprKeywords -contains $u -or $script:ExprDateParts -contains $u -or $script:ExprTypes -contains $u -or $script:ExprFunctions -contains $u) { }
            else { & $fail 'IDENTIFIER_NOT_ALLOWED' $t.pos }
        }
    }
    if ($depth -gt 0) { & $fail 'UNBALANCED_PARENTHESES' $Expr.Length }
    $sorted = @($reasons | Sort-Object { $_.pos })
    if ($sorted.Count -eq 0) { return @{ valid = $true; primaryReason = $null; reasons = @() } }
    return @{ valid = $false; primaryReason = $sorted[0].code; reasons = @($sorted | ForEach-Object { $_.code } | Select-Object -Unique) }
}

# ------------------------------------------------------------------ rptDef ----------
function New-RptDef {
    param([object[]]$Criteria = @(), [object[]]$Columns = @(), [object[]]$Sort = @(), [string[]]$Extra = @())
    $seg = @()
    foreach ($c in $Criteria) { $seg += ('RC|{0}|{1}|0' -f $c[0], $c[1]) }
    $pos = 0
    foreach ($c in $Columns) { $seg += ('FS|{0}|{1}|{2}' -f $c[0], $pos, $c[1]); $pos++ }
    $n = 0
    foreach ($s in $Sort) { $seg += ('OB|{0}|{1}|{2}' -f $s[0], $s[1], $n); $n++ }
    $seg += $Extra
    return ($seg -join ':')
}

function Parse-RptDef([string]$Def) {
    $res = @{ Raw = $Def; Empty = [string]::IsNullOrWhiteSpace($Def); Criteria = @(); Columns = @(); Sort = @(); Unknown = @() }
    if ($res.Empty) { return $res }
    foreach ($seg in $Def.Split(':')) {
        if ([string]::IsNullOrWhiteSpace($seg)) { continue }
        $p = $seg.Split('|')
        $type = $p[0]
        if ($type -ceq 'RC' -or $type -ceq 'FS' -or $type -ceq 'OB') {
            if ($p.Count -ne 4) { $res.Unknown += @{ segment = $seg; reason = 'MALFORMED_SEGMENT' }; continue }
            $n = 0
            if (-not [int]::TryParse($p[3], [ref]$n)) { $res.Unknown += @{ segment = $seg; reason = 'MALFORMED_SEGMENT' }; continue }
            if ($type -ceq 'RC') { $res.Criteria += @{ Field = $p[1]; Value = $p[2]; N = $n; Segment = $seg } }
            elseif ($type -ceq 'FS') {
                $pos = 0
                if (-not [int]::TryParse($p[2], [ref]$pos)) { $res.Unknown += @{ segment = $seg; reason = 'MALFORMED_SEGMENT' }; continue }
                $res.Columns += @{ Field = $p[1]; Pos = $pos; Width = $n; Segment = $seg; Order = $res.Columns.Count }
            }
            else {
                if ($p[2] -ne 'Ascending' -and $p[2] -ne 'Descending') { $res.Unknown += @{ segment = $seg; reason = 'MALFORMED_SEGMENT' }; continue }
                $res.Sort += @{ Field = $p[1]; Direction = $p[2]; N = $n; Segment = $seg }
            }
        }
        else { $res.Unknown += @{ segment = $seg; reason = 'UNKNOWN_SEGMENT_TYPE' } }
    }
    return $res
}

# ------------------------------------------------------------------ evaluation ----------
function Fold-Key([string]$s) {
    if ($null -eq $s) { return $null }
    $n = $s.Normalize([System.Text.NormalizationForm]::FormD)
    $sb = New-Object System.Text.StringBuilder
    foreach ($ch in $n.ToCharArray()) { if ([System.Globalization.CharUnicodeInfo]::GetUnicodeCategory($ch) -ne 'NonSpacingMark') { [void]$sb.Append($ch) } }
    return $sb.ToString().ToLowerInvariant()
}
function Compare-Values($a, $b) {
    # SQL Server ascending semantics: NULL first; strings case-insensitive, accent as tie-breaker
    if ($null -eq $a -and $null -eq $b) { return 0 }
    if ($null -eq $a) { return -1 }
    if ($null -eq $b) { return 1 }
    if ($a -is [string]) {
        $c = [string]::CompareOrdinal((Fold-Key $a), (Fold-Key $b))
        if ($c -ne 0) { return [math]::Sign($c) }
        return [math]::Sign([string]::CompareOrdinal($a.ToLowerInvariant(), $b.ToLowerInvariant()))
    }
    return $a.CompareTo($b)
}

function Get-FieldValue($Field, $r, $d, $l) {
    $v = & $Field.Ev
    return $v
}

function Format-Cell($Field, $v) {
    if ($null -eq $v) { return $null }
    switch ($Field.Type) {
        'D' { return $(if ($Field.Fld -in @('ENTEREDDATE', 'LASTUPD')) { IsoUtc $v } else { IsoDate $v }) }
        'B' { return [bool]$v }
        'I' { return [int]$v }
        'R' { return [double]$v }
        default { return [string]$v }
    }
}

function Build-DataIndex {
    $script:IdxDt = @{}; foreach ($x in $script:T.tblRequestDateTime) { $script:IdxDt[[int]$x.intSysId] = $x }
    $script:IdxRl = @{}; foreach ($x in $script:T.tblReleases) { $script:IdxRl[$x.releaseDesc] = $x }
    $script:IdxReq = @{}; foreach ($x in $script:T.tblRequests) { $script:IdxReq[[int]$x.intSysId] = $x }
    $script:IdxReqById = @{}; foreach ($x in $script:T.tblRequests) { $script:IdxReqById[[int]$x.reqId] = $x }
}

function Get-MyCurrentWorkRows([string]$UsrName) {
    # port of acrs\my-current-work.sql: assignments of the user whose request has no dateImplemented
    $rows = @()
    foreach ($a in $script:T.tblRequestAssignments) {
        if ($a.usrName -ne $UsrName) { continue }
        $r = $script:IdxReq[[int]$a.intSysId]
        if ($r.dateImplemented -ne $null) { continue }
        $rows += @{ A = $a; R = $r }
    }
    $sorted = @($rows | Sort-Object -Property @{ Expression = { [int][bool]$_.A.currentRole }; Descending = $true }, @{ Expression = { if ($_.R.targetDate -eq $null) { [datetime]::MinValue } else { $_.R.targetDate } } }, @{ Expression = { [int]$_.R.reqId } })
    return $sorted
}
function Get-AssociatedRows([string]$UsrName) {
    $rows = @()
    foreach ($a in $script:T.tblRequestAssignments) { if ($a.usrName -eq $UsrName) { $rows += @{ A = $a; R = $script:IdxReq[[int]$a.intSysId] } } }
    return @($rows | Sort-Object -Property @{ Expression = { [int]$_.R.reqId } })
}

function Run-Report($Def, [hashtable]$Owner, [switch]$KeepCells) {
    # $Def = parsed rptDef + RptType; $Owner = person (for M/A)
    $out = [ordered]@{ status = 'Ok'; columns = @(); unsupported = @(); rowCount = 0; rows = @(); truncated = $false }
    foreach ($u in $Def.Unknown) { $out.unsupported += [ordered]@{ segment = $u.segment; reason = $u.reason } }
    if ($Def.Empty -or ($Def.Columns.Count -eq 0 -and $Def.Criteria.Count -eq 0 -and $Def.Sort.Count -eq 0 -and $Def.Unknown.Count -eq 0)) {
        $out.status = 'EmptyDefinition'; $out.unsupported = @([ordered]@{ segment = ''; reason = 'EMPTY_DEFINITION' }); return $out
    }
    $cols = @()
    foreach ($c in @($Def.Columns | Sort-Object { $_.Pos }, { $_.Order })) {
        $f = $script:CatalogByFld[$c.Field]
        if (-not $f) { $out.unsupported += [ordered]@{ segment = $c.Segment; reason = 'FIELD_NOT_IN_CATALOG' }; continue }
        if (-not $f.Verdict.valid) { $out.unsupported += [ordered]@{ segment = $c.Segment; reason = 'EXPRESSION_REJECTED' }; continue }
        $cols += @{ F = $f; Width = $c.Width }
    }
    if ($cols.Count -eq 0) { $out.status = 'NoRunnableColumns'; return $out }
    $out.columns = @($cols | ForEach-Object { [ordered]@{ field = $_.F.Fld; display = $_.F.Disp; type = $_.F.Type; width = $_.Width; memo = $_.F.Memo; volatile = $_.F.Volatile } })

    # criteria
    $preds = @()
    foreach ($c in $Def.Criteria) {
        $name = $c.Field; $op = 'eq'; $f = $script:CatalogByFld[$name]
        if (-not $f -and $name -match '^(.+)(START|END)$' -and $script:CatalogByFld[$Matches[1]] -and $script:CatalogByFld[$Matches[1]].Type -eq 'D') { $f = $script:CatalogByFld[$Matches[1]]; $op = if ($Matches[2] -eq 'START') { 'ge' } else { 'le' } }
        if (-not $f) { $out.status = 'NotRunnable'; $out.unsupported += [ordered]@{ segment = $c.Segment; reason = 'CRITERION_FIELD_NOT_IN_CATALOG' }; continue }
        if (-not $f.Verdict.valid) { $out.status = 'NotRunnable'; $out.unsupported += [ordered]@{ segment = $c.Segment; reason = 'CRITERION_EXPRESSION_REJECTED' }; continue }
        $preds += @{ F = $f; Op = $op; Value = $c.Value }
    }
    if ($out.status -ne 'Ok') { $out.columns = @(); return $out }

    # base rows
    $base = @()
    $order = $null
    if ($Def.RptType -eq 'M') { $base = @(Get-MyCurrentWorkRows $Owner.Display | ForEach-Object { $_.R }); $order = 'M' }
    elseif ($Def.RptType -eq 'A') { $base = @(Get-AssociatedRows $Owner.Display | ForEach-Object { $_.R }); $order = 'A' }
    else { $base = @($script:T.tblRequests) }
    # distinct requests, first occurrence wins
    $seen = @{}; $dist = @()
    foreach ($r in $base) { if (-not $seen.ContainsKey([int]$r.reqId)) { $seen[[int]$r.reqId] = $true; $dist += $r } }
    $base = $dist

    $rowsOut = @()
    foreach ($r in $base) {
        $d = $script:IdxDt[[int]$r.intSysId]; $l = if ($r.releaseDesc) { $script:IdxRl[$r.releaseDesc] } else { $null }
        $ok = $true
        foreach ($p in $preds) {
            $v = Get-FieldValue $p.F $r $d $l
            switch ($p.F.Type) {
                'S' { if ($null -eq $v -or [string]::Compare([string]$v, $p.Value, $true, $inv) -ne 0) { $ok = $false } }
                'T' { if ($null -eq $v -or [string]::Compare([string]$v, $p.Value, $true, $inv) -ne 0) { $ok = $false } }
                'D' {
                    $dv = [datetime]::ParseExact($p.Value, 'MM/dd/yyyy', $inv)
                    if ($null -eq $v) { $ok = $false }
                    elseif ($p.Op -eq 'ge' -and $v.Date -lt $dv) { $ok = $false }
                    elseif ($p.Op -eq 'le' -and $v.Date -gt $dv) { $ok = $false }
                    elseif ($p.Op -eq 'eq' -and $v.Date -ne $dv) { $ok = $false }
                }
                'B' { $want = ($p.Value -in @('1', 'true', 'True', 'Yes')); if ($null -eq $v -or [bool]$v -ne $want) { $ok = $false } }
                default { if ($null -eq $v -or [double]$v -ne [double]::Parse($p.Value, $inv)) { $ok = $false } }
            }
            if (-not $ok) { break }
        }
        if ($ok) { $rowsOut += @{ R = $r; D = $d; L = $l; Seq = $rowsOut.Count } }
    }

    # sort
    $sortKeys = @()
    foreach ($s in @($Def.Sort | Sort-Object { $_.N })) {
        $f = $script:CatalogByFld[$s.Field]
        if (-not $f -or -not $f.Verdict.valid) { $out.unsupported += [ordered]@{ segment = $s.Segment; reason = $(if ($f) { 'EXPRESSION_REJECTED' } else { 'FIELD_NOT_IN_CATALOG' }) }; continue }
        $sortKeys += @{ F = $f; Desc = ($s.Direction -eq 'Descending') }
    }
    $cmp = {
        param($x, $y)
        foreach ($k in $sortKeys) {
            $va = Get-FieldValue $k.F $x.R $x.D $x.L; $vb = Get-FieldValue $k.F $y.R $y.D $y.L
            $c = Compare-Values $va $vb
            if ($k.Desc) { $c = -$c }
            if ($c -ne 0) { return $c }
        }
        return 0
    }
    if ($sortKeys.Count -gt 0) {
        # stable insertion-free sort: decorate with the keys, then final tie-break on reqId
        $sorted = [System.Collections.Generic.List[object]]::new()
        foreach ($x in $rowsOut) { $sorted.Add($x) }
        $comparer = [System.Comparison[object]]{ param($x, $y) $c = & $cmp $x $y; if ($c -ne 0) { return $c }; return ([int]$x.R.reqId).CompareTo([int]$y.R.reqId) }
        $sorted.Sort($comparer)
        $rowsOut = @($sorted)
    }
    elseif ($order -eq 'M') { }       # keep My Current Work order
    else { $rowsOut = @($rowsOut | Sort-Object { [int]$_.R.reqId }) }

    $out.rowCount = $rowsOut.Count
    $out.rows = @($rowsOut | ForEach-Object { [int]$_.R.reqId })
    if ($KeepCells) {
        $all = [ordered]@{}
        foreach ($x in $rowsOut) {
            $cells = [ordered]@{}
            foreach ($c in $cols) { $cells[$c.F.Fld] = Format-Cell $c.F (Get-FieldValue $c.F $x.R $x.D $x.L) }
            $all[[string][int]$x.R.reqId] = $cells
        }
        $out.allCells = $all
    }
    $first = @()
    foreach ($x in @($rowsOut | Select-Object -First 5)) {
        $cells = [ordered]@{}
        foreach ($c in $cols) { $cells[$c.F.Fld] = Format-Cell $c.F (Get-FieldValue $c.F $x.R $x.D $x.L) }
        $first += [ordered]@{ reqId = [int]$x.R.reqId; cells = $cells }
    }
    $out.firstRows = $first
    return $out
}

# ------------------------------------------------------------------ SQL reference builder ----------
function Build-ReportSql($Def, [hashtable]$Catalog, [string]$AsOf = '2026-12-18T08:00:00', [string]$OwnerUsrName, [string]$RptType) {
    # returns @{ Sql; Params } for runnable definitions; GETDATE() is replaced by the injected time (the real builder must do the same or accept volatile columns)
    $sel = @(); $params = @{}; $where = @(); $order = @()
    $pi = 0
    foreach ($c in @($Def.Columns | Sort-Object { $_.Pos }, { $_.Order })) {
        $f = $Catalog[$c.Field]; if (-not $f -or -not $f.Verdict.valid) { continue }
        $sel += $f.Sql
    }
    foreach ($c in $Def.Criteria) {
        $name = $c.Field; $op = '='; $f = $Catalog[$name]
        if (-not $f -and $name -match '^(.+)(START|END)$' -and $Catalog[$Matches[1]]) { $f = $Catalog[$Matches[1]]; $op = if ($Matches[2] -eq 'START') { '>=' } else { '<=' } }
        $pi++; $pn = "@p$pi"
        if ($f.Type -eq 'D') { $params[$pn] = [datetime]::ParseExact($c.Value, 'MM/dd/yyyy', $inv) ; $where += "CONVERT(date, $($f.Sql)) $op $pn" }
        else { $params[$pn] = $c.Value; $where += "$($f.Sql) $op $pn" }
    }
    $seenOrder = @{}
    foreach ($s in @($Def.Sort | Sort-Object { $_.N })) {
        $f = $Catalog[$s.Field]; if (-not $f -or -not $f.Verdict.valid) { continue }
        $key = $f.Sql.ToLowerInvariant()
        if ($seenOrder.ContainsKey($key)) { continue }       # SQL Server rejects the same expression twice in ORDER BY
        $seenOrder[$key] = $true
        $order += ($f.Sql + $(if ($s.Direction -eq 'Descending') { ' DESC' } else { ' ASC' }))
    }
    if (-not $seenOrder.ContainsKey('r.[reqid]')) { $order += 'r.[reqId] ASC' }
    return @{ Select = $sel; Where = $where; Order = $order; Params = $params }
}
