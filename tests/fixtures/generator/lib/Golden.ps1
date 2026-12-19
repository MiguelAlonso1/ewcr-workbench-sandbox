# Golden (expected) results and reconciliation scenarios, computed from the generated in-memory data with the anchor date.

# ------------------------------------------------------------------ helpers ----------
function Due-Bucket($target, [datetime]$today) {
    if ($null -eq $target) { return 'noDate' }
    $t = ([datetime]$target).Date
    if ($t -lt $today) { return 'overdue' }
    if ($t -eq $today) { return 'dueToday' }
    if ($t -le $today.AddDays(7)) { return 'dueWithin7Days' }
    return 'later'
}
function Count-Due($requests, [datetime]$today) {
    $nextWd = Next-WorkDay $today
    $o = [ordered]@{ total = @($requests).Count }
    $lists = [ordered]@{ overdue = @(); dueToday = @(); dueTomorrow = @(); dueNextWorkDay = @(); dueWithin7Days = @(); later = @(); noDate = @() }
    foreach ($r in $requests) {
        $t = $r.targetDate; $id = [int]$r.reqId
        if ($null -eq $t) { $lists.noDate += $id; continue }
        $d = ([datetime]$t).Date
        if ($d -lt $today) { $lists.overdue += $id }
        elseif ($d -eq $today) { $lists.dueToday += $id }
        else {
            if ($d -le $today.AddDays(7)) { $lists.dueWithin7Days += $id } else { $lists.later += $id }
            if ($d -eq $today.AddDays(1)) { $lists.dueTomorrow += $id }
            if ($d -eq $nextWd) { $lists.dueNextWorkDay += $id }
        }
    }
    foreach ($k in $lists.Keys) { $o[$k] = [ordered]@{ count = @($lists[$k]).Count; reqIds = @($lists[$k] | Sort-Object) } }
    return $o
}
function Name-Sort($names) { return @($names | Sort-Object { Fold-Key $_ }, { $_ }) }

# ------------------------------------------------------------------ golden sets ----------
function Build-WorkGolden {
    $me = $script:CurrentUserName
    $mcw = Get-MyCurrentWorkRows $me
    $rows = @($mcw | ForEach-Object { [ordered]@{ reqId = [int]$_.R.reqId; role = $_.A.role; currentRole = [bool]$_.A.currentRole; targetDate = (IsoDate $_.R.targetDate); status = $_.R.status } })
    $distinct = @(); foreach ($x in $rows) { if ($distinct -notcontains $x.reqId) { $distinct += $x.reqId } }
    $assoc = Get-AssociatedRows $me
    $assocRows = @($assoc | ForEach-Object { [ordered]@{ reqId = [int]$_.R.reqId; role = $_.A.role; currentRole = [bool]$_.A.currentRole; reqState = $_.R.reqState } })
    $assocDistinct = @($assocRows | ForEach-Object { $_.reqId } | Select-Object -Unique)
    $meId = $script:PersonByName[$me].UsrId
    $mrv = @($script:T.tblUserMRV | Where-Object { $_.usrId -eq $meId } | Sort-Object { $_.lastViewedGMT } -Descending | ForEach-Object { [ordered]@{ reqId = [int]($_.intSysId - 700000 + 90000); lastViewedGMT = (IsoUtc $_.lastViewedGMT) } })
    $open = @($script:T.tblRequests | Where-Object { $_.reqState -eq 'Open' })
    $mineOpen = @($distinct | ForEach-Object { $script:IdxReqById[$_] } | Where-Object { $_.reqState -eq 'Open' })
    return [ordered]@{
        myCurrentWork = [ordered]@{
            description = 'Port of acrs\my-current-work.sql for AETH\N900001 (Test Developer): assignments of the user whose request has dateImplemented IS NULL, ordered by currentRole DESC, targetDate ASC (NULL first), reqId. One row PER ASSIGNMENT (a request with two roles appears twice); the app shows distinct requests.'
            user = $me; rowCount = $rows.Count; rows = $rows; distinctReqIds = $distinct
            quirk = 'A request that is reqState = Closed but has no dateImplemented (cancelled, EWCR 90047 assigned to ' + $script:NameJose + ') still appears in My Current Work of its assignee because the real query filters only on dateImplemented. Kept on purpose.'
        }
        associatedWith = [ordered]@{
            description = 'All assignments of the user on any request (open or closed), ordered by reqId ascending. ASSUMPTION: the real "Work I''m Associated With" screen may filter or order differently (open question in assumptions.md).'
            user = $me; rowCount = $assocRows.Count; rows = $assocRows; distinctReqIds = $assocDistinct
        }
        recentlyViewed = [ordered]@{
            description = 'tblUserMRV rows of the user ordered by lastViewedGMT descending.'
            user = $me; rowCount = $mrv.Count; rows = $mrv
        }
        dueCounts = [ordered]@{
            description = 'Counts relative to today = 2026-12-18 (Friday). Buckets overdue/dueToday/dueWithin7Days/later/noDate are exclusive and add up to total. dueWithin7Days = target after today and at most today+7. dueTomorrow (Saturday 2026-12-19) and dueNextWorkDay (Monday 2026-12-21) are subsets of dueWithin7Days. Open = reqState Open.'
            today = '2026-12-18'; nextWorkDay = '2026-12-21'
            allOpenRequests = (Count-Due $open $script:AnchorDate)
            myOpenRequests = (Count-Due $mineOpen $script:AnchorDate)
        }
    }
}

function Build-ByDeveloper {
    $today = $script:AnchorDate
    $names = @($script:T.tblRequestAssignments | ForEach-Object { $_.usrName } | Select-Object -Unique)
    $rows = @()
    foreach ($n in (Name-Sort $names)) {
        $asg = @($script:T.tblRequestAssignments | Where-Object { $_.usrName -eq $n })
        $openAsg = @($asg | Where-Object { $script:IdxReq[[int]$_.intSysId].reqState -eq 'Open' })
        $byRole = [ordered]@{}
        foreach ($role in $script:RoleProg, $script:RolePeer, $script:RoleContrib, $script:RoleLead, $script:RoleTester) {
            $byRole[$role] = @($openAsg | Where-Object { $_.role -eq $role } | ForEach-Object { [int]$script:IdxReq[[int]$_.intSysId].reqId } | Select-Object -Unique).Count
        }
        $cur = @($openAsg | Where-Object { $_.currentRole } | ForEach-Object { $script:IdxReq[[int]$_.intSysId] } | Sort-Object { [int]$_.reqId } -Unique)
        $overdue = @($cur | Where-Object { $_.targetDate -and ([datetime]$_.targetDate).Date -lt $today })
        $due7 = @($cur | Where-Object { $_.targetDate -and ([datetime]$_.targetDate).Date -gt $today -and ([datetime]$_.targetDate).Date -le $today.AddDays(7) })
        $pending = @($openAsg | Where-Object { $_.role -eq $script:RolePeer -and $script:IdxReq[[int]$_.intSysId].status -eq $script:ST.PPPR } | ForEach-Object { [int]$script:IdxReq[[int]$_.intSysId].reqId } | Select-Object -Unique)
        $est = [double]0; $act = [double]0; $nullHours = 0
        foreach ($a in @($openAsg | Where-Object { $_.role -eq $script:RoleProg })) {
            $dt = $script:IdxDt[[int]$a.intSysId]
            if ($dt -and $dt.estPgmrTime -ne $null) { $est += [double]$dt.estPgmrTime } else { $nullHours++ }
            if ($dt -and $dt.actPgmrTime -ne $null) { $act += [double]$dt.actPgmrTime }
        }
        $users = @($script:T.tblUsers | Where-Object { $_.usrName -eq $n })
        $rows += [ordered]@{
            usrName = $n; ambiguousIdentity = ($users.Count -gt 1); userRowsWithThisName = $users.Count
            active = [bool](@($users | Where-Object { $_.active }).Count -gt 0)
            openRequestsByRole = $byRole
            openRequestsWithCurrentRole = $cur.Count
            overdue = $overdue.Count; overdueReqIds = @($overdue | ForEach-Object { [int]$_.reqId })
            dueWithin7Days = $due7.Count; dueWithin7DaysReqIds = @($due7 | ForEach-Object { [int]$_.reqId })
            pendingPeerReview = $pending.Count; pendingPeerReviewReqIds = @($pending | Sort-Object)
            programmerEstHours = $est; programmerActHours = $act; programmerRequestsWithoutEstimate = $nullHours
        }
    }
    return [ordered]@{
        description = 'One row per distinct assignment name (usrName). Open = reqState Open. overdue/dueWithin7Days count distinct open requests where the person holds the CURRENT role. Hours are summed over the person''s open requests as Programmer (NULL = 0). The two people named Chris Lee collapse into ONE row (ambiguousIdentity = true) because ACRS assignments carry only the display name.'
        today = '2026-12-18'; rows = $rows
    }
}

function Build-ByStatus {
    $perSystem = [ordered]@{}
    foreach ($sys in $script:Systems) {
        $list = @()
        foreach ($st in @($script:T.tblStatus | Where-Object { $_.system -eq $sys } | Sort-Object { [int]$_.orderBy })) {
            $reqs = @($script:T.tblRequests | Where-Object { $_.system -eq $sys -and $_.status -eq $st.status })
            $list += [ordered]@{ status = $st.status; orderBy = [int]$st.orderBy; total = $reqs.Count; open = @($reqs | Where-Object { $_.reqState -eq 'Open' }).Count; closed = @($reqs | Where-Object { $_.reqState -eq 'Closed' }).Count }
        }
        $perSystem[$sys] = $list
    }
    $all = @()
    foreach ($s in $script:StatusDefs) {
        $reqs = @($script:T.tblRequests | Where-Object { $_.status -eq $s.Name })
        $all += [ordered]@{ status = $s.Name; orderBy = $s.Order; total = $reqs.Count; open = @($reqs | Where-Object { $_.reqState -eq 'Open' }).Count; closed = @($reqs | Where-Object { $_.reqState -eq 'Closed' }).Count }
    }
    $bySys = [ordered]@{}; foreach ($sys in $script:Systems) { $bySys[$sys] = @($script:T.tblRequests | Where-Object { $_.system -eq $sys }).Count }
    $byEnv = [ordered]@{}; foreach ($e in 'Programming', 'Test', 'UAT', 'Stage', 'Prod') { $byEnv[$e] = @($script:T.tblRequests | Where-Object { $_.environment -eq $e }).Count }
    return [ordered]@{
        description = 'Counts by status ordered by tblStatus.orderBy. allSystems uses the ERNIE Web order; perSystem uses each system''s own order (system Other has no Pending Coding Estimate / Pending Test / In UAT).'
        totalRequests = @($script:T.tblRequests).Count; allSystems = $all; perSystem = $perSystem; bySystem = $bySys; byEnvironment = $byEnv
    }
}

function Build-PeerQueue {
    $rows = @()
    foreach ($r in @($script:T.tblRequests | Where-Object { $_.status -eq $script:ST.PPPR -and $_.reqState -eq 'Open' })) {
        $m = @($script:T.tblRequestMilestones | Where-Object { $_.intSysId -eq $r.intSysId -and $_.status -eq $script:ST.PPPR } | Sort-Object { $_.seq } | Select-Object -Last 1)
        $since = if ($m.Count) { $m[0].enteredDateGMT } else { $null }
        $days = if ($since) { [int][math]::Floor(($script:AnchorUtc - $since).TotalDays) } else { $null }
        $reviewer = @($script:T.tblRequestAssignments | Where-Object { $_.intSysId -eq $r.intSysId -and $_.role -eq $script:RolePeer } | Select-Object -First 1)
        $rows += [ordered]@{ reqId = [int]$r.reqId; system = $r.system; programmer = $r.programmer; reviewer = $(if ($reviewer.Count) { $reviewer[0].usrName } else { $null }); waitingSinceGMT = (IsoUtc $since); waitingDays = $days; targetDate = (IsoDate $r.targetDate) }
    }
    $rows = @($rows | Sort-Object @{ Expression = { $_.waitingDays }; Descending = $true }, @{ Expression = { $_.reqId } })
    return [ordered]@{
        description = 'Requests in status Pending Programming Peer Review (reqState Open). waitingDays = whole days between the latest milestone that entered this status (tblRequestMilestones.enteredDateGMT, UTC) and the anchor instant 2026-12-18T13:00:00Z (08:00 local). Sorted by waitingDays descending, then reqId.'
        anchorUtc = '2026-12-18T13:00:00Z'; rowCount = $rows.Count; rows = $rows
    }
}

function Build-IdentityGolden {
    $rows = @()
    foreach ($p in $script:People) {
        $login = $p.Login
        $acrsRows = @($script:T.tblUsers | Where-Object { $_.loginName -eq $login })
        $nameRows = if ($p.InAcrs) { @($script:T.tblUsers | Where-Object { $_.usrName -eq $p.Display }) } else { @() }
        $short = ($login -split '\\')[-1].ToUpperInvariant()
        $ern = @($script:T.tblUserNew | Where-Object { $_.UserName -eq $short })
        $rows += [ordered]@{
            windowsLogin = $login; usrName = $(if ($p.InAcrs) { $p.Display } else { $null })
            acrs = $(if ($p.InAcrs) { 'Found' } else { 'NotFound' }); acrsUsrId = $(if ($p.InAcrs) { [int]$p.UsrId } else { $null }); acrsActive = $(if ($p.InAcrs) { [bool]$p.Active } else { $null })
            usrNameAmbiguous = ($nameRows.Count -gt 1)
            ernie = $(if ($ern.Count) { 'Found' } else { 'NotFound' }); ernieUserName = $(if ($ern.Count) { $ern[0].UserName } else { $null }); ernieDisabled = $(if ($ern.Count) { [bool]$ern[0].DisabledUser } else { $null })
            note = $p.Note
        }
    }
    $lookups = @(
        [ordered]@{ input = 'AETH\N900001'; expectedUsrId = 1; expectedUsrName = 'Test Developer'; note = 'exact' },
        [ordered]@{ input = 'aeth\n900001'; expectedUsrId = 1; expectedUsrName = 'Test Developer'; note = 'case-insensitive' },
        [ordered]@{ input = 'N900001'; expectedUsrId = 1; expectedUsrName = 'Test Developer'; note = 'login without the domain (the real query uses LIKE ''%'' + login)' },
        [ordered]@{ input = 'AETH\N900013'; expectedUsrId = [int]$script:PersonByName['Hannah Fischer'].UsrId; expectedUsrName = 'Hannah Fischer'; note = 'stored in lower case in tblUsers' },
        [ordered]@{ input = 'AETH\N900012'; expectedUsrId = $null; expectedUsrName = $null; note = 'in ERNIE only: ACRS NotFound' },
        [ordered]@{ input = 'AETH\N900099'; expectedUsrId = $null; expectedUsrName = $null; note = 'unknown' }
    )
    $chris = @($script:T.tblRequestAssignments | Where-Object { $_.usrName -eq $script:NameChris } | ForEach-Object { [int]$script:IdxReq[[int]$_.intSysId].reqId } | Select-Object -Unique | Sort-Object)
    return [ordered]@{
        description = 'Identity mapping. Windows login -> tblUsers.loginName (case-insensitive) -> usrName -> assignments. ERNIE profile: tblUserNew.UserName = login without domain (case-insensitive). Two people share the display name "Chris Lee": a lookup by usrName cannot tell them apart.'
        people = $rows
        loginLookups = $lookups
        ambiguousName = [ordered]@{
            usrName = $script:NameChris; logins = @('AETH\N900005', 'AETH\N900006'); assignmentReqIds = $chris
            expected = 'The identity resolver must report the name as ambiguous (usrNameAmbiguous = true) and the app must show a warning or let the user pick; it must never silently merge or silently choose one.'
        }
    }
}

function Build-ValidatorGolden {
    $fields = @()
    foreach ($f in $script:Catalog) { $fields += [ordered]@{ fldName = $f.Fld; sqlFldName = $f.Sql; valid = $f.Verdict.valid; primaryReason = $f.Verdict.primaryReason; reasons = @($f.Verdict.reasons) } }
    $cases = @(
        @('r.[status]', $true), @('r.[targetDate]', $true), @('dt.[actPgmrTime]', $true), @('rl.[releaseDate]', $true), @('lkTd.[anyColumn]', $true),
        @("IIF(GetDate() > r.[targetDate], 'Past', 'OK')", $true), @('ISNULL(dt.[actPgmrTime],0)', $true), @('DATEDIFF(day, GETDATE(), r.[targetDate])', $true),
        @('DATEDIFF(day, r.[enteredDateGMT], GETDATE()) / 7', $true), @('CONVERT(varchar(10), r.[targetDate], 101)', $true), @('CONVERT(int, r.[hotfixRequested]) * 2 + 1', $true),
        @("CASE WHEN r.[priority] = 'High' THEN 1 WHEN r.[priority] = 'Critical' THEN 2 ELSE 0 END", $true), @("'literal with ''quote'' inside'", $true),
        @('ISNULL(dt.[estPgmrTime],0) - ISNULL(dt.[actPgmrTime],0)', $true), @('(r.[reqId] + 1) * 2', $true), @('r.[targetDate] IS NULL', $true),
        @('r.[status]; DELETE FROM tblRequests', $false), @('r.[status]; --', $false), @('(SELECT TOP 1 loginName FROM tblUsers)', $false), @("xp_cmdshell('dir')", $false),
        @('r.[status] -- comment', $false), @('r.[status] /* comment */', $false), @('status', $false), @('[status]', $false), @('tblRequests.[status]', $false),
        @('master..sysobjects', $false), @('dbo.fn_secret(r.[reqId])', $false), @('OPENROWSET(''SQLNCLI'', ''x'', ''y'')', $false), @('@@version', $false), @('@x', $false),
        @('r.[doesNotExist]', $false), @('dt.[nope]', $false), @('x.[status]', $false), @('r.status', $false), @('r.[status] UNION SELECT 1', $false), @('(r.[reqId]', $false),
        @('r.[reqId])', $false), @('EXEC sp_who', $false), @('', $false), @('   ', $false), @('r.[status] + `"x`"', $false), @('SUSER_SNAME()', $false), @('GETDATE(); WAITFOR DELAY ''0:0:5''', $false)
    )
    $extra = @()
    foreach ($c in $cases) { $v = Test-SqlExpr $c[0]; $extra += [ordered]@{ expression = $c[0]; expectedValid = $c[1]; actualOracleValid = $v.valid; primaryReason = $v.primaryReason } }
    $mismatch = @($extra | Where-Object { $_.expectedValid -ne $_.actualOracleValid })
    if ($mismatch.Count) { throw ("Validator oracle disagrees with the intended verdict for: " + (($mismatch | ForEach-Object { $_.expression }) -join ' | ')) }
    foreach ($e in $extra) { $e.Remove('actualOracleValid') }
    return [ordered]@{
        description = 'Verdicts of the expression allow-list validator. catalogFields: one verdict per tblReportFields row (3 are deliberately invalid). cases: extra stand-alone expressions. primaryReason = the first violation found scanning left to right; the app may report more reasons but must reject exactly these.'
        reasonCodes = @('EMPTY_EXPRESSION', 'MULTIPLE_STATEMENTS', 'COMMENT_NOT_ALLOWED', 'SUBQUERY', 'FUNCTION_NOT_ALLOWED', 'KEYWORD_NOT_ALLOWED', 'IDENTIFIER_NOT_ALLOWED', 'BARE_IDENTIFIER_NOT_ALLOWED', 'QUALIFIED_NAME_NOT_ALLOWED', 'INVALID_REFERENCE', 'UNKNOWN_COLUMN', 'VARIABLE_NOT_ALLOWED', 'UNBALANCED_PARENTHESES', 'UNKNOWN_CHARACTER')
        allowList = [ordered]@{ aliases = @('r', 'dt', 'rl', 'lkTd'); functions = $script:ExprFunctions; keywords = $script:ExprKeywords; dateParts = $script:ExprDateParts; types = $script:ExprTypes }
        catalogFields = $fields; cases = $extra
    }
}

# ------------------------------------------------------------------ reconciliation ----------
$script:ReconSeverity = @{
    MERGED_ACRS_ACTIVE = 'info'; ACRS_DONE_NO_COMMIT = 'warning'; COMMIT_NOT_ON_MASTER = 'warning'; MULTIPLE_EWCR_COMMIT_SETS = 'info'; PEER_REVIEW_PENDING = 'info'
    PR_REVIEW_PENDING = 'info'; NO_MATCHING_PR = 'info'; CHECKS_FAILED = 'warning'; TRACKER_BEHIND = 'info'; DEPLOYMENT_UNVERIFIED = 'info'
    SOURCE_UNAVAILABLE = 'warning'; SOURCE_UNAUTHORIZED = 'warning'; SOURCE_STALE = 'info'
}

function New-Scenario([string]$Id, [int]$Ewcr, [string]$Workflow, [string[]]$Expect, [string]$Title, [string]$Acrs = 'Ok', [string]$Git = 'Ok', [string]$GitHub = 'Ok', [string]$Fixture = '') {
    return @{ Id = $Id; Ewcr = $Ewcr; Workflow = $Workflow; Expect = $Expect; Title = $Title; AcrsState = $Acrs; GitState = $Git; GitHubState = $GitHub; Fixture = $Fixture }
}

function Get-Scenarios {
    $d = 'direct-to-master'; $p = 'pull-request'
    return @(
        (New-Scenario 'S01' 90001 $d @('MERGED_ACRS_ACTIVE') 'Code on master, ACRS still Programming In Progress, tracker up to date')
        (New-Scenario 'S02' 90002 $d @('PEER_REVIEW_PENDING') 'Code on master, ACRS waiting for the peer reviewer (reviewer holds the current role)')
        (New-Scenario 'S03' 90003 $d @('TRACKER_BEHIND') 'Implemented in ACRS, commit on master, tracker last updated before the commit')
        (New-Scenario 'S04' 90004 $d @('MERGED_ACRS_ACTIVE', 'TRACKER_BEHIND') 'Mirror of the real EWCR 20500 case: on master (lower-case "ewcr90004" subject plus a merge commit that mentions it), ACRS active, tracker older than the newest commit')
        (New-Scenario 'S05' 90005 $d @('COMMIT_NOT_ON_MASTER') 'Only commit is on branch EWCR/90005-MockForm-P3, not an ancestor of origin/master')
        (New-Scenario 'S06' 90006 $d @('MULTIPLE_EWCR_COMMIT_SETS') 'Two commit sets 7 days apart (first pass and rework), both on master, implemented')
        (New-Scenario 'S07' 90007 $d @('ACRS_DONE_NO_COMMIT') 'ACRS says Implemented but git has no commit for the EWCR (git source healthy)')
        (New-Scenario 'S08' 90008 $d @('DEPLOYMENT_UNVERIFIED') 'ACRS In UAT, commit on master, but no UAT date and no dateImplemented in ACRS')
        (New-Scenario 'S09' 90009 $d @('MERGED_ACRS_ACTIVE') 'One commit references two EWCRs (90009 and 90010): found for 90009')
        (New-Scenario 'S10' 90010 $d @('PEER_REVIEW_PENDING') 'Same shared commit: found for 90010, ACRS waiting for peer review')
        (New-Scenario 'S11' 90011 $d @('SOURCE_UNAVAILABLE') 'ACRS database down: no ACRS-based rule may fire (unknown is not negative)' -Acrs 'Unavailable')
        (New-Scenario 'S12' 90012 $p @('PEER_REVIEW_PENDING', 'PR_REVIEW_PENDING', 'CHECKS_FAILED') 'Pull-request mode: open PR 41 with CHANGES_REQUESTED and a failing check; COMMIT_NOT_ON_MASTER is suppressed because an open PR exists' -Fixture 'pulls-by-head-90012')
        (New-Scenario 'S13' 90013 $p @('NO_MATCHING_PR') 'Pull-request mode: GitHub answers with an empty list for EWCR 90013' -Fixture 'pulls-by-head-90013-empty')
        (New-Scenario 'S14' 90013 $d @() 'Same observations as S13 in direct-to-master mode: NO_MATCHING_PR does not apply (not a defect in this workflow)' -Fixture 'pulls-by-head-90013-empty')
        (New-Scenario 'S15' 90014 $p @('MERGED_ACRS_ACTIVE', 'SOURCE_UNAUTHORIZED') 'GitHub 401: SOURCE_UNAUTHORIZED, and NO_MATCHING_PR must NOT fire; git/ACRS rules still work' -GitHub 'Unauthorized' -Fixture 'unauthorized-401')
        (New-Scenario 'S16' 90015 $d @('MERGED_ACRS_ACTIVE', 'SOURCE_STALE') 'Git result served from cache (stale): finding reported with medium confidence plus SOURCE_STALE' -Git 'Stale')
        (New-Scenario 'S17' 90016 $p @('SOURCE_UNAVAILABLE') 'GitHub rate limit (403 with X-RateLimit-Remaining 0): Unavailable, NO_MATCHING_PR must NOT fire' -GitHub 'Unavailable' -Fixture 'rate-limit-403')
        (New-Scenario 'S18' 90161 $d @() 'Tracker-only EWCR that is not in ACRS: ACRS NotFound is a per-source status, not a finding' -Acrs 'NotFound')
        (New-Scenario 'S19' 90017 $d @('SOURCE_UNAVAILABLE') 'ACRS says Implemented but the git source is unavailable: ACRS_DONE_NO_COMMIT must NOT fire' -Git 'Unavailable')
        (New-Scenario 'S20' 90019 $d @() 'Clean case: implemented, commit on master, tracker updated after the commit')
    )
}

function Build-Observation($sc) {
    $n = $sc.Ewcr
    $req = $script:IdxReqById[$n]
    $obs = [ordered]@{}
    # ACRS
    $a = [ordered]@{ state = $sc.AcrsState }
    if ($req -and $sc.AcrsState -ne 'NotFound') {
        $envDate = switch ($req.environment) { 'Programming' { $req.dateInDev } 'Test' { $req.dateInTest } 'UAT' { $req.dateInUAT } 'Stage' { $req.dateInStage } 'Prod' { $req.dateImplemented } default { $null } }
        $peerOpen = [bool](@($script:T.tblRequestAssignments | Where-Object { $_.intSysId -eq $req.intSysId -and $_.role -eq $script:RolePeer -and $_.currentRole }).Count -gt 0)
        $a.reqState = $req.reqState; $a.status = $req.status; $a.environment = $req.environment; $a.dateImplemented = (IsoDate $req.dateImplemented); $a.dateForCurrentEnvironment = (IsoDate $envDate); $a.peerReviewerHoldsCurrentRole = $peerOpen
    }
    $obs.acrs = $a
    # git
    $g = [ordered]@{ state = $sc.GitState }
    $gx = $script:GitExpectedByEwcr["$n"]
    $commits = @()
    if ($gx) { foreach ($ref in $gx.commitRefs) { $c = $script:GitCommitByRef[$ref]; $commits += [ordered]@{ ref = $c.ref; date = $c.authorDate.Substring(0, 10); onMaster = [bool]$c.onMaster; isMerge = [bool]$c.isMerge } } }
    $g.commits = $commits
    $g.commitSets = $(if ($gx) { @($gx.commitSetsOnWorkCommits | ForEach-Object { , @($_) }).Count } else { 0 })
    $obs.git = $g
    # github
    $h = [ordered]@{ state = $sc.GitHubState; fixture = $sc.Fixture; pullRequests = @() }
    if ($sc.GitHubState -in @('Ok', 'Stale') -and $script:GitHubPrs.ContainsKey($n)) { $h.pullRequests = @($script:GitHubPrs[$n] | ForEach-Object { [ordered]@{ number = $_.number; state = $_.state; hasApprovedReview = $_.approved; changesRequested = $_.changesRequested; hasFailedCheck = $_.checksFailed } }) }
    $obs.github = $h
    # tracker
    $it = @($script:TrackerItems | Where-Object { @($_.refs).Count -and $_.refs[0] -eq "EWCR $n" } | Select-Object -First 1)
    $obs.tracker = [ordered]@{ present = ($it.Count -gt 0); lastUpdate = $(if ($it.Count) { $it[0].lastUpdate } else { $null }) }
    return $obs
}

function Evaluate-Reconciliation($sc, $obs) {
    $findings = New-Object System.Collections.ArrayList
    $usable = { param($s) $s -eq 'Ok' -or $s -eq 'Stale' }
    $add = { param($code, $sources) [void]$findings.Add([ordered]@{ code = $code; severity = $script:ReconSeverity[$code]; sources = @($sources); confidence = 'high' }) }
    $acrsOk = & $usable $obs.acrs.state; $gitOk = & $usable $obs.git.state; $ghOk = & $usable $obs.github.state
    $commits = @($obs.git.commits); $onMaster = @($commits | Where-Object { $_.onMaster })
    $pr = ($sc.Workflow -eq 'pull-request')
    $openPrs = @($obs.github.pullRequests | Where-Object { $_.state -eq 'open' })
    $status = $obs.acrs.status
    # source states
    foreach ($src in 'acrs', 'git', 'github') {
        $st = $obs[$src].state
        if ($st -eq 'Unavailable') { & $add 'SOURCE_UNAVAILABLE' @($src) }
        elseif ($st -eq 'Unauthorized') { & $add 'SOURCE_UNAUTHORIZED' @($src) }
        elseif ($st -eq 'Stale') { & $add 'SOURCE_STALE' @($src) }
    }
    if ($acrsOk -and $gitOk -and $onMaster.Count -ge 1 -and $obs.acrs.reqState -eq 'Open' -and ($status -eq $script:ST.PP -or $status -eq $script:ST.PIP)) { & $add 'MERGED_ACRS_ACTIVE' @('acrs', 'git') }
    $doneSet = @($script:ST.RTD, $script:ST.PT, $script:ST.UAT, $script:ST.IMP)
    if ($acrsOk -and $gitOk -and $commits.Count -eq 0 -and ($doneSet -contains $status -or $obs.acrs.dateImplemented)) { & $add 'ACRS_DONE_NO_COMMIT' @('acrs', 'git') }
    if ($gitOk -and $commits.Count -ge 1 -and $onMaster.Count -eq 0 -and -not ($pr -and $ghOk -and $openPrs.Count -gt 0)) { & $add 'COMMIT_NOT_ON_MASTER' @('git') }
    if ($gitOk -and $obs.git.commitSets -ge 2) { & $add 'MULTIPLE_EWCR_COMMIT_SETS' @('git') }
    if ($acrsOk -and ($obs.acrs.peerReviewerHoldsCurrentRole -or $status -eq $script:ST.PPPR)) { & $add 'PEER_REVIEW_PENDING' @('acrs') }
    if ($pr -and $ghOk -and @($openPrs | Where-Object { -not $_.hasApprovedReview }).Count -gt 0) { & $add 'PR_REVIEW_PENDING' @('github') }
    if ($pr -and $ghOk -and @($obs.github.pullRequests).Count -eq 0) { & $add 'NO_MATCHING_PR' @('github') }
    if ($ghOk -and @($obs.github.pullRequests | Where-Object { $_.hasFailedCheck }).Count -gt 0) { & $add 'CHECKS_FAILED' @('github') }
    if ($obs.tracker.present -and $gitOk -and $commits.Count -ge 1) {
        $newest = ($commits | ForEach-Object { $_.date } | Sort-Object | Select-Object -Last 1)
        if ($obs.tracker.lastUpdate -lt $newest) { & $add 'TRACKER_BEHIND' @('tracker', 'git') }
    }
    if ($acrsOk -and $gitOk -and $onMaster.Count -ge 1 -and ($status -in @($script:ST.PT, $script:ST.UAT, $script:ST.IMP)) -and -not $obs.acrs.dateImplemented -and -not $obs.acrs.dateForCurrentEnvironment) { & $add 'DEPLOYMENT_UNVERIFIED' @('acrs', 'git') }
    $stale = @('acrs', 'git', 'github') | Where-Object { $obs[$_].state -eq 'Stale' }
    foreach ($f in $findings) {
        if ($f.code -ne 'SOURCE_STALE' -and @($f.sources | Where-Object { $stale -contains $_ }).Count) { $f.confidence = 'medium' }
    }
    return @($findings | Sort-Object { $_.code })
}

function Build-Reconciliation {
    $out = @()
    foreach ($sc in (Get-Scenarios)) {
        $obs = Build-Observation $sc
        $f = Evaluate-Reconciliation $sc $obs
        $codes = @($f | ForEach-Object { $_.code })
        $want = @($sc.Expect | Sort-Object)
        if ((($codes | Sort-Object) -join ',') -ne ($want -join ',')) { throw "Scenario $($sc.Id) (EWCR $($sc.Ewcr)): rule oracle gave [$($codes -join ',')] but the intended result is [$($want -join ',')]" }
        $out += [ordered]@{ id = $sc.Id; ewcr = $sc.Ewcr; workflow = $sc.Workflow; title = $sc.Title; observations = $obs; expectedFindings = @($f) }
    }
    return $out
}
