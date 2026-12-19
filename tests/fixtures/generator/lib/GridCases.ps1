# Golden subsets for the MudDataGrid browser tests (filters per column type, quick search, grouping, multi-sort, row cap), all on saved report 9007.

function Build-GridCases {
    $parsed = Parse-RptDef (($script:T.tblReportDefs | Where-Object { $_.rptId -eq 9007 }).rptDef)
    $parsed.RptType = 'U'
    $dev = $script:PersonByName[$script:CurrentUserName]
    $res = Run-Report $parsed $dev -KeepCells
    $ids = @($res.rows)
    $cells = $res.allCells
    $cellOf = { param($id, $f) $cells[[string]$id][$f] }
    $cols = @($res.columns | ForEach-Object { $_.field })

    $textContains = {
        param($field, $term)
        @($ids | Where-Object { $v = & $cellOf $_ $field; $v -ne $null -and ([string]$v).IndexOf($term, [StringComparison]::OrdinalIgnoreCase) -ge 0 })
    }
    $cases = @()
    $cases += [ordered]@{ id = 'G01'; kind = 'text-contains'; column = 'STATUS'; display = 'Status'; term = 'peer'; expectedReqIds = (& $textContains 'STATUS' 'peer'); note = 'case-insensitive contains' }
    $cases += [ordered]@{ id = 'G02'; kind = 'text-contains'; column = 'SIMPLEDESC'; display = 'Description'; term = 'frmMockForm01'; expectedReqIds = (& $textContains 'SIMPLEDESC' 'frmMockForm01'); note = 'matches 010-019' }
    $dr = @($ids | Where-Object { $v = & $cellOf $_ 'TGTDATE'; $v -ne $null -and $v -ge '2026-12-21' -and $v -le '2026-12-25' })
    $cases += [ordered]@{ id = 'G03'; kind = 'date-range'; column = 'TGTDATE'; display = 'Target Date'; from = '2026-12-21'; to = '2026-12-25'; expectedReqIds = $dr; note = 'inclusive on both ends; NULL dates never match' }
    $nr = @($ids | Where-Object { $v = & $cellOf $_ 'ESTPGMRHRS'; $v -ne $null -and $v -ge 4 -and $v -le 16 })
    $cases += [ordered]@{ id = 'G04'; kind = 'number-range'; column = 'ESTPGMRHRS'; display = 'Est Pgmr Hrs'; min = 4; max = 16; expectedReqIds = $nr; note = 'inclusive; NULL never matches (0 is a real value and does not match 4..16)' }
    $yn = @($ids | Where-Object { (& $cellOf $_ 'AFFMED') -eq $true })
    $cases += [ordered]@{ id = 'G05'; kind = 'yes-no'; column = 'AFFMED'; display = 'Affects Medical'; value = $true; expectedReqIds = $yn; note = 'yes' }
    $yn2 = @($ids | Where-Object { (& $cellOf $_ 'AFFMED') -eq $false })
    $cases += [ordered]@{ id = 'G06'; kind = 'yes-no'; column = 'AFFMED'; display = 'Affects Medical'; value = $false; expectedReqIds = $yn2; note = 'no' }
    $txtCols = @($res.columns | Where-Object { $_.type -in @('S', 'T') } | ForEach-Object { $_.field })
    $qs = @($ids | Where-Object { $id = $_; @($txtCols | Where-Object { $v = & $cellOf $id $_; $v -ne $null -and ([string]$v).IndexOf('review', [StringComparison]::OrdinalIgnoreCase) -ge 0 }).Count -gt 0 })
    $cases += [ordered]@{ id = 'G07'; kind = 'quick-search'; term = 'review'; searchedColumns = $txtCols; expectedReqIds = $qs; note = 'any visible TEXT column (types S and T) contains the term, case-insensitive' }
    $both = @($ids | Where-Object { $id = $_; $s = & $cellOf $id 'STATUS'; $s -ne $null -and $s.IndexOf('Progress', [StringComparison]::OrdinalIgnoreCase) -ge 0 -and (& $cellOf $id 'AFFMED') -eq $true })
    $cases += [ordered]@{ id = 'G08'; kind = 'combined'; filters = @('STATUS contains "Progress"', 'AFFMED = yes'); expectedReqIds = $both; note = 'filters are ANDed' }

    # group by developer
    $groups = [ordered]@{}
    foreach ($id in $ids) { $k = & $cellOf $id 'PROGRAMMER'; if ($null -eq $k) { $k = '(blank)' }; if (-not $groups.Contains($k)) { $groups[$k] = @() }; $groups[$k] += $id }
    $gList = @(); foreach ($k in (Name-Sort @($groups.Keys))) { $gList += [ordered]@{ group = $k; count = @($groups[$k]).Count; reqIds = @($groups[$k]) } }
    $cases += [ordered]@{ id = 'G09'; kind = 'group-by'; column = 'PROGRAMMER'; display = 'Programmer'; groups = $gList; groupCount = $gList.Count; note = 'groups ordered by name; rows inside a group keep the report order; empty value = group "(blank)"' }

    # multi sort PRIORITY asc, TGTDATE desc
    $rank = @{ 'Critical' = 0; 'High' = 1; 'Low' = 2; 'Medium' = 3 }   # text sort: Critical, High, Low, Medium
    $sorted = @($ids | Sort-Object @{ Expression = { $p = & $cellOf $_ 'PRIORITY'; if ($p -eq $null) { -1 } else { $rank[$p] } } }, @{ Expression = { $t = & $cellOf $_ 'TGTDATE'; if ($t -eq $null) { '' } else { $t } }; Descending = $true }, @{ Expression = { [int]$_ } })
    $cases += [ordered]@{ id = 'G10'; kind = 'multi-sort'; sort = @('PRIORITY ascending (text order: Critical, High, Low, Medium)', 'TGTDATE descending'); expectedReqIds = $sorted; note = 'ties finish on Req # ascending' }

    # totals row
    $est = [double]0; $act = [double]0
    foreach ($id in $ids) { $e = & $cellOf $id 'ESTPGMRHRS'; if ($e -ne $null) { $est += $e }; $a = & $cellOf $id 'ACTPGMRHRS'; if ($a -ne $null) { $act += $a } }
    $cases += [ordered]@{ id = 'G11'; kind = 'totals'; totals = [ordered]@{ ESTPGMRHRS = $est; ACTPGMRHRS = $act }; note = 'sum of numeric columns over all rows of the report (NULL counts as 0)' }

    $cap = 25
    return [ordered]@{
        description = "Grid cases on saved report 9007 'Mock Web Target Date' ($($ids.Count) rows, columns $($cols -join ', ')). Every case lists the expected Req # values (as a set, except multi-sort and group-by where the order matters). Use them for the MudDataGrid filter, search, grouping and sort tests."
        report = 9007; reportRowCount = $ids.Count; reportColumns = $cols
        rowCap = [ordered]@{ cap = $cap; expectedRowsShown = @($ids | Select-Object -First $cap); expectedTruncated = ($ids.Count -gt $cap); expectedMessage = 'a visible "result truncated" notice that states the cap' }
        cases = $cases
    }
}
