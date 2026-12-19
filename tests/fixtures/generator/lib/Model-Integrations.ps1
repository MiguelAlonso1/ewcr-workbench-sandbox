# status-pages mock (data.json + config.json in the real format) and recorded GitHub REST responses.

function Acrs-Chip([int]$ReqId) {
    $r = $script:IdxReqById[$ReqId]
    if (-not $r) { return $null }
    $me = $script:CurrentUserName
    $mine = @($script:T.tblRequestAssignments | Where-Object { $_.intSysId -eq $r.intSysId -and $_.usrName -eq $me })
    $a = $mine | Sort-Object { -[int][bool]$_.currentRole } | Select-Object -First 1
    return [ordered]@{
        status = $r.status; environment = $r.environment; role = $(if ($a) { $a.role } else { $null }); current = $(if ($a) { [bool]$a.currentRole } else { $false })
        assignedTo = $r.assignedTo; targetDate = $(IsoDate $r.targetDate); lastUpd = $(IsoDate $r.lastUpdGMT); syncedAt = '2026-12-18T12:32:00Z'
    }
}

function Tracker-Spec([int]$Ewcr, [string]$Kind, [string]$Status, [string]$Due, [string]$Upd, [string]$Closed = '', [string]$Done = '', [string]$Next = '', [string]$Wait = '', [string[]]$LinkLabels = @(), [string]$RetBy = '', [int]$Round = 0, [string]$App = '') {
    return @{ Ewcr = $Ewcr; Kind = $Kind; Status = $Status; Due = $Due; Upd = $Upd; Closed = $Closed; Done = $Done; Next = $Next; Wait = $Wait; Links = $LinkLabels; RetBy = $RetBy; Round = $Round; App = $App }
}

function Build-Tracker {
    $J = $script:NameJose; $S = $script:NameSean
    $specs = @(
        (Tracker-Spec 90001 'Phase III' 'in-progress' '2026-12-23' '2026-12-17' -Done 'Grid conversion and parity scan finished' -Next 'Hand check, then move ACRS to peer review' -LinkLabels 'Grid conversion', 'Parity scan', 'P3 chain log')
        (Tracker-Spec 90002 'Peer review' 'in-progress' '2026-12-22' '2026-12-17' -Done 'Static review finished' -Next 'Robot run and verdict' -LinkLabels 'Robot report')
        (Tracker-Spec 90003 'Phase III' 'done' '' '2026-12-09' -Closed '2026-12-09' -Done 'Committed to master' -LinkLabels 'Ticket comment')
        (Tracker-Spec 90004 'Phase III' 'in-progress' '2026-12-21' '2026-12-12' -Done 'Pending changes wired' -Next 'Fix two grid findings' -LinkLabels 'Hand check', 'V4 vs Web')
        (Tracker-Spec 90005 'Phase III' 'next' '2026-12-22' '2026-12-17' -Next 'Merge the branch into master after the review')
        (Tracker-Spec 90006 'Rework' 'done' '' '2026-12-17' -Closed '2026-12-17' -Done 'Both reviewer findings fixed' -LinkLabels 'Ticket comment' -RetBy $J -Round 1)
        (Tracker-Spec 90008 'Phase III' 'waiting' '2026-12-24' '2026-12-16' -Next 'Ask UAT for a date' -Wait 'UAT sign-off')
        (Tracker-Spec 90009 'Phase III' 'next' '2026-12-18' '2026-12-17' -Next 'Run the review chain' -LinkLabels 'Mock report')
        (Tracker-Spec 90010 'Peer review' 'next' '2026-12-21' '2026-12-16' -Next 'Read the commit and the report')
        (Tracker-Spec 90012 'Peer review' 'in-progress' '2026-12-22' '2026-12-17' -Done 'Review branch pushed' -Next 'Answer the reviewer comments' -LinkLabels 'Mock report', 'Ticket comment')
        (Tracker-Spec 90014 'Phase III' 'in-progress' '2026-12-22' '2026-12-17' -Done 'Chain steps 1 to 4 done' -Next 'Steps 5 to 7' -LinkLabels 'P3 chain log')
        (Tracker-Spec 90019 'Phase III' 'done' '' '2026-12-18' -Closed '2026-12-18' -Done 'Verified and committed' -LinkLabels 'Hand check', 'Ticket comment')
        (Tracker-Spec 90020 'Rework' 'planned' '2026-12-21' '2026-12-17' -Next 'Fix the findings from round 2' -RetBy 'Priya Raman' -Round 2)
        (Tracker-Spec 90021 'Phase III' 'planned' '2026-12-11' '2026-11-20' -Next 'Start the chain' -LinkLabels 'Parity scan')
        (Tracker-Spec 90022 'Follow-up' 'planned' '2026-12-24' '2026-12-15' -Next 'Answer the contributor question' -App 'MockV4')
        (Tracker-Spec 90023 'Follow-up' 'blocked' '2026-12-30' '2026-12-16' -Next 'Continue once test data arrives' -Wait 'Test data from QA')
        (Tracker-Spec 90024 'Peer review' 'waiting' '2027-01-08' '2026-12-16' -Next 'Re-check after the programmer answers' -Wait 'Programmer to answer the findings')
        (Tracker-Spec 90025 'Phase III' 'done' '' '2026-12-02' -Closed '2026-12-02' -Done 'Committed to master' -LinkLabels 'Ticket comment')
        (Tracker-Spec 90161 'Phase III' 'planned' '' '2026-12-17' -Next 'Request is not in ACRS yet' -App 'MockWeb')
    )
    $appOf = @{ 'ERNIE Web' = 'MockWeb'; 'ERNIE V4' = 'MockV4'; 'ERNIE Proposal' = 'MockProposal'; 'Other' = 'All' }
    $items = @(); $k = 0
    foreach ($s in $specs) {
        $k++
        $req = $script:IdxReqById[$s.Ewcr]
        $app = if ($s.App) { $s.App } elseif ($req) { $appOf[$req.system] } else { 'MockWeb' }
        $title = if ($req) { $req.simpleDesc } else { 'Run Phase III review process prompt on frmMockForm161' }
        $title = $title -replace '<script>.*</script>', ''
        $links = @()
        foreach ($lbl in $s.Links) {
            $path = switch ($lbl) {
                'Grid conversion' { "file:///C:/mock/worktrees/$($s.Ewcr)/docs/review/MockForm$('{0:000}' -f ($s.Ewcr - 90000))/grid-conversion.md" }
                'Parity scan'     { "file:///C:/mock/worktrees/$($s.Ewcr)/docs/review/MockForm$('{0:000}' -f ($s.Ewcr - 90000))/parity-scan.md" }
                'P3 chain log'    { "file:///C:/mock/worktrees/$($s.Ewcr)/docs/review/MockForm$('{0:000}' -f ($s.Ewcr - 90000))/Phase3/MockForm.P3-chain.yaml" }
                'V4 vs Web'       { "file:///C:/mock/peer-reviews/$($s.Ewcr)/visual-check/compare.html" }
                'Hand check'      { "file:///C:/mock/peer-reviews/$($s.Ewcr)/HAND-CHECK.md" }
                'Robot report'    { "file:///C:/mock/peer-reviews/$($s.Ewcr)/robot/report.md" }
                'Mock report'     { "file:///C:/mock/peer-reviews/$($s.Ewcr)/mock/report.md" }
                default           { "file:///C:/mock/peer-reviews/$($s.Ewcr)/ticket-comment.txt" }
            }
            $links += [ordered]@{ label = $lbl; href = $path }
        }
        $item = [ordered]@{
            app = $app; title = $title; kind = $s.Kind; status = $s.Status; waitingOn = $s.Wait; due = $s.Due
            ado = @(71000 + $k); refs = @("EWCR $($s.Ewcr)"); links = $links
            lastUpdate = $s.Upd; closed = $s.Closed; done = $s.Done; next = $s.Next; notes = ''
        }
        if ($s.RetBy) { $item.returnedBy = $s.RetBy; $item.returnRound = $s.Round }
        $chip = Acrs-Chip $s.Ewcr
        if ($chip) { $item.acrs = $chip }
        if ($s.Ewcr -eq 90021) { $item.acrs.syncedAt = '2026-11-20T12:32:00Z'; $item.notes = 'Stale on purpose: last update and ACRS sync are more than 14 days old.' }
        if ($s.Ewcr -eq 90161) { $item.notes = 'Not in ACRS on purpose (tracker-only item).' }
        $items += $item
    }
    # two cross-app items without an EWCR
    $items += [ordered]@{ app = 'All'; title = 'Weekly notes for the team meeting'; kind = 'Follow-up'; status = 'next'; waitingOn = ''; due = '2026-12-21'; ado = @(); refs = @(); links = @(); lastUpdate = '2026-12-17'; closed = ''; done = ''; next = 'Collect the items'; notes = '' }
    $items += [ordered]@{ app = 'All'; title = 'Upgrade the UI library in the mock apps'; kind = 'Upgrade'; status = 'in-progress'; waitingOn = ''; due = ''; ado = @(71900); refs = @(); links = @(); lastUpdate = '2026-12-16'; closed = ''; done = 'Web app upgraded on a branch'; next = 'V4 and Proposal'; notes = '' }
    $script:TrackerItems = $items
    $script:TrackerData = [ordered]@{ asOf = '2026-12-18'; items = $items }
    $script:TrackerConfig = [ordered]@{
        title = 'Mock team status'; todayTitle = 'Today'; org = 'Mock team - Test Developer'
        apps = @(
            [ordered]@{ key = 'MockWeb'; short = 'Web'; name = 'Mock Web app'; color = @('#1d4ed8', '#93c5fd') },
            [ordered]@{ key = 'MockV4'; short = 'V4'; name = 'Mock V4 app'; color = @('#115e59', '#5eead4') },
            [ordered]@{ key = 'MockProposal'; short = 'Proposal'; name = 'Mock Proposal app'; color = @('#7e22ce', '#d8b4fe') },
            [ordered]@{ key = 'All'; short = 'Cross-app'; name = 'Cross-app'; color = @('#475569', '#cbd5e1') }
        )
        workItemUrl = 'https://example.test/workitems/{id}'
        search = 'Mock status board used by the EWCR Workbench tests.'
    }
}

function Build-TrackerGolden {
    $today = '2026-12-18'; $nextDay = '2026-12-21'
    $items = $script:TrackerItems
    $open = @($items | Where-Object { $_.status -ne 'done' })
    $groups = [ordered]@{
        overdue         = @($items | Where-Object { $_.status -ne 'done' -and $_.due -and $_.due -lt $today })
        dueToday        = @($items | Where-Object { $_.status -ne 'done' -and $_.due -eq $today })
        dueNextWorkDay  = @($items | Where-Object { $_.status -ne 'done' -and $_.due -eq $nextDay })
        blocked         = @($items | Where-Object { $_.status -eq 'blocked' -and -not ($_.due -and $_.due -le $nextDay) })
        waiting         = @($items | Where-Object { $_.status -eq 'waiting' -and -not ($_.due -and $_.due -le $nextDay) })
        inProgress      = @($items | Where-Object { $_.status -eq 'in-progress' -and -not ($_.due -and $_.due -le $nextDay) })
        nextUp          = @($items | Where-Object { $_.status -eq 'next' -and -not ($_.due -and $_.due -le $nextDay) })
        doneToday       = @($items | Where-Object { $_.status -eq 'done' -and ($(if ($_.closed) { $_.closed } else { $_.lastUpdate })) -eq $today })
    }
    $ids = { param($l) @($l | ForEach-Object { if (@($_.refs).Count) { ($_.refs[0] -replace '^EWCR ', '') } else { $_.title } }) }
    $todayOut = [ordered]@{}
    foreach ($k in $groups.Keys) { $todayOut[$k] = [ordered]@{ count = @($groups[$k]).Count; items = (& $ids $groups[$k]) } }
    $byStatus = [ordered]@{}
    foreach ($s in 'blocked', 'waiting', 'next', 'in-progress', 'planned', 'done') { $byStatus[$s] = @($items | Where-Object { $_.status -eq $s }).Count }
    $byKind = [ordered]@{}
    foreach ($g in ($items | Group-Object { $_.kind } | Sort-Object Name)) { $byKind[$g.Name] = $g.Count }
    $byApp = [ordered]@{}
    foreach ($a in 'MockWeb', 'MockV4', 'MockProposal', 'All') { $byApp[$a] = @($items | Where-Object { $_.app -eq $a }).Count }
    return [ordered]@{
        description = 'Dashboard golden values computed with the status-pages rules (templates/page.html, Today view groups G[]) for today = 2026-12-18 (Friday) and next work day = 2026-12-21.'
        asOf = $today; today = $today; nextWorkDay = $nextDay
        today_groups = $todayOut
        allItems = [ordered]@{ total = @($items).Count; open = $open.Count; byStatus = $byStatus; byKind = $byKind; byApp = $byApp }
        staleItems = @($items | Where-Object { $_.lastUpdate -lt '2026-12-04' -and $_.status -ne 'done' } | ForEach-Object { $_.refs[0] })
    }
}

# ------------------------------------------------------------------ GitHub recorded responses ----------
function Merge-Dict {
    $o = [ordered]@{}
    foreach ($d in $args) { foreach ($k in $d.Keys) { $o[$k] = $d[$k] } }
    return $o
}

function Build-GitHub {
    $base = 'https://api.github.test'; $repo = 'mock-org/mock-ernie-web'
    $resetEpoch = [string]([datetimeoffset]::new([datetime]::SpecifyKind($script:AnchorUtc, 'Utc')).ToUnixTimeSeconds() + 2400)
    $sha = @{}
    foreach ($c in $script:GitExpected.commits) { $sha[$c.ref] = $c.sha }
    $user = { param($login, $id) [ordered]@{ login = $login; id = $id; type = 'User' } }
    $pr = {
        param($num, $ewcr, $form, $state, $login, $id, $headSha, $created, $updated, $merged, $title)
        [ordered]@{
            number = $num; state = $state; title = $title; draft = $false; user = (& $user $login $id)
            head = [ordered]@{ ref = "EWCR/$ewcr-$form-review"; sha = $headSha }; base = [ordered]@{ ref = 'master' }
            created_at = $created; updated_at = $updated; merged_at = $merged
            html_url = "https://github.test/$repo/pull/$num"; url = "$base/repos/$repo/pulls/$num"
        }
    }
    $pr41 = & $pr 41 90012 'MockForm' 'open' 'mock-dev-a' 1001 $sha['c-90012-a'] '2026-12-17T15:40:00Z' '2026-12-18T09:10:00Z' $null 'EWCR 90012 - Peer review notes for frmMockForm012'
    $pr40 = & $pr 40 90020 'MockForm' 'closed' 'mock-dev-b' 1002 ('b' * 40) '2026-12-10T14:00:00Z' '2026-12-12T16:30:00Z' '2026-12-12T16:30:00Z' 'EWCR 90020 - Peer review notes for frmMockForm020'
    $pr39 = & $pr 39 90021 'MockForm' 'closed' 'mock-dev-a' 1001 ('c' * 40) '2026-12-03T14:00:00Z' '2026-12-05T11:00:00Z' $null 'EWCR 90021 - Peer review notes (closed without merge)'
    $others = @()
    for ($n = 30; $n -ge 22; $n--) { $others += (& $pr $n (90100 + $n) 'MockForm' 'closed' 'mock-dev-c' 1003 ('d' * 40) '2026-11-20T10:00:00Z' '2026-11-22T10:00:00Z' '2026-11-22T10:00:00Z' "EWCR $(90100 + $n) - Peer review notes") }
    $review = { param($id, $login, $uid, $state, $when, $commit, $body) [ordered]@{ id = $id; user = (& $user $login $uid); state = $state; submitted_at = $when; commit_id = $commit; body = $body } }
    $ex = New-Object System.Collections.ArrayList
    $add = { param($name, $desc, $method, $path, $query, $reqHeaders, $status, $respHeaders, $body) [void]$ex.Add([ordered]@{
        name = $name; description = $desc
        request = [ordered]@{ method = $method; path = $path; query = $query; headers = $reqHeaders }
        response = [ordered]@{ status = $status; headers = $respHeaders; body = $body } }) }
    $rl = [ordered]@{ 'X-RateLimit-Limit' = '5000'; 'X-RateLimit-Remaining' = '4987'; 'X-RateLimit-Reset' = $resetEpoch; 'Content-Type' = 'application/json; charset=utf-8' }
    $auth = [ordered]@{ Authorization = 'Bearer mock-token'; Accept = 'application/vnd.github+json' }
    $noAuth = [ordered]@{ Accept = 'application/vnd.github+json' }

    & $add 'pulls-by-head-90012' 'Pull requests whose head branch is EWCR/90012-MockForm-review (exact head filter).' 'GET' "/repos/$repo/pulls" ([ordered]@{ state = 'all'; head = 'mock-org:EWCR/90012-MockForm-review' }) $auth 200 (Merge-Dict $rl ([ordered]@{ ETag = 'W/"etag-pulls-90012"' })) @($pr41)
    & $add 'pulls-by-head-90013-empty' 'Empty list: no pull request for EWCR 90013 (valid answer, not an error).' 'GET' "/repos/$repo/pulls" ([ordered]@{ state = 'all'; head = 'mock-org:EWCR/90013-MockForm-review' }) $auth 200 $rl @()
    & $add 'pulls-list-page1' 'First page of all pull requests (3 per page) with a Link header.' 'GET' "/repos/$repo/pulls" ([ordered]@{ state = 'all'; per_page = '3'; page = '1' }) $auth 200 (Merge-Dict $rl ([ordered]@{ Link = "<$base/repos/$repo/pulls?state=all&per_page=3&page=2>; rel=`"next`", <$base/repos/$repo/pulls?state=all&per_page=3&page=4>; rel=`"last`"" })) @($pr41, $pr40, $pr39)
    & $add 'pulls-list-page2' 'Second page (has next, prev, first, last).' 'GET' "/repos/$repo/pulls" ([ordered]@{ state = 'all'; per_page = '3'; page = '2' }) $auth 200 (Merge-Dict $rl ([ordered]@{ Link = "<$base/repos/$repo/pulls?state=all&per_page=3&page=3>; rel=`"next`", <$base/repos/$repo/pulls?state=all&per_page=3&page=1>; rel=`"prev`", <$base/repos/$repo/pulls?state=all&per_page=3&page=4>; rel=`"last`", <$base/repos/$repo/pulls?state=all&per_page=3&page=1>; rel=`"first`"" })) @($others[0], $others[1], $others[2])
    & $add 'pulls-list-page3' 'Third page.' 'GET' "/repos/$repo/pulls" ([ordered]@{ state = 'all'; per_page = '3'; page = '3' }) $auth 200 (Merge-Dict $rl ([ordered]@{ Link = "<$base/repos/$repo/pulls?state=all&per_page=3&page=4>; rel=`"next`", <$base/repos/$repo/pulls?state=all&per_page=3&page=2>; rel=`"prev`", <$base/repos/$repo/pulls?state=all&per_page=3&page=4>; rel=`"last`", <$base/repos/$repo/pulls?state=all&per_page=3&page=1>; rel=`"first`"" })) @($others[3], $others[4], $others[5])
    & $add 'pulls-list-page4-last' 'Last page: no next link.' 'GET' "/repos/$repo/pulls" ([ordered]@{ state = 'all'; per_page = '3'; page = '4' }) $auth 200 (Merge-Dict $rl ([ordered]@{ Link = "<$base/repos/$repo/pulls?state=all&per_page=3&page=3>; rel=`"prev`", <$base/repos/$repo/pulls?state=all&per_page=3&page=1>; rel=`"first`"" })) @($others[6], $others[7], $others[8])
    & $add 'pulls-not-modified' 'Conditional request with If-None-Match: 304 and no body (use the cached copy).' 'GET' "/repos/$repo/pulls" ([ordered]@{ state = 'all'; head = 'mock-org:EWCR/90012-MockForm-review' }) ([ordered]@{ Authorization = 'Bearer mock-token'; 'If-None-Match' = 'W/"etag-pulls-90012"' }) 304 (Merge-Dict $rl ([ordered]@{ ETag = 'W/"etag-pulls-90012"' })) $null
    $revChanges = @((& $review 5001 'mock-reviewer-a' 2001 'CHANGES_REQUESTED' '2026-12-17T17:05:00Z' $sha['c-90012-a'] 'Two grid labels differ from the reference form.'), (& $review 5002 'mock-reviewer-a' 2001 'COMMENTED' '2026-12-18T08:20:00Z' $sha['c-90012-a'] 'Waiting for the fix.'))
    & $add 'reviews-pr41-changes-requested' 'Reviews of PR 41: latest decisive review is CHANGES_REQUESTED.' 'GET' "/repos/$repo/pulls/41/reviews" ([ordered]@{}) $auth 200 $rl $revChanges
    & $add 'reviews-pr40-approved' 'Reviews of PR 40: APPROVED.' 'GET' "/repos/$repo/pulls/40/reviews" ([ordered]@{}) $auth 200 $rl @((& $review 5003 'mock-reviewer-b' 2002 'APPROVED' '2026-12-12T15:50:00Z' ('b' * 40) 'Looks good.'))
    & $add 'reviews-pr39-empty' 'No reviews at all.' 'GET' "/repos/$repo/pulls/39/reviews" ([ordered]@{}) $auth 200 $rl @()
    $checks = [ordered]@{ total_count = 2; check_runs = @(
        [ordered]@{ id = 7001; name = 'build'; status = 'completed'; conclusion = 'success'; completed_at = '2026-12-17T15:55:00Z'; html_url = "https://github.test/$repo/runs/7001" },
        [ordered]@{ id = 7002; name = 'unit-tests'; status = 'completed'; conclusion = 'failure'; completed_at = '2026-12-17T16:02:00Z'; html_url = "https://github.test/$repo/runs/7002" }) }
    & $add 'check-runs-failed' 'Check runs of the head commit of PR 41: one failure.' 'GET' "/repos/$repo/commits/$($sha['c-90012-a'])/check-runs" ([ordered]@{}) $auth 200 $rl $checks
    & $add 'check-runs-none' 'Repository without CI: zero check runs (do not show a checks section).' 'GET' "/repos/$repo/commits/$('b' * 40)/check-runs" ([ordered]@{}) $auth 200 $rl ([ordered]@{ total_count = 0; check_runs = @() })
    $rlHit = [ordered]@{ 'X-RateLimit-Limit' = '60'; 'X-RateLimit-Remaining' = '0'; 'X-RateLimit-Reset' = $resetEpoch; 'X-RateLimit-Resource' = 'core'; 'Content-Type' = 'application/json; charset=utf-8' }
    & $add 'rate-limit-403' 'Unauthenticated call from the shared egress IP: 403 with X-RateLimit-Remaining 0 (map to Unavailable/rate-limited, retry after Reset).' 'GET' "/repos/$repo/pulls" ([ordered]@{ state = 'all' }) $noAuth 403 $rlHit ([ordered]@{ message = 'API rate limit exceeded for 203.0.113.9. (But here''s the good news: Authenticated requests get a higher rate limit.)'; documentation_url = 'https://docs.github.test/rest/overview/resources-in-the-rest-api#rate-limiting' })
    & $add 'unauthorized-401' 'Bad or expired token: 401 (map to Unauthorized, never to NotFound).' 'GET' "/repos/$repo/pulls" ([ordered]@{ state = 'all' }) ([ordered]@{ Authorization = 'Bearer expired-token'; Accept = 'application/vnd.github+json' }) 401 ([ordered]@{ 'Content-Type' = 'application/json; charset=utf-8' }) ([ordered]@{ message = 'Bad credentials'; documentation_url = 'https://docs.github.test/rest' })
    & $add 'forbidden-sso-403' '403 without rate-limit headers because the organisation requires SSO authorisation of the token (map to Unauthorized).' 'GET' "/repos/$repo/pulls" ([ordered]@{ state = 'all' }) $auth 403 ([ordered]@{ 'X-GitHub-SSO' = 'required; url=https://github.test/orgs/mock-org/sso?authorization_request=mock'; 'X-RateLimit-Remaining' = '4900'; 'Content-Type' = 'application/json; charset=utf-8' }) ([ordered]@{ message = 'Resource protected by organization SAML enforcement. You must grant your Personal Access token access to this organization.'; documentation_url = 'https://docs.github.test/rest' })
    & $add 'not-found-404' 'Repository not visible to the token: GitHub answers 404 (treat as Unauthorized/Unknown, not as "no pull requests").' 'GET' "/repos/mock-org/mock-private-repo/pulls" ([ordered]@{ state = 'all' }) $auth 404 ([ordered]@{ 'Content-Type' = 'application/json; charset=utf-8' }) ([ordered]@{ message = 'Not Found'; documentation_url = 'https://docs.github.test/rest' })
    & $add 'server-error-502' 'Gateway error (map to Unavailable, retry with jitter).' 'GET' "/repos/$repo/pulls" ([ordered]@{ state = 'open' }) $auth 502 ([ordered]@{ 'Content-Type' = 'text/html' }) ([ordered]@{ message = 'Bad Gateway' })
    $script:GitHubExchanges = $ex
    $script:GitHubPrs = @{ 90012 = @(@{ number = 41; state = 'open'; approved = $false; changesRequested = $true; checksFailed = $true }) }
}
