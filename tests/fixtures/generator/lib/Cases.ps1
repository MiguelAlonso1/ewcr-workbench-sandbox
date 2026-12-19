# Static, hand-written unit-test case sets (expected\*.json). Expected values that depend on the data are computed by the oracle.

function Build-EwcrMatchingCases {
    $c = @()
    $s = { param($text, $exp, $note) $script:__c += , [ordered]@{ kind = 'subject'; input = $text; expected = @($exp | ForEach-Object { [int]$_ }); note = $note } }
    $b = { param($text, $exp, $note) $script:__c += , [ordered]@{ kind = 'branch'; input = $text; expected = @($exp | ForEach-Object { [int]$_ }); note = $note } }
    $script:__c = @()
    & $s 'EWCR 90001 - Run Phase III review process prompt on frmMockForm001' @(90001) 'dash separator'
    & $s 'EWCR 90002: Run Phase III review process prompt on frmMockForm002' @(90002) 'colon directly after the number'
    & $s 'EWCR 90003 : Run Phase III review process prompt on frmMockForm003' @(90003) 'space before the colon'
    & $s 'ewcr90004 Run Phase III review process prompt on frmMockForm004' @(90004) 'lower case, no space'
    & $s 'EWCR90005 compact' @(90005) 'no space, upper case'
    & $s 'Ewcr  90006   - extra spaces' @(90006) 'mixed case, several spaces'
    & $s 'EWCR-90007 dash before the number' @(90007) 'dash before the number'
    & $s 'EWCR #90008 hash before the number' @(90008) 'hash before the number'
    & $s 'EWCR:90009 colon before the number' @(90009) 'colon before the number'
    & $s "EWCR`t90010 tab separator" @(90010) 'tab counts as space'
    & $s 'EWCR 90009 and EWCR 90010 - Extract shared MockGrid helper' @(90009, 90010) 'one commit, two EWCRs, both prefixed'
    & $s 'EWCR 90009, 90010 - bare second number' @(90009) 'DECISION: a number without its own EWCR prefix is not matched'
    & $s 'Merge origin/master into EWCR 90004 rework' @(90004) 'merge subject that mentions an EWCR (still matched; the commit is flagged as a merge)'
    & $s 'Update docs (EWCR 90001)' @(90001) 'inside parentheses'
    & $s 'prefix-EWCR 90001 suffix' @(90001) 'preceded by a dash'
    & $s 'EWCR 90001 and again ewcr 90001' @(90001) 'duplicates are returned once'
    & $s 'EWCR 900011 six digits' @() 'EWCR numbers have exactly 5 digits: a longer number is not a match'
    & $s 'EWCR 9000 four digits' @() 'too short'
    & $s 'NEWCR 90001' @() 'preceded by a letter'
    & $s 'REWCR 90001' @() 'preceded by a letter'
    & $s '1EWCR 90001' @() 'preceded by a digit'
    & $s 'EWCR' @() 'no number'
    & $s 'EWCR ABCDE' @() 'no digits'
    & $s 'No ticket number here' @() 'no EWCR'
    & $s '' @() 'empty subject'
    & $s 'EWCR 90001EWCR 90002' @(90001) 'the second prefix is glued to a digit and is not matched'
    & $b 'EWCR/90005-MockForm-P3' @(90005) 'Phase III branch'
    & $b 'EWCR/90012-MockForm-review' @(90012) 'peer-review branch'
    & $b 'ewcr/90005-mockform-p3' @(90005) 'case-insensitive'
    & $b 'origin/EWCR/90005-MockForm-P3' @(90005) 'remote-tracking name: the origin/ prefix is ignored'
    & $b 'feature/EWCR/90005-x' @() 'must start with EWCR/ (after an optional origin/)'
    & $b 'EWCR/9005-short' @() 'four digits'
    & $b 'EWCR/90005' @(90005) 'no suffix'
    & $b 'master' @() 'no EWCR'
    $r = $script:__c
    Remove-Variable -Scope Script -Name __c
    return [ordered]@{
        description = 'EWCR matching. Subject matcher (case-insensitive): not preceded by a letter or digit, "EWCR", optional spaces, optional ONE of : # -, optional spaces, exactly 5 digits not followed by a digit; every EWCR prefix yields one number; duplicates removed. Branch matcher: optional "origin/", then "EWCR/", exactly 5 digits, then end or "-".'
        subjectRegex = '(?i)(?<![A-Za-z0-9])EWCR\s*[:#-]?\s*(\d{5})(?!\d)'
        branchRegex = '(?i)^(?:origin/)?EWCR/(\d{5})(?:-|$)'
        cases = @($r)
    }
}

function Build-ReadOnlyGuardCases {
    $a = @(); $r = @()
    $allow = {
        param($sql, $note)
        $script:__g += , [ordered]@{ sql = $sql; expected = 'allow'; note = $note }
    }
    $refuse = {
        param($sql, $reason, $note)
        $script:__g += , [ordered]@{ sql = $sql; expected = 'refuse'; reason = $reason; note = $note }
    }
    $script:__g = @()
    & $allow 'SELECT 1' 'minimal'
    & $allow 'select r.reqId from dbo.tblRequests r where r.reqId = @p1' 'lower case, parameter'
    & $allow "  `n SELECT TOP (20000) r.[reqId], r.[status] FROM dbo.tblRequests r LEFT JOIN dbo.tblRequestDateTime dt ON dt.intSysId = r.intSysId WHERE r.[system] = @p1 ORDER BY r.[reqId] ASC" 'leading whitespace, generated report query'
    & $allow 'WITH x AS (SELECT 1 AS a) SELECT a FROM x' 'CTE'
    & $allow 'SELECT 1 UNION ALL SELECT 2' 'UNION is read-only'
    & $allow "SELECT 'DELETE FROM tblRequests' AS text" 'banned words inside a string literal are data, not code'
    & $allow 'SELECT [update] FROM dbo.tblSomething' 'banned word as a bracketed identifier (guard may refuse this too: DECISION = allow, strip literals and bracketed names before scanning)'
    & $allow 'SELECT name FROM sys.tables' 'catalog view'
    & $allow 'SELECT IIF(GETDATE() > r.[targetDate], ''Past'', ''OK'') FROM dbo.tblRequests r' 'allow-listed functions'
    & $refuse 'INSERT INTO dbo.tblRequests (reqId) VALUES (1)' 'NOT_SELECT' 'INSERT'
    & $refuse 'UPDATE dbo.tblRequests SET status = ''x''' 'NOT_SELECT' 'UPDATE'
    & $refuse 'DELETE FROM dbo.tblRequests' 'NOT_SELECT' 'DELETE'
    & $refuse 'MERGE dbo.tblRequests AS t USING (SELECT 1) AS s ON 1=0 WHEN NOT MATCHED THEN INSERT (reqId) VALUES (1);' 'NOT_SELECT' 'MERGE'
    & $refuse 'EXEC sp_who' 'NOT_SELECT' 'EXEC'
    & $refuse "EXECUTE xp_cmdshell 'dir'" 'NOT_SELECT' 'EXECUTE'
    & $refuse 'SELECT 1; DROP TABLE dbo.tblRequests' 'MULTIPLE_STATEMENTS' 'stacked statement'
    & $refuse 'SELECT 1;' 'MULTIPLE_STATEMENTS' 'DECISION: a trailing semicolon is refused too (the builder never emits one)'
    & $refuse 'SELECT * INTO #copy FROM dbo.tblRequests' 'WRITE_KEYWORD' 'SELECT INTO creates a table'
    & $refuse 'DROP TABLE dbo.tblRequests' 'NOT_SELECT' 'DROP'
    & $refuse 'TRUNCATE TABLE dbo.tblRequests' 'NOT_SELECT' 'TRUNCATE'
    & $refuse 'ALTER TABLE dbo.tblRequests ADD x int' 'NOT_SELECT' 'ALTER'
    & $refuse 'CREATE TABLE dbo.x (a int)' 'NOT_SELECT' 'CREATE'
    & $refuse 'GRANT SELECT ON dbo.tblRequests TO public' 'NOT_SELECT' 'GRANT'
    & $refuse 'WITH x AS (SELECT 1 AS a) DELETE FROM dbo.tblRequests' 'WRITE_KEYWORD' 'CTE followed by a write'
    & $refuse 'SELECT * FROM OPENROWSET(''SQLNCLI'', ''Server=x;'', ''SELECT 1'')' 'FORBIDDEN_FUNCTION' 'OPENROWSET'
    & $refuse 'SELECT * FROM OPENQUERY(linked, ''SELECT 1'')' 'FORBIDDEN_FUNCTION' 'OPENQUERY'
    & $refuse 'SELECT xp_cmdshell(''dir'')' 'FORBIDDEN_FUNCTION' 'xp_ prefix'
    & $refuse 'SELECT * FROM dbo.sp_who' 'FORBIDDEN_FUNCTION' 'sp_ prefix'
    & $refuse 'BEGIN TRAN' 'NOT_SELECT' 'transaction control belongs to the infrastructure, not to a query'
    & $refuse 'SET NOCOUNT ON; SELECT 1' 'NOT_SELECT' 'DECISION: statements must start with SELECT or WITH (the local acrs-query.ps1 may allow a prelude; the app does not)'
    & $refuse 'DECLARE @x int = 1; SELECT @x' 'NOT_SELECT' 'DECLARE'
    & $refuse 'SELECT 1 -- harmless comment' 'COMMENT' 'DECISION: comments are refused (the builder never emits them)'
    & $refuse 'SELECT /* hidden */ 1' 'COMMENT' 'block comment'
    & $refuse 'SELECT 1 WAITFOR DELAY ''0:0:5''' 'WRITE_KEYWORD' 'WAITFOR'
    & $refuse '' 'EMPTY' 'empty'
    & $refuse '   ' 'EMPTY' 'whitespace'
    $r = $script:__g
    Remove-Variable -Scope Script -Name __g
    return [ordered]@{
        description = 'ReadOnlySqlGuard cases. Rules: after removing string literals and bracketed identifiers, the text must start with SELECT or WITH, contain no semicolon, no comment, no INTO, no INSERT/UPDATE/DELETE/MERGE/DROP/ALTER/CREATE/TRUNCATE/GRANT/REVOKE/EXEC/EXECUTE/WAITFOR/BEGIN/DECLARE/SET, no OPENROWSET/OPENQUERY/OPENDATASOURCE, no identifier starting with xp_ or sp_. "reason" is informative (the guard must refuse; the code names may differ).'
        cases = @($r)
    }
}

function Build-RptDefParserCases {
    $x = @()
    $add = {
        param($name, $def, $crit, $cols, $sort, $unk)
        $script:__p += , [ordered]@{ name = $name; rptDef = $def; expected = [ordered]@{ empty = [string]::IsNullOrWhiteSpace($def); criteria = @($crit); columns = @($cols); sort = @($sort); unknownSegments = @($unk) } }
    }
    $script:__p = @()
    $C = { param($f, $v) [ordered]@{ field = $f; value = $v; n = 0 } }
    $F = { param($f, $p, $w) [ordered]@{ field = $f; position = $p; width = $w } }
    $O = { param($f, $d, $n) [ordered]@{ field = $f; direction = $d; n = $n } }
    $U = { param($seg, $reason) [ordered]@{ segment = $seg; reason = $reason } }
    & $add 'empty string' '' @() @() @() @()
    & $add 'whitespace only' '   ' @() @() @() @()
    & $add 'one text criterion' 'RC|SYSTEM|ERNIE Web|0' @((& $C 'SYSTEM' 'ERNIE Web')) @() @() @()
    & $add 'date criterion' 'RC|TGTDATESTART|12/08/2026|0' @((& $C 'TGTDATESTART' '12/08/2026')) @() @() @()
    & $add 'two columns' 'FS|REQID|0|60:FS|STATUS|1|170' @() @((& $F 'REQID' 0 60), (& $F 'STATUS' 1 170)) @() @()
    & $add 'columns keep position order even when written out of order' 'FS|STATUS|1|170:FS|REQID|0|60' @() @((& $F 'REQID' 0 60), (& $F 'STATUS' 1 170)) @() @()
    & $add 'descending sort' 'OB|TGTDATE|Descending|0' @() @() @((& $O 'TGTDATE' 'Descending' 0)) @()
    & $add 'two sorts, priority order' 'OB|TGTDATE|Ascending|1:OB|PROGRAMMER|Descending|0' @() @() @((& $O 'PROGRAMMER' 'Descending' 0), (& $O 'TGTDATE' 'Ascending' 1)) @()
    & $add 'full definition' 'RC|SYSTEM|ERNIE Web|0:RC|REQSTATE|Open|0:FS|REQID|0|60:OB|REQID|Ascending|0' @((& $C 'SYSTEM' 'ERNIE Web'), (& $C 'REQSTATE' 'Open')) @((& $F 'REQID' 0 60)) @((& $O 'REQID' 'Ascending' 0)) @()
    & $add 'unknown segment type is kept and reported' 'FS|REQID|0|60:XX|FOO|bar|0' @() @((& $F 'REQID' 0 60)) @() @((& $U 'XX|FOO|bar|0' 'UNKNOWN_SEGMENT_TYPE'))
    & $add 'segment type is case sensitive' 'rc|SYSTEM|x|0' @() @() @() @((& $U 'rc|SYSTEM|x|0' 'UNKNOWN_SEGMENT_TYPE'))
    & $add 'too few parts' 'RC|SYSTEM|ERNIE Web' @() @() @() @((& $U 'RC|SYSTEM|ERNIE Web' 'MALFORMED_SEGMENT'))
    & $add 'too many parts' 'RC|SYSTEM|a|b|0' @() @() @() @((& $U 'RC|SYSTEM|a|b|0' 'MALFORMED_SEGMENT'))
    & $add 'non-numeric position' 'FS|REQID|abc|60' @() @() @() @((& $U 'FS|REQID|abc|60' 'MALFORMED_SEGMENT'))
    & $add 'non-numeric n in a criterion' 'RC|SYSTEM|x|n' @() @() @() @((& $U 'RC|SYSTEM|x|n' 'MALFORMED_SEGMENT'))
    & $add 'bad sort direction' 'OB|REQID|Sideways|0' @() @() @() @((& $U 'OB|REQID|Sideways|0' 'MALFORMED_SEGMENT'))
    & $add 'empty segments between separators are ignored' 'RC|SYSTEM|ERNIE Web|0::FS|REQID|0|60:' @((& $C 'SYSTEM' 'ERNIE Web')) @((& $F 'REQID' 0 60)) @() @()
    & $add 'apostrophe in a value' "RC|PROGRAMMER|Sean O'Brien|0" @((& $C 'PROGRAMMER' "Sean O'Brien")) @() @() @()
    & $add 'accented value' ('RC|PROGRAMMER|' + $script:NameJose + '|0') @((& $C 'PROGRAMMER' $script:NameJose)) @() @() @()
    & $add 'value with a space and a comma' 'RC|STATUS|Programming Complete, Ready To Deploy|0' @((& $C 'STATUS' 'Programming Complete, Ready To Deploy')) @() @() @()
    $r = $script:__p
    Remove-Variable -Scope Script -Name __p
    return [ordered]@{
        description = 'rptDef parser cases. Format: segments separated by ":"; each segment is TYPE|FIELD|VALUE|N with exactly 4 pipe-separated parts. RC = criterion, FS = selected column (VALUE = position, N = width px), OB = sort (VALUE = Ascending|Descending, N = priority). Unknown or malformed segments are kept in unknownSegments, never dropped silently. ASSUMPTION: values never contain ":" or "|" (open question).'
        cases = @($r)
    }
}

function Build-DueDateCases {
    $nw = @()
    foreach ($s in '2026-12-14', '2026-12-17', '2026-12-18', '2026-12-19', '2026-12-20', '2026-12-21', '2026-12-24', '2026-12-31', '2027-01-01') {
        $d = D $s
        $nw += [ordered]@{ today = $s; dayOfWeek = [string]$d.DayOfWeek; nextWorkDay = (IsoDate (Next-WorkDay $d)) }
    }
    $buckets = @()
    foreach ($t in '2026-10-02', '2026-12-17', '2026-12-18', '2026-12-19', '2026-12-20', '2026-12-21', '2026-12-22', '2026-12-25', '2026-12-26', '2027-01-15') {
        $d = D $t; $today = $script:AnchorDate
        $b = Due-Bucket $d $today
        $buckets += [ordered]@{ today = '2026-12-18'; target = $t; bucket = $b; isNextWorkDay = ($d -eq (Next-WorkDay $today)); isTomorrow = ($d -eq $today.AddDays(1)) }
    }
    $buckets += [ordered]@{ today = '2026-12-18'; target = $null; bucket = 'noDate'; isNextWorkDay = $false; isTomorrow = $false }
    return [ordered]@{
        description = 'Due / overdue rules. Next work day skips Saturday and Sunday only (public holidays are NOT considered: 2026-12-24 -> 2026-12-25). Buckets: overdue (target < today), dueToday, dueWithin7Days (today < target <= today+7), later, noDate. Closed requests are never overdue (callers filter reqState Open first).'
        nextWorkDay = $nw; buckets = $buckets
    }
}

function Build-ExportCases {
    return [ordered]@{
        description = 'Excel/CSV writer cases. Policy: text values that start with = + - @ (or tab / carriage return) are neutralised in CSV by prefixing a single quote; in XLSX they are written as plain string cells (never as formulas) and read back unchanged. Typed numbers/dates are never prefixed. Cell types: dates as dates, numbers as numbers, yes/no as booleans.'
        csvFormulaInjection = @(
            [ordered]@{ type = 'string'; value = '=1+1'; csv = "'=1+1" }, [ordered]@{ type = 'string'; value = '+SUM(A1:A2)'; csv = "'+SUM(A1:A2)" },
            [ordered]@{ type = 'string'; value = '-2+3'; csv = "'-2+3" }, [ordered]@{ type = 'string'; value = '@SUM(1)'; csv = "'@SUM(1)" },
            [ordered]@{ type = 'string'; value = "=cmd|' /C calc'!A0"; csv = "'=cmd|' /C calc'!A0" }, [ordered]@{ type = 'string'; value = 'normal text'; csv = 'normal text' },
            [ordered]@{ type = 'string'; value = 'a=b'; csv = 'a=b' }, [ordered]@{ type = 'number'; value = -5; csv = '-5' }, [ordered]@{ type = 'number'; value = 12.25; csv = '12.25' },
            [ordered]@{ type = 'date'; value = '2026-12-18'; csv = '2026-12-18' }, [ordered]@{ type = 'boolean'; value = $true; csv = 'Yes' }, [ordered]@{ type = 'boolean'; value = $false; csv = 'No' },
            [ordered]@{ type = 'string'; value = 'has, comma'; csv = '"has, comma"' }, [ordered]@{ type = 'string'; value = 'has "quote"'; csv = '"has ""quote"""' },
            [ordered]@{ type = 'string'; value = "two`nlines"; csv = "`"two`nlines`"" }, [ordered]@{ type = 'null'; value = $null; csv = '' }
        )
        xlsxChecks = @(
            [ordered]@{ check = 'sheet names'; expected = @('Report', 'Report info') },
            [ordered]@{ check = 'header row'; expected = 'bold, frozen (first row), AutoFilter over the data range, one header per visible column in grid order' },
            [ordered]@{ check = 'cell types'; expected = 'Req # = number; Target Date = date (not text); Has Workaround = boolean; Est Pgmr Hrs = number with decimals; empty cells for NULL' },
            [ordered]@{ check = 'long memo'; expected = 'EWCR 90042 detailDesc has exactly 20000 characters and is exported in full (Excel limit is 32767 per cell)' },
            [ordered]@{ check = 'text that looks like a formula'; expected = 'EWCR 90043 notes keep the text; cell.HasFormula is false and DataType is Text' },
            [ordered]@{ check = 'Report info sheet'; expected = 'definition in words, run time, source, row count, user (label/value pairs in column A/B)' },
            [ordered]@{ check = 'row count'; expected = 'equals the golden rowCount of the exported report after the grid filters' }
        )
    }
}

function Build-StatusRoleMapping {
    $grp = @{ 'Pending Coding Estimate' = 'planning'; 'Pending Programming' = 'queued'; 'Programming In Progress' = 'active'; 'Pending Programming Peer Review' = 'review'
              'Programming Complete, Ready To Deploy' = 'ready'; 'Pending Test' = 'testing'; 'In UAT' = 'testing'; 'Implemented' = 'done' }
    $st = @()
    foreach ($s in $script:StatusDefs) { $st += [ordered]@{ status = $s.Name; orderBy = $s.Order; environment = $s.Env; currentRole = $s.Role; displayGroup = $grp[$s.Name] } }
    return [ordered]@{
        description = 'Status and role mapping used by the unit tests. orderBy comes from tblStatus (ERNIE Web order). currentRole = the role whose assignment has currentRole = 1 while the request is in that status (a fallback to Programmer applies when the role is not assigned). displayGroup and the short role names are MOCK conventions to be confirmed (assumptions.md).'
        statuses = $st
        roles = @(
            [ordered]@{ acrsRole = 'Programmer'; shortName = 'Programmer'; sortOrder = 1 }, [ordered]@{ acrsRole = 'Programmer Peer Reviewer'; shortName = 'Peer reviewer'; sortOrder = 2 },
            [ordered]@{ acrsRole = 'Lead'; shortName = 'Lead'; sortOrder = 3 }, [ordered]@{ acrsRole = 'Tester'; shortName = 'Tester'; sortOrder = 4 },
            [ordered]@{ acrsRole = 'Contributor - Programming Contributor'; shortName = 'Contributor'; sortOrder = 5 }
        )
        unknownStatusBehaviour = 'A status that is not in tblStatus maps to displayGroup "unknown", sorts last and is shown with its source text unchanged.'
    }
}

# ------------------------------------------------------------------ oracles used to self-check the static case sets ----------
function Test-ReadOnlySql([string]$Sql) {
    if ([string]::IsNullOrWhiteSpace($Sql)) { return @{ ok = $false; reason = 'EMPTY' } }
    $x = [regex]::Replace($Sql, "'(?:[^']|'')*'", "''")
    $x = [regex]::Replace($x, '\[[^\]]*\]', '[]')
    if ($x -match '--|/\*') { return @{ ok = $false; reason = 'COMMENT' } }
    if ($x.Contains(';')) { return @{ ok = $false; reason = 'MULTIPLE_STATEMENTS' } }
    $first = ($x.Trim() -split '\s+')[0].ToUpperInvariant()
    if ($first -ne 'SELECT' -and $first -ne 'WITH') { return @{ ok = $false; reason = 'NOT_SELECT' } }
    if ($x -match '(?i)\b(OPENROWSET|OPENQUERY|OPENDATASOURCE)\b|\b(xp|sp)_\w*') { return @{ ok = $false; reason = 'FORBIDDEN_FUNCTION' } }
    if ($x -match '(?i)\bINTO\b|\b(INSERT|UPDATE|DELETE|MERGE|DROP|ALTER|CREATE|TRUNCATE|GRANT|REVOKE|EXEC|EXECUTE|WAITFOR|BEGIN|DECLARE|SET)\b') { return @{ ok = $false; reason = 'WRITE_KEYWORD' } }
    return @{ ok = $true; reason = $null }
}

function Match-EwcrSubject([string]$Text) {
    $rx = [regex]'(?i)(?<![A-Za-z0-9])EWCR\s*[:#-]?\s*(\d{5})(?!\d)'
    return @($rx.Matches($Text) | ForEach-Object { [int]$_.Groups[1].Value } | Select-Object -Unique)
}
function Match-EwcrBranch([string]$Text) {
    $m = [regex]::Match($Text, '(?i)^(?:origin/)?EWCR/(\d{5})(?:-|$)')
    if ($m.Success) { return @([int]$m.Groups[1].Value) } else { return @() }
}

function Assert-StaticCases($Matching, $Guard, $Parser) {
    foreach ($c in $Matching.cases) {
        $got = if ($c.kind -eq 'subject') { Match-EwcrSubject $c.input } else { Match-EwcrBranch $c.input }
        if ((@($got) -join ',') -ne (@($c.expected) -join ',')) { throw "EWCR matching case failed: [$($c.input)] expected [$(@($c.expected) -join ',')] got [$(@($got) -join ',')]" }
    }
    foreach ($c in $Guard.cases) {
        $r = Test-ReadOnlySql $c.sql
        $want = ($c.expected -eq 'allow')
        if ($r.ok -ne $want) { throw "Read-only guard case failed: [$($c.sql)] expected $($c.expected) but the oracle said ok=$($r.ok) ($($r.reason))" }
    }
    foreach ($c in $Parser.cases) {
        $p = Parse-RptDef $c.rptDef
        $gotC = @($p.Criteria | ForEach-Object { '{0}={1}' -f $_.Field, $_.Value }) -join ';'
        $wantC = @($c.expected.criteria | ForEach-Object { '{0}={1}' -f $_.field, $_.value }) -join ';'
        $gotF = @($p.Columns | Sort-Object { $_.Pos }, { $_.Order } | ForEach-Object { '{0}@{1}:{2}' -f $_.Field, $_.Pos, $_.Width }) -join ';'
        $wantF = @($c.expected.columns | ForEach-Object { '{0}@{1}:{2}' -f $_.field, $_.position, $_.width }) -join ';'
        $gotS = @($p.Sort | Sort-Object { $_.N } | ForEach-Object { '{0}:{1}:{2}' -f $_.Field, $_.Direction, $_.N }) -join ';'
        $wantS = @($c.expected.sort | ForEach-Object { '{0}:{1}:{2}' -f $_.field, $_.direction, $_.n }) -join ';'
        $gotU = @($p.Unknown | ForEach-Object { '{0}~{1}' -f $_.segment, $_.reason }) -join ';'
        $wantU = @($c.expected.unknownSegments | ForEach-Object { '{0}~{1}' -f $_.segment, $_.reason }) -join ';'
        if ($gotC -ne $wantC -or $gotF -ne $wantF -or $gotS -ne $wantS -or $gotU -ne $wantU) { throw "rptDef parser case failed: [$($c.name)] got C[$gotC] F[$gotF] S[$gotS] U[$gotU]" }
    }
}
