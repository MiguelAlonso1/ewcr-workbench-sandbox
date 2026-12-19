# Requests, assignments, dates/hours, milestones, history, obstacles, recently-viewed, releases, statuses.
# Everything is derived from the seeded RNG plus an explicit override table for the scenario/edge-case requests.

$script:StatusDefs = @(
    @{ Name = 'Pending Coding Estimate';                Order = 10; Env = 'Programming'; Role = 'Lead' },
    @{ Name = 'Pending Programming';                    Order = 20; Env = 'Programming'; Role = 'Programmer' },
    @{ Name = 'Programming In Progress';                Order = 30; Env = 'Programming'; Role = 'Programmer' },
    @{ Name = 'Pending Programming Peer Review';        Order = 40; Env = 'Programming'; Role = 'Programmer Peer Reviewer' },
    @{ Name = 'Programming Complete, Ready To Deploy';  Order = 50; Env = 'Programming'; Role = 'Lead' },
    @{ Name = 'Pending Test';                           Order = 60; Env = 'Test';        Role = 'Tester' },
    @{ Name = 'In UAT';                                 Order = 70; Env = 'UAT';         Role = 'Tester' },
    @{ Name = 'Implemented';                            Order = 80; Env = 'Prod';        Role = $null }
)
$script:StatusByName = @{}
foreach ($s in $script:StatusDefs) { $script:StatusByName[$s.Name] = $s }
$script:ST = @{ PCE = 'Pending Coding Estimate'; PP = 'Pending Programming'; PIP = 'Programming In Progress'; PPPR = 'Pending Programming Peer Review'
                RTD = 'Programming Complete, Ready To Deploy'; PT = 'Pending Test'; UAT = 'In UAT'; IMP = 'Implemented' }
$script:Systems = @('ERNIE Web', 'ERNIE V4', 'ERNIE Proposal', 'Other')
$script:RoleProg = 'Programmer'; $script:RolePeer = 'Programmer Peer Reviewer'; $script:RoleLead = 'Lead'; $script:RoleTester = 'Tester'
$script:RoleContrib = 'Contributor - Programming Contributor'
$script:Releases = @(
    @{ Desc = 'MR-2609'; Rel = '2026-09-25'; Freeze = '2026-09-11' }, @{ Desc = 'MR-2610'; Rel = '2026-10-30'; Freeze = '2026-10-16' },
    @{ Desc = 'MR-2611'; Rel = '2026-11-20'; Freeze = '2026-11-06' }, @{ Desc = 'MR-2612'; Rel = '2026-12-18'; Freeze = '2026-12-04' },
    @{ Desc = 'MR-2701'; Rel = '2027-01-22'; Freeze = '2027-01-08' }, @{ Desc = 'MR-2702'; Rel = '2027-02-26'; Freeze = '2027-02-12' }
)

function Quarter([double]$x) { return [math]::Round($x * 4) / 4 }
function Local-Date([datetime]$utc) { return $utc.AddHours(-5).Date }

function New-Ov {
    param([int]$I, [string]$Sys = 'ERNIE Web', [string]$Status, [string]$Target = '', [string]$Impl = '', [string]$Prog, [string]$Peer, [string]$Lead, [string]$Tester,
          [string[]]$Contrib = @(), [int]$Wait = -1, [string]$Desc, [string]$ReqState, [switch]$NoAssign, [switch]$NoDt, [switch]$NullInUat, [string]$Env)
    return @{ I = $I; Sys = $Sys; Status = $Status; Target = $Target; Impl = $Impl; Prog = $Prog; Peer = $Peer; Lead = $Lead; Tester = $Tester; Contrib = $Contrib
              Wait = $Wait; Desc = $Desc; ReqState = $ReqState; NoAssign = [bool]$NoAssign; NoDt = [bool]$NoDt; NullInUat = [bool]$NullInUat; Env = $Env }
}

function Get-Overrides {
    $J = $script:NameJose; $S = $script:NameSean; $A = $script:NameAnne; $C = $script:NameChris; $T = $script:CurrentUserName
    $st = $script:ST
    $o = @{}
    $list = @(
        # ---- reconciliation scenario requests (90001-90019) ----
        (New-Ov 1  -Status $st.PIP  -Target '2026-12-23' -Prog $T -Peer $J -Lead $A -Wait 6)
        (New-Ov 2  -Status $st.PPPR -Target '2026-12-22' -Prog $J -Peer $T -Lead 'Tomasz Kowalski' -Wait 4)
        (New-Ov 3  -Status $st.IMP  -Target '2026-12-16' -Impl '2026-12-16' -Prog $S -Peer 'Priya Raman')
        (New-Ov 4  -Status $st.PIP  -Target '2026-12-21' -Prog $T -Peer $S -Lead 'Tomasz Kowalski' -Wait 3)
        (New-Ov 5  -Status $st.PIP  -Target '2026-12-22' -Prog $T -Peer 'Priya Raman' -Wait 2)
        (New-Ov 6  -Status $st.IMP  -Target '2026-12-17' -Impl '2026-12-17' -Prog $S -Peer $J)
        (New-Ov 7  -Status $st.IMP  -Target '2026-12-10' -Impl '2026-12-10' -Prog 'Priya Raman' -Peer $A)
        (New-Ov 8  -Status $st.UAT  -Target '2026-12-24' -Prog $A -Peer 'Priya Raman' -Tester $T -Wait 5 -NullInUat)
        (New-Ov 9  -Status $st.PIP  -Target '2026-12-23' -Prog $T -Peer 'Fatima Al-Sayed' -Wait 4)
        (New-Ov 10 -Status $st.PPPR -Target '2026-12-21' -Prog 'Fatima Al-Sayed' -Peer 'Hannah Fischer' -Wait 3)
        (New-Ov 11 -Status $st.PIP  -Target '2026-12-24' -Prog $J -Peer 'Diego Alvarez' -Wait 2)
        (New-Ov 12 -Status $st.PPPR -Target '2026-12-22' -Prog $J -Peer $T -Wait 1)
        (New-Ov 13 -Status $st.PP   -Target '2026-12-29' -Prog 'Hannah Fischer' -Wait 8)
        (New-Ov 14 -Status $st.PIP  -Target '2026-12-22' -Prog $T -Peer $S -Wait 3)
        (New-Ov 15 -Status $st.PIP  -Target '2026-12-23' -Prog $C -Peer 'Priya Raman' -Wait 5)
        (New-Ov 16 -Status $st.PP   -Target '2026-12-30' -Prog 'Diego Alvarez' -Wait 9)
        (New-Ov 17 -Status $st.IMP  -Target '2026-12-14' -Impl '2026-12-14' -Prog 'Fatima Al-Sayed' -Peer 'Tomasz Kowalski')
        (New-Ov 18 -Status $st.PCE  -Target 'NULL' -Lead 'Tomasz Kowalski' -Wait 7)
        (New-Ov 19 -Status $st.IMP  -Target '2026-12-17' -Impl '2026-12-17' -Prog $T -Peer $S)
        # ---- current user's other open and closed work ----
        (New-Ov 20 -Status $st.RTD  -Target '2026-12-21' -Prog $J -Peer $S -Lead $T -Wait 2)
        (New-Ov 21 -Status $st.PP   -Target '2026-12-11' -Prog $T -Wait 12)
        (New-Ov 22 -Sys 'ERNIE V4' -Status $st.PIP -Target '2026-12-24' -Prog 'Tomasz Kowalski' -Peer $A -Contrib @($T) -Wait 6)
        (New-Ov 23 -Status $st.PIP  -Target '2026-12-30' -Prog 'Priya Raman' -Peer $J -Lead $T -Wait 10)
        (New-Ov 24 -Status $st.PIP  -Target '2027-01-08' -Prog 'Fatima Al-Sayed' -Peer $T -Wait 4)
        (New-Ov 25 -Status $st.IMP  -Target '2026-12-02' -Impl '2026-12-02' -Prog $T -Peer $A)
        (New-Ov 26 -Status $st.IMP  -Target '2026-11-24' -Impl '2026-11-24' -Prog $T -Peer $J)
        (New-Ov 27 -Sys 'ERNIE V4' -Status $st.IMP -Target '2026-12-08' -Impl '2026-12-08' -Prog 'Hannah Fischer' -Peer $T)
        # ---- text / data edge cases ----
        (New-Ov 40 -Status $st.PIP  -Prog $A -Peer $S -Wait 3 -Target '2026-12-28')
        (New-Ov 41 -Status $st.PP   -Prog $S -Wait 2 -Target '2026-12-29')
        (New-Ov 42 -Status $st.PIP  -Prog 'Priya Raman' -Peer $J -Wait 5 -Target '2027-01-05')
        (New-Ov 43 -Status $st.PIP  -Prog $J -Peer 'Tomasz Kowalski' -Wait 4 -Target '2027-01-06')
        (New-Ov 44 -Status $st.PIP  -Prog $C -Peer 'Fatima Al-Sayed' -Wait 1 -Target '2026-12-23')
        (New-Ov 45 -Status $st.PCE  -Target 'NULL' -NoAssign -NoDt -Wait 11)
        (New-Ov 46 -Status $st.PT   -Target '2026-12-28' -Prog $J -Lead $J -Tester $J -Peer 'Hannah Fischer' -Wait 3)
        (New-Ov 47 -Status $st.PP   -Target '2026-12-04' -Prog $J -ReqState 'Closed' -Wait 14)
        (New-Ov 48 -Status $st.PIP  -Target '2026-12-09' -Prog 'Wei Zhang' -Peer $S -Wait 20)
        (New-Ov 49 -Sys 'ERNIE Proposal' -Status $st.PP -Target '2026-12-30' -Prog 'Olivia Brandt' -Wait 6)
        (New-Ov 50 -Status $st.PPPR -Target '2026-12-23' -Prog $C -Peer $C -Wait 9)
        (New-Ov 51 -Status $st.PIP  -Target '2026-12-19' -Prog 'Diego Alvarez' -Peer $A -Wait 2)
        (New-Ov 52 -Sys 'ERNIE V4' -Status $st.PP -Target '2026-12-19' -Prog 'Tomasz Kowalski' -Wait 1)
        (New-Ov 53 -Status $st.PIP  -Target '2026-12-18' -Prog $S -Peer 'Priya Raman' -Wait 6)
        (New-Ov 54 -Status $st.PPPR -Target '2026-12-18' -Prog 'Hannah Fischer' -Peer $J -Wait 7)
        (New-Ov 55 -Status $st.PIP  -Target '2026-10-02' -Prog 'Wei Zhang' -Peer $A -Wait 40)
    )
    foreach ($x in $list) { $o[$x.I] = $x }
    return $o
}

function Actor($p, [string]$status) {
    # who performed the status change
    if ($status -eq $script:ST.PCE -and $p.Lead) { return $p.Lead }
    if ($status -eq $script:ST.RTD -and $p.Peer) { return $p.Peer }
    if ($status -eq $script:ST.PT -and $p.Lead) { return $p.Lead }
    if ($status -eq $script:ST.UAT -and $p.Tester) { return $p.Tester }
    if ($status -eq $script:ST.IMP) { if ($p.Lead) { return $p.Lead } elseif ($p.Tester) { return $p.Tester } }
    if ($p.Prog) { return $p.Prog }
    if ($p.Lead) { return $p.Lead }
    return 'Tomasz Kowalski'
}

function Build-Requests {
    $ov = Get-Overrides
    $cyc = @('overdue', 'overdue', 'next7', 'nextMonth', 'overdue', 'nextWorkDay', 'today', 'next7', 'nextMonth', 'null', 'overdue', 'tomorrow', 'next7', 'nextMonth', 'overdue', 'nextWorkDay', 'next7', 'later', 'overdue', 'nextMonth')
    $peerWait = @(0, 1, 1, 2, 3, 4, 5, 6, 8, 9, 12, 15, 19, 23, 31)
    $progPool = @($script:NameJose, $script:NameSean, $script:NameAnne, $script:NameChris, 'Priya Raman', 'Tomasz Kowalski', 'Fatima Al-Sayed', 'Hannah Fischer', 'Diego Alvarez')
    $peerPool = @($progPool[0], $progPool[1], $progPool[2], 'Priya Raman', 'Tomasz Kowalski', 'Fatima Al-Sayed', 'Hannah Fischer', 'Diego Alvarez')
    $leadPool = @($progPool[2], 'Tomasz Kowalski', 'Diego Alvarez', 'Fatima Al-Sayed')
    $testerPool = @('Priya Raman', 'Fatima Al-Sayed', 'Hannah Fischer', 'Diego Alvarez', 'Olivia Brandt')
    $contribPool = @($progPool[1], $progPool[0], 'Hannah Fischer', $script:NameChris, 'Olivia Brandt')
    $reqBy = @('Alex Morgan', 'Jamie Rivera', 'Casey Nguyen', 'Taylor Brooks', 'Jordan Patel', 'Riley Chen')
    $depts = @('Mock Actuarial', 'Mock Underwriting', 'Mock Compliance', 'Mock Finance')
    $priorities = @('Critical', 'High', 'Medium', 'Low')
    $types = @('Enhancement', 'Defect', 'Maintenance')
    $tmpl = @('Run Phase III review process prompt on frmMockForm{0}', 'Run Phase III review process prompt on frmMockForm{0}', 'Run review process prompt on frmMockForm{0}',
              'Fix returned items on frmMockForm{0}', 'Convert grids on frmMockForm{0}', 'Update export columns on frmMockForm{0}', 'Add pending-changes tracking to frmMockForm{0}')
    $hoursPool = @(0.5, 1, 2, 2.5, 3, 3.5, 4, 6, 8, 12.25, 16, 24.5, 40)
    $peerCount = 0
    $plans = New-Object System.Collections.ArrayList

    foreach ($i in 1..160) {
        # fixed number of random draws per request, whatever the overrides are
        $d = @{}
        foreach ($k in 'sys', 'status', 'prio', 'type', 'off', 'peer', 'lead', 'contrib', 'wait', 'hours', 'misc', 'tester') { $d[$k] = RInt 0 100 }
        $d.off = RInt 0 28
        $steps = @(1..8 | ForEach-Object { RInt 1 6 })
        $o = $ov[$i]
        $p = @{ I = $i; ReqId = 90000 + $i; SysId = 700000 + $i }

        # ---- system and status ----
        $sys = if ($d.sys -lt 74) { 'ERNIE Web' } elseif ($d.sys -lt 86) { 'ERNIE V4' } elseif ($d.sys -lt 95) { 'ERNIE Proposal' } else { 'Other' }
        $sv = $d.status
        $status = if ($sv -lt 5) { $script:ST.PCE } elseif ($sv -lt 25) { $script:ST.PP } elseif ($sv -lt 50) { $script:ST.PIP } elseif ($sv -lt 64) { $script:ST.PPPR } elseif ($sv -lt 72) { $script:ST.RTD } elseif ($sv -lt 78) { $script:ST.PT } elseif ($sv -lt 83) { $script:ST.UAT } else { $script:ST.IMP }
        if ($sys -eq 'Other' -and ($status -in @($script:ST.PCE, $script:ST.PT, $script:ST.UAT))) { $status = $script:ST.PIP }
        if ($o) { $sys = $o.Sys; $status = $o.Status }
        $p.System = $sys; $p.Status = $status
        $def = $script:StatusByName[$status]
        $p.Env = $def.Env
        if ($status -eq $script:ST.UAT -and -not $o -and ($i % 2 -eq 0)) { $p.Env = 'Stage' }
        $p.ReqState = if ($status -eq $script:ST.IMP) { 'Closed' } else { 'Open' }
        if ($o -and $o.ReqState) { $p.ReqState = $o.ReqState }

        # ---- target / implemented dates ----
        $impl = $null; $target = $null
        if ($status -eq $script:ST.IMP) {
            if ($o -and $o.Impl) { $impl = D $o.Impl } else { $impl = Prev-Weekday ($script:AnchorDate.AddDays(-(1 + ($d.off * 2 + ($i % 5))))) }
            $target = if ($o -and $o.Target) { D $o.Target } else { Prev-Weekday $impl.AddDays(($d.misc % 5) - 3) }
        }
        else {
            $cat = $cyc[($i - 1) % 20]
            $target = switch ($cat) {
                'overdue'     { Prev-Weekday ($script:AnchorDate.AddDays(-(1 + $d.off * 2))) }
                'today'       { $script:AnchorDate }
                'tomorrow'    { $script:AnchorDate.AddDays(1) }
                'nextWorkDay' { D '2026-12-21' }
                'next7'       { (D '2026-12-22').AddDays($d.off % 4) }
                'nextMonth'   { Next-Weekday ((D '2026-12-28').AddDays($d.off)) }
                'later'       { Next-Weekday ((D '2027-02-01').AddDays($d.off)) }
                default       { $null }
            }
            if ($o -and $o.Target) { $target = if ($o.Target -eq 'NULL') { $null } else { D $o.Target } }
        }
        $p.Target = $target; $p.Impl = $impl

        # ---- people ----
        $prog = $progPool[(($i * 7 + 3) % 9)]
        $peer = $peerPool[(($i * 5 + 1) % 8)]; if ($peer -eq $prog) { $peer = $peerPool[(($i * 5 + 2) % 8)] }
        $lead = if ($d.lead -lt 70 -or $status -in @($script:ST.PCE, $script:ST.RTD)) { $leadPool[$d.lead % 4] } else { $null }
        $tester = if ($status -in @($script:ST.PT, $script:ST.UAT, $script:ST.IMP) -and $sys -ne 'Other') { $testerPool[$d.tester % 5] } else { $null }
        $contrib = @(); if ($d.contrib -lt 25) { $contrib += $contribPool[$d.contrib % 5] }; if ($d.contrib -lt 6) { $contrib += $contribPool[($d.contrib + 2) % 5] }
        if ($def.Order -lt 30) { $peer = $null }
        if ($o) { $prog = $o.Prog; $peer = $o.Peer; $lead = $o.Lead; $tester = $o.Tester; $contrib = @($o.Contrib) }
        if ($o -and $o.NoAssign) { $prog = $null; $peer = $null; $lead = $null; $tester = $null; $contrib = @() }
        if (-not $o -and $status -eq $script:ST.PCE) { $prog = $null }
        if (-not $o -and $status -eq $script:ST.PP -and $lead -eq $null -and $prog -eq $null) { $prog = $progPool[1] }
        $p.Prog = $prog; $p.Peer = $peer; $p.Lead = $lead; $p.Tester = $tester; $p.Contrib = @($contrib | Where-Object { $_ -and $_ -ne $prog })
        $p.NoAssign = [bool]($o -and $o.NoAssign); $p.NoDt = [bool]($o -and $o.NoDt) -or (-not $o -and $status -eq $script:ST.PCE -and ($i % 3 -eq 0))
        $p.NullInUat = [bool]($o -and $o.NullInUat)

        # ---- timeline (status chain) ----
        $wait = if ($o -and $o.Wait -ge 0) { $o.Wait } elseif ($status -eq $script:ST.PPPR) { $peerWait[$peerCount % $peerWait.Count] } else { $d.wait % 15 }
        if ($status -eq $script:ST.PPPR -and -not ($o -and $o.Wait -ge 0)) { $peerCount++ }
        if ($status -eq $script:ST.IMP) { $last = $impl.AddHours(19 - ($d.misc % 5)) }                          # UTC time on the implemented day
        else { $last = $script:AnchorUtc.AddDays(-$wait).AddHours(-($d.misc % 8)) }
        if ($last -gt $script:AnchorUtc) { $last = $script:AnchorUtc.AddMinutes(-20) }
        $ladder = if ($sys -eq 'Other') { @($script:ST.PP, $script:ST.PIP, $script:ST.PPPR, $script:ST.RTD, $script:ST.IMP) }
                  else { @($script:ST.PCE, $script:ST.PP, $script:ST.PIP, $script:ST.PPPR, $script:ST.RTD, $script:ST.PT, $script:ST.UAT, $script:ST.IMP) }
        $upto = [array]::IndexOf($ladder, $status)
        $chainStatuses = @($ladder[0..$upto])
        if ($chainStatuses.Count -gt 1 -and $chainStatuses[0] -eq $script:ST.PCE -and ($d.misc % 5) -gt 1) { $chainStatuses = @($chainStatuses[1..($chainStatuses.Count - 1)]) }
        $chain = @(); $at = $last
        for ($k = $chainStatuses.Count - 1; $k -ge 0; $k--) {
            $stName = $chainStatuses[$k]
            $env = $script:StatusByName[$stName].Env
            if ($k -eq $chainStatuses.Count - 1) { $env = $p.Env }
            $chain = , @{ Status = $stName; Env = $env; At = $at } + $chain
            $at = $at.AddDays(-$steps[$k % 8]).AddHours(-($steps[($k + 3) % 8]))
        }
        $p.Chain = $chain; $p.LastEntered = $last
        $first = $chain[0].At
        $p.EnteredUtc = $first.AddDays(-($d.misc % 3)).AddHours(-($d.hours % 9))
        $p.LastUpdUtc = [datetime]::new([math]::Min($last.AddHours($d.hours % 40).Ticks, $script:AnchorUtc.AddMinutes(-30).Ticks))
        if ($p.LastUpdUtc -lt $last) { $p.LastUpdUtc = $last }
        $p.Wait = $wait

        # ---- env dates ----
        $firstOf = { param($s) $e = $chain | Where-Object { $_.Status -eq $s } | Select-Object -First 1; if ($e) { return (Local-Date $e.At) } else { return $null } }
        $p.DateInDev = Local-Date $first
        $p.DateInTest = & $firstOf $script:ST.PT
        $p.DateInUat = & $firstOf $script:ST.UAT
        $p.DateInStage = $null
        if ($p.DateInUat -and ($p.Env -eq 'Stage' -or $status -eq $script:ST.IMP)) { $p.DateInStage = $p.DateInUat.AddDays(1) }
        if ($p.DateInStage -and $p.DateInStage -gt $script:AnchorDate) { $p.DateInStage = $script:AnchorDate }
        if ($p.NullInUat) { $p.DateInUat = $null }
        if ($status -eq $script:ST.IMP -and $sys -eq 'Other') { $p.DateInTest = $null; $p.DateInUat = $null; $p.DateInStage = $null }

        # ---- text ----
        $nnn = '{0:000}' -f $i
        $desc = [string]::Format($tmpl[$i % 7], $nnn)
        if ($sys -eq 'ERNIE Proposal' -and $i % 2 -eq 0) { $desc = "Update proposal letter template $nnn" }
        if ($i -eq 40) {
            $desc = 'Run Phase III review process prompt on frmMockForm040 - '
            $filler = 'long description used to test the 175 character limit of simpleDesc and truncation in grids '
            while ($desc.Length -lt 175) { $desc += $filler }
            $desc = $desc.Substring(0, 175).TrimEnd()
            while ($desc.Length -lt 175) { $desc += 'x' }
        }
        if ($i -eq 41) { $desc = 'Run Phase III review process prompt on frmMockForm041 <script>alert(1)</script>' }
        if ($o -and $o.Desc) { $desc = $o.Desc }
        $p.Desc = $desc
        $p.Priority = if ($d.prio -lt 8) { $priorities[0] } elseif ($d.prio -lt 35) { $priorities[1] } elseif ($d.prio -lt 85) { $priorities[2] } else { $priorities[3] }
        $p.Type = $types[$d.type % 3]
        $p.RequestedBy = $reqBy[$d.misc % 6]; $p.Dept = $depts[$d.type % 4]
        $p.Hours = $d.hours; $p.Misc = $d.misc; $p.Steps = $steps
        $p.HoursPool = $hoursPool
        [void]$plans.Add($p)
    }
    $script:Plans = $plans
}

function Build-RequestTables {
    $T = $script:T
    $reqs = New-Object System.Collections.ArrayList
    $dts = New-Object System.Collections.ArrayList
    $asg = New-Object System.Collections.ArrayList
    $hoursPool = @(0.5, 1, 2, 2.5, 3, 3.5, 4, 6, 8, 12.25, 16, 24.5, 40)
    $hrs2 = @(0.5, 1, 1.5, 2, 3, 4)

    $memo = New-Object System.Text.StringBuilder
    $n = 0
    while ($memo.Length -lt 20000) { $n++; [void]$memo.Append("Memo paragraph $n - mock detail text used to test very long memo fields, wrapping and Excel cell limits. ") }
    $memo20k = $memo.ToString().Substring(0, 20000)
    $emoji = [char]::ConvertFromUtf32(0x1F600)
    $check = [string][char]0x2713
    $uml = 'caf' + [char]0xE9 + ' na' + [char]0xEF + 've ' + [char]0xFC + 'ber'

    foreach ($p in $script:Plans) {
        $i = $p.I; $def = $script:StatusByName[$p.Status]; $isImp = ($p.Status -eq $script:ST.IMP)
        $r = Row
        $r.intSysId = $p.SysId; $r.system = $p.System; $r.reqId = $p.ReqId; $r.version = 0; $r.reqState = $p.ReqState
        $r.requestedBy = $p.RequestedBy; $r.requestorDept = $p.Dept
        $r.lead = $p.Lead; $r.leadPeerReviewer = $(if ($p.Lead -and $p.Misc % 3 -eq 0) { 'Diego Alvarez' } else { $null })
        # current role holder
        $curRole = $def.Role
        $holder = $null; $curName = $null
        $roleMap = @{}
        if ($p.Prog) { $roleMap[$script:RoleProg] = $p.Prog }
        if ($p.Peer) { $roleMap[$script:RolePeer] = $p.Peer }
        if ($p.Lead) { $roleMap[$script:RoleLead] = $p.Lead }
        if ($p.Tester) { $roleMap[$script:RoleTester] = $p.Tester }
        if ($curRole -and $roleMap.ContainsKey($curRole)) { $holder = $curRole; $curName = $roleMap[$curRole] }
        elseif ($curRole -and -not $isImp -and $roleMap.ContainsKey($script:RoleProg)) { $holder = $script:RoleProg; $curName = $roleMap[$script:RoleProg] }
        if ($p.NoAssign) { $holder = $null; $curName = $null }
        $p.CurrentRole = $holder; $p.CurrentName = $curName
        $r.assignedTo = $curName
        $r.reason = $(if ($i % 4 -eq 0) { 'Regulatory' } else { 'Business Need' }); $r.priority = $p.Priority; $r.typeOfChange = $p.Type
        $r.environment = $p.Env; $r.status = $p.Status; $r.rank = $i
        $r.desiredDate = $(if ($p.Target) { $p.Target.AddDays(-7) } else { $null }); $r.targetDate = $p.Target
        $r.dateInDev = $p.DateInDev; $r.dateInTest = $p.DateInTest; $r.dateInUAT = $p.DateInUat; $r.dateInStage = $p.DateInStage; $r.dateImplemented = $p.Impl
        $r.categoryOfChange = @('Application', 'Data', 'Report')[$p.Misc % 3]; $r.specificCategory = @('Screen', 'Rate table', 'Export', 'Import')[$p.Hours % 4]
        $r.simpleDesc = $p.Desc
        # detail description
        $detail = if ($p.Misc % 10 -lt 3) { $null } else { "Mock detail for EWCR $($p.ReqId). Scope: review frmMockForm$('{0:000}' -f $i) and its grids. Expected result: parity with the reference form." }
        if ($i -eq 42) { $detail = $memo20k }
        if ($i -eq 43) { $detail = "Detail text with SQL-looking content: '; DROP TABLE tblRequests;-- and a second quote ' here." }
        if ($i -eq 44) { $detail = "Line 1 with emoji $emoji and accents $uml`r`nLine 2: tab`there, 'quotes', `"double quotes`", <b>bold</b> & ampersand $check`r`nLine 3: end" }
        if ($i -eq 41) { $detail = 'Contains markup that must be shown as text: <img src=x onerror=alert(1)> and <script>alert(2)</script>' }
        $r.detailDesc = $detail
        $r.prjDesc = $(if ($p.Misc % 4 -eq 0) { 'MOCKPRJ-{0:00}' -f (1 + $p.Misc % 6) } else { $null })
        $r.hotfixRequested = [bool]($p.Misc % 23 -eq 0); $r.requiresUAT = [bool]($p.Misc % 3 -eq 0); $r.workaround = [bool]($p.Misc % 11 -eq 0)
        $r.correspondingECR = $(if ($p.Misc % 13 -eq 0) { 'MOCK-ECR-{0:000}' -f $i } else { $null })
        $r.impactDirectRateCalc = [bool]($p.Misc % 7 -eq 0); $r.impactDirectForms = [bool]($p.Misc % 5 -eq 0); $r.impactDirectReporting = [bool]($p.Misc % 6 -eq 0); $r.impactIndirectReporting = [bool]($p.Misc % 9 -eq 0)
        $r.pgmrPeerReviewer = $p.Peer; $r.programmer = $p.Prog
        # release
        $relDate = if ($isImp) { $p.Impl } else { $p.Target }
        $rel = $null
        if ($relDate) { $rel = ($script:Releases | Where-Object { (D $_.Rel) -ge $relDate } | Select-Object -First 1); if (-not $rel) { $rel = $script:Releases[-1] } }
        $p.Release = $(if ($rel) { $rel.Desc } else { $null })
        $r.releaseDesc = $p.Release
        $r.affectsMedical = [bool]($p.Misc % 2 -eq 0); $r.affectsDental = [bool]($p.Misc % 3 -eq 0); $r.affectsVision = [bool]($p.Misc % 5 -eq 0); $r.affectsGlobal = [bool]($p.Misc % 17 -eq 0)
        $c1 = @($p.Contrib)
        $r.contributor1 = $(if ($c1.Count -ge 1) { $c1[0] } else { $null }); $r.contributor1role = $(if ($c1.Count -ge 1) { 'Programming Contributor' } else { $null })
        $r.contributor2 = $(if ($c1.Count -ge 2) { $c1[1] } else { $null }); $r.contributor2role = $(if ($c1.Count -ge 2) { 'Programming Contributor' } else { $null })
        $r.mgrReviewer = $(if ($p.Misc % 8 -eq 0) { 'Tomasz Kowalski' } else { $null })
        $r.dateStampRequired = [bool]($p.Misc % 19 -eq 0); $r.infoOnlyDeploy = [bool]($p.Misc % 29 -eq 0)
        $r.affectedAccts = $(if ($p.Misc % 6 -eq 0) { 'ALL' } else { $null })
        $r.deployNotes = $(if ($isImp -and $p.Misc % 2 -eq 0) { 'Deployed with release ' + $p.Release + '.' } else { $null })
        $pn = $null
        if ($p.Misc % 4 -eq 1) { $pn = "Programmer note for EWCR $($p.ReqId): checked grid sorting and export." }
        if ($i -eq 43) { $pn = "Note with injection attempt: x'; DROP TABLE tblRequests;--" }
        if ($i -eq 44) { $pn = "Note with CRLF`r`nsecond line and emoji $emoji" }
        $r.pgmrNotes = $pn
        $r.workAroundNotes = $(if ($r.workaround) { 'Use the old screen until the fix is released.' } else { $null })
        $r.hasTestPlan = [bool]($def.Order -ge 60); $r.testingScenarios = $(if ($def.Order -ge 60) { 3 + ($p.Misc % 9) } else { 0 })
        $r.testingObstacles = 0; $r.testingObstaclesOpen = 0
        $r.views = 3 + ($p.Hours * 7 % 40); $r.updates = 1 + ($p.Misc % 12)
        $r.enteredDateGMT = $p.EnteredUtc; $r.enteredBy = $(if ($p.Prog) { $p.Prog } else { 'Tomasz Kowalski' }); $r.lastUpdGMT = $p.LastUpdUtc; $r.lastUpdBy = (Actor $p $p.Status)
        [void]$reqs.Add($r)

        # ---- tblRequestDateTime ----
        if (-not $p.NoDt) {
            $d = Row
            $d.intSysId = $p.SysId
            $hv = $p.Hours
            $est = if ($hv -lt 8) { $null } elseif ($hv -lt 15) { [double]0 } else { [double]$hoursPool[$hv % 13] }
            $act = $null
            if ($est -ne $null) {
                if ($def.Order -eq 30) { $act = Quarter ($est * (0.25, 0.5, 0.75)[$p.Misc % 3]) }
                elseif ($def.Order -ge 40) { $act = Quarter ($est * (0.75, 1.0, 1.25, 1.5)[$p.Misc % 4]) }
                elseif ($def.Order -eq 20) { $act = $(if ($p.Misc % 2 -eq 0) { [double]0 } else { $null }) }
            }
            $d.estPgmrTime = $est; $d.actPgmrTime = $act
            $pgDue = $(if ($p.Target) { Prev-Weekday ($p.Target.AddDays(-3)) } else { $null })
            $d.estPgmrCompleteDate = $pgDue; $d.pgmrDueDate = $pgDue
            $pprEntry = $p.Chain | Where-Object { $_.Status -eq $script:ST.PPPR } | Select-Object -First 1
            $rtdEntry = $p.Chain | Where-Object { $_.Status -eq $script:ST.RTD } | Select-Object -First 1
            $d.pgmrCompleteDate = $(if ($pprEntry) { Local-Date $pprEntry.At } else { $null })
            $d.pgmrPeerReviewerEstTime = $(if ($def.Order -ge 30) { [double]$hrs2[$p.Misc % 6] } else { $null })
            $d.pgmrPeerReviewerActTime = $(if ($def.Order -ge 50) { [double]$hrs2[($p.Misc + 2) % 6] } else { $null })
            $d.pgmrPeerReviewerDueDate = $(if ($p.Target) { Prev-Weekday ($p.Target.AddDays(-1)) } else { $null })
            $d.pgmrPeerReviewerCompleteDate = $(if ($rtdEntry) { Local-Date $rtdEntry.At } else { $null })
            $d.leadOrigDate = $(if ($p.Lead -and $p.Target) { Prev-Weekday ($p.Target.AddDays(-5)) } else { $null })
            $d.leadCompleteDate = $(if ($p.Lead -and $rtdEntry) { Local-Date $rtdEntry.At } else { $null })
            $d.leadEstHrs = $(if ($p.Lead) { [double](1, 2, 0.5)[$p.Misc % 3] } else { $null }); $d.leadActHrs = $(if ($p.Lead -and $rtdEntry) { [double](1, 1.5, 0.5)[$p.Misc % 3] } else { $null })
            $d.test1EstTime = $(if ($def.Order -ge 60) { [double](1, 2, 4)[$p.Misc % 3] } else { $null }); $d.test1ActTime = $(if ($def.Order -ge 70) { [double](1, 2, 3)[$p.Misc % 3] } else { $null })
            $d.test1Complete = $(if ($p.DateInUat) { $p.DateInUat } else { $null })
            $d.uat1Complete = $(if ($isImp -and $p.DateInStage) { $p.DateInStage } else { $null }); $d.stg1Complete = $(if ($p.DateInStage -and $isImp) { $p.DateInStage.AddDays(1) } else { $null })
            [void]$dts.Add($d)
            $p.Dt = $d
        } else { $p.Dt = $null }

        # ---- tblRequestAssignments ----
        $addAsg = {
            param($name, $role, $due)
            $a = Row
            $a.intSysId = $p.SysId; $a.usrName = $name; $a.role = $role; $a.dueDate = $due
            $a.currentRole = [bool]($holder -and $role -eq $holder -and $name -eq $curName)
            [void]$asg.Add($a)
        }
        if (-not $p.NoAssign) {
            if ($p.Prog) { & $addAsg $p.Prog $script:RoleProg $(if ($p.Dt) { $p.Dt.pgmrDueDate } else { $null }) }
            if ($p.Peer) { & $addAsg $p.Peer $script:RolePeer $(if ($p.Dt) { $p.Dt.pgmrPeerReviewerDueDate } else { $null }) }
            if ($p.Lead) { & $addAsg $p.Lead $script:RoleLead $(if ($p.Dt) { $p.Dt.leadOrigDate } else { $null }) }
            foreach ($cn in $p.Contrib) { & $addAsg $cn $script:RoleContrib $null }
            if ($p.Tester) { & $addAsg $p.Tester $script:RoleTester $(if ($p.Target) { Prev-Weekday ($p.Target.AddDays(-2)) } else { $null }) }
        }
    }
    $T.tblRequests = $reqs; $T.tblRequestDateTime = $dts; $T.tblRequestAssignments = $asg
}

function Build-TimelineTables {
    $T = $script:T
    $ms = New-Object System.Collections.ArrayList
    $hist = New-Object System.Collections.ArrayList
    $obs = New-Object System.Collections.ArrayList
    $mrv = New-Object System.Collections.ArrayList
    $emoji = [char]::ConvertFromUtf32(0x1F680)
    $noteTypes = @('Comment', 'Review Finding', 'Test Result', 'Deployment Note')
    $histId = 0; $obsId = 0
    $msIds = @{}

    foreach ($p in $script:Plans) {
        $i = $p.I
        $withTimeline = ($i % 4 -eq 0) -or ($p.Status -eq $script:ST.PPPR) -or ($i -le 19)
        $p.HasMilestones = $withTimeline
        if ($withTimeline) {
            $seq = 0
            foreach ($c in $p.Chain) {
                $seq++
                $m = Row
                $m.intSysId = $p.SysId; $m.seq = $seq; $m.status = $c.Status; $m.environment = $c.Env; $m.enteredDateGMT = $c.At; $m.enteredBy = (Actor $p $c.Status)
                [void]$ms.Add($m)
            }
        }
        # history notes
        if ($withTimeline -or $i % 3 -eq 0) {
            $nNotes = 1 + ($p.Misc % 3)
            for ($k = 0; $k -lt $nNotes; $k++) {
                $histId++
                $h = Row
                $ch = $p.Chain[$k % $p.Chain.Count]
                $type = if ($k -eq 0) { 'Status Change' } else { $noteTypes[($p.Misc + $k) % 4] }
                $who = Actor $p $ch.Status
                $role = if ($who -eq $p.Prog) { $script:RoleProg } elseif ($who -eq $p.Peer) { $script:RolePeer } elseif ($who -eq $p.Lead) { $script:RoleLead } elseif ($who -eq $p.Tester) { $script:RoleTester } else { $script:RoleLead }
                $text = switch ($type) {
                    'Status Change'   { "Status changed to $($ch.Status) ($($ch.Env))." }
                    'Comment'         { "Mock comment $k on EWCR $($p.ReqId): please confirm the grid sort order." }
                    'Review Finding'  { "Mock review finding on EWCR $($p.ReqId): label spacing differs from the reference form." }
                    'Test Result'     { "Mock test result on EWCR $($p.ReqId): $($p.Misc % 7 + 2) scenarios passed, 0 failed." }
                    default           { "Mock deployment note on EWCR $($p.ReqId): scripts run in order." }
                }
                if ($i -eq 43 -and $k -eq 1) { $text = "Fixed by running x'; DROP TABLE tblRequests;-- (this text must stay inert)" ; $type = 'Comment' }
                if ($i -eq 44 -and $k -eq 1) { $text = "Rocket $emoji and CRLF`r`nsecond line with <b>markup</b>"; $type = 'Comment' }
                if ($i -eq 41 -and $k -eq 1) { $text = '<img src=x onerror=alert(1)> reviewer pasted HTML'; $type = 'Review Finding' }
                $h.intSysId = $p.SysId; $h.histId = $histId; $h.noteType = $type; $h.dateEnteredGMT = $ch.At.AddMinutes(10 * ($k + 1)); $h.enteredBy = $who; $h.role = $role; $h.note = $text
                [void]$hist.Add($h)
            }
        }
    }
    # obstacles: 12 rows on in-test / in-progress requests
    $cands = @($script:Plans | Where-Object { $_.Status -in @($script:ST.PIP, $script:ST.PT, $script:ST.UAT) -and $_.Prog } | Select-Object -First 40)
    $k = 0
    foreach ($p in $cands) {
        $k++
        if ($k % 3 -ne 0) { continue }
        if ($obs.Count -ge 12) { break }
        $obsId++
        $open = ($obsId % 3 -ne 0)
        $o = Row
        $o.intSysId = $p.SysId; $o.obstacleId = $obsId; $o.obstacleDesc = "Mock obstacle $obsId on EWCR $($p.ReqId): waiting for test data."
        $o.status = $(if ($open) { 'Open' } else { 'Resolved' }); $o.enteredDateGMT = $script:AnchorUtc.AddDays(-(2 + $obsId)); $o.enteredBy = $p.Prog
        [void]$obs.Add($o)
        $rq = $T.tblRequests | Where-Object { $_.intSysId -eq $p.SysId }
        $rq.testingObstacles = [int]$rq.testingObstacles + 1
        if ($open) { $rq.testingObstaclesOpen = [int]$rq.testingObstaclesOpen + 1 }
    }
    # recently viewed
    $me = $script:PersonByName[$script:CurrentUserName].UsrId
    $viewIds = @(1, 2, 4, 5, 12, 20, 21, 25, 3, 8, 30, 33, 41, 55, 60)
    $hoursAgo = @(1, 3, 5, 20, 26, 30, 49, 52, 73, 96, 120, 145, 170, 200, 230)
    for ($k = 0; $k -lt $viewIds.Count; $k++) {
        $m = Row; $m.usrId = $me; $m.intSysId = 700000 + $viewIds[$k]; $m.lastViewedGMT = $script:AnchorUtc.AddHours(-$hoursAgo[$k]); [void]$mrv.Add($m)
    }
    $pairs = @(
        @{ Name = $script:NameJose; Ids = @(2, 11, 12, 47, 43) },
        @{ Name = $script:NameSean; Ids = @(3, 6, 41, 53, 14) }
    )
    foreach ($pair in $pairs) {
        $uid = $script:PersonByName[$pair.Name].UsrId; $kk = 0
        foreach ($id in $pair.Ids) { $kk++; $m = Row; $m.usrId = $uid; $m.intSysId = 700000 + $id; $m.lastViewedGMT = $script:AnchorUtc.AddHours(-(2 + 11 * $kk)); [void]$mrv.Add($m) }
    }
    $T.tblRequestMilestones = $ms; $T.tblHistory = $hist; $T.tblObstacles = $obs; $T.tblUserMRV = $mrv

    # status + release tables
    $st = New-Object System.Collections.ArrayList
    foreach ($sys in $script:Systems) {
        $order = 0
        foreach ($s in $script:StatusDefs) {
            if ($sys -eq 'Other' -and $s.Name -in @($script:ST.PCE, $script:ST.PT, $script:ST.UAT)) { continue }
            $order++
            $r = Row; $r.system = $sys; $r.status = $s.Name; $r.orderBy = $(if ($sys -eq 'Other') { $order } else { $s.Order }); [void]$st.Add($r)
        }
    }
    $T.tblStatus = $st
    $rl = New-Object System.Collections.ArrayList
    foreach ($x in $script:Releases) { $r = Row; $r.releaseDesc = $x.Desc; $r.releaseDate = D $x.Rel; $r.codeFreezeDate = D $x.Freeze; [void]$rl.Add($r) }
    $T.tblReleases = $rl
}
