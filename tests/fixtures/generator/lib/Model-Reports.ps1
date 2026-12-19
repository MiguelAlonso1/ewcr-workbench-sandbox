# tblReportFields (catalog) and tblReportDefs (saved reports) + golden results of every saved report.

function Build-ReportTables {
    $T = $script:T
    $fields = New-Object System.Collections.ArrayList
    foreach ($f in $script:Catalog) {
        $r = Row
        $r.fldName = $f.Fld; $r.fldType = $f.Type; $r.displayFldName = $f.Disp; $r.sqlFldName = $f.Sql
        $r['default'] = [bool]$f.Def; $r.memoFld = [bool]$f.Memo; $r.rptGrp = $f.Grp; $r.fldChk = $null
        [void]$fields.Add($r)
    }
    $T.tblReportFields = $fields

    $dev = $script:PersonByName[$script:CurrentUserName].UsrId
    $jose = $script:PersonByName[$script:NameJose].UsrId
    $sean = $script:PersonByName[$script:NameSean].UsrId
    $anne = $script:PersonByName[$script:NameAnne].UsrId

    $colsM = @(, @('REQID', 70)) + @(@('SYSTEM', 80), @('STATUS', 170), @('ASSIGNEDTO', 120), @('TGTDATE', 90), @('PRIORITY', 70), @('SIMPLEDESC', 320))
    $colsM2 = @(@('REQID', 60), @('STATUS', 150), @('TGTDATE', 90), @('PROGRAMMER', 120), @('SIMPLEDESC', 300))
    $colsA = @(@('REQID', 70), @('SYSTEM', 80), @('REQSTATE', 60), @('STATUS', 170), @('PROGRAMMER', 120), @('PGMRPEER', 120), @('TGTDATE', 90), @('DATEIMPL', 90), @('SIMPLEDESC', 300))
    $cols21 = @(@('REQID', 60), @('SYSTEM', 80), @('REQSTATE', 60), @('STATUS', 170), @('ENVIRONMENT', 90), @('PRIORITY', 70), @('SIMPLEDESC', 300), @('ASSIGNEDTO', 120), @('PROGRAMMER', 120),
                @('PGMRPEER', 120), @('LEAD', 100), @('TGTDATE', 90), @('RELEASEDESC', 80), @('ESTPGMRHRS', 70), @('ACTPGMRHRS', 70), @('PGMRDUE', 90), @('PEERDUE', 90), @('PASTDUE', 60),
                @('DAYSTOTGT', 60), @('AFFMED', 60), @('TYPEOFCHANGE', 100))

    $defs = @(
        @{ Id = 9001; Type = 'M'; Usr = $dev;  Org = $null; Desc = 'My Current Work layout'; Def = (New-RptDef -Columns $colsM) },
        @{ Id = 9002; Type = 'A'; Usr = $dev;  Org = $null; Desc = 'Work I''m Associated With layout'; Def = (New-RptDef -Columns $colsA -Sort @(, @('REQID', 'Descending'))) },
        @{ Id = 9003; Type = 'M'; Usr = $jose; Org = $null; Desc = 'My Current Work layout'; Def = (New-RptDef -Columns $colsM2 -Sort @(, @('TGTDATE', 'Ascending'))) },
        @{ Id = 9004; Type = 'A'; Usr = $jose; Org = $null; Desc = 'Work I''m Associated With layout'; Def = (New-RptDef -Columns $colsA) },
        @{ Id = 9005; Type = 'M'; Usr = $sean; Org = $null; Desc = 'My Current Work layout'; Def = (New-RptDef -Columns $colsM2) },
        @{ Id = 9006; Type = 'A'; Usr = $sean; Org = $null; Desc = 'Work I''m Associated With layout'; Def = (New-RptDef -Columns $colsA -Sort @(, @('STATUS', 'Ascending'))) },
        @{ Id = 9007; Type = 'U'; Usr = $dev;  Org = $null; Desc = 'Mock Web Target Date'
           Def = (New-RptDef -Criteria @(@('SYSTEM', 'ERNIE Web'), @('REQSTATE', 'Open'), @('TGTDATESTART', '12/08/2026')) -Columns $cols21 -Sort @(, @('PROGRAMMER', 'Ascending'))) },
        @{ Id = 9008; Type = 'U'; Usr = $dev;  Org = $null; Desc = 'Overdue Open Items'
           Def = (New-RptDef -Criteria @(@('REQSTATE', 'Open'), @('TGTDATEEND', '12/17/2026')) -Columns @(@('REQID', 60), @('SYSTEM', 80), @('STATUS', 170), @('PROGRAMMER', 120), @('PGMRPEER', 120), @('TGTDATE', 90), @('PASTDUE', 60), @('DAYSTOTGT', 60), @('SIMPLEDESC', 300)) -Sort @(@('TGTDATE', 'Ascending'), @('PROGRAMMER', 'Ascending'))) },
        @{ Id = 9009; Type = 'U'; Usr = $dev;  Org = $null; Desc = 'Recently Implemented'
           Def = (New-RptDef -Criteria @(@('REQSTATE', 'Closed'), @('DATEIMPLSTART', '12/01/2026'), @('DATEIMPLEND', '12/18/2026')) -Columns @(@('REQID', 60), @('SYSTEM', 80), @('STATUS', 170), @('DATEIMPL', 90), @('RELEASEDESC', 80), @('PROGRAMMER', 120), @('SIMPLEDESC', 300)) -Sort @(, @('DATEIMPL', 'Descending'))) },
        @{ Id = 9010; Type = 'U'; Usr = $dev;  Org = $null; Desc = 'Open Programming Work High Priority'
           Def = (New-RptDef -Criteria @(@('SYSTEM', 'ERNIE Web'), @('REQSTATE', 'Open'), @('ENVIRONMENT', 'Programming'), @('PRIORITY', 'High')) -Columns @(@('REQID', 60), @('STATUS', 170), @('PRIORITY', 70), @('PROGRAMMER', 120), @('PGMRPEER', 120), @('TGTDATE', 90), @('HRSVAR', 70), @('SIMPLEDESC', 300)) -Sort @(@('STATUS', 'Ascending'), @('TGTDATE', 'Descending'))) },
        @{ Id = 9011; Type = 'U'; Usr = $dev;  Org = $null; Desc = 'Uses A Rejected Field Column'
           Def = (New-RptDef -Criteria @(@('SYSTEM', 'ERNIE V4'), @('REQSTATE', 'Open')) -Columns @(@('REQID', 60), @('SYSTEM', 80), @('BADCHAIN', 100), @('STATUS', 170))) },
        @{ Id = 9012; Type = 'U'; Usr = $dev;  Org = $null; Desc = 'Filters On A Rejected Field'
           Def = (New-RptDef -Criteria @(@('BADXP', 'x')) -Columns @(@('REQID', 60), @('STATUS', 170))) },
        @{ Id = 9013; Type = 'U'; Usr = $jose; Org = $null; Desc = 'Legacy Layout With Removed Field'
           Def = (New-RptDef -Criteria @(@('REQSTATE', 'Open'), @('PROGRAMMER', $script:NameJose)) -Columns @(@('REQID', 60), @('OLDFIELD', 90), @('STATUS', 170), @('TGTDATE', 90)) -Sort @(, @('TGTDATE', 'Ascending'))) },
        @{ Id = 9014; Type = 'U'; Usr = $sean; Org = $null; Desc = 'Report With A Future Segment'
           Def = (New-RptDef -Criteria @(@('SYSTEM', 'ERNIE Web'), @('REQSTATE', 'Open'), @('PROGRAMMER', $script:NameSean)) -Columns @(@('REQID', 60), @('STATUS', 170), @('TGTDATE', 90), @('SIMPLEDESC', 300)) -Sort @(, @('REQID', 'Ascending')) -Extra @('XX|FOO|bar|0')) },
        @{ Id = 9015; Type = 'U'; Usr = $anne; Org = $null; Desc = 'Empty Draft'; Def = '' },
        @{ Id = 9016; Type = 'O'; Usr = $anne; Org = 'Alpha Team'; Desc = 'Alpha V4 Work By Developer'
           Def = (New-RptDef -Criteria @(@('SYSTEM', 'ERNIE V4'), @('REQSTATE', 'Open')) -Columns @(@('REQID', 60), @('STATUS', 170), @('PROGRAMMER', 120), @('PGMRPEER', 120), @('LEAD', 100), @('TGTDATE', 90), @('ESTPGMRHRS', 70), @('ACTPGMRHRS', 70), @('PRIORITY', 70), @('RELEASEDESC', 80), @('AFFMED', 60), @('SIMPLEDESC', 300)) -Sort @(@('PROGRAMMER', 'Ascending'), @('TGTDATE', 'Ascending'))) },
        @{ Id = 9017; Type = 'O'; Usr = $anne; Org = 'Bravo Team'; Desc = 'Bravo Peer Review Queue'
           Def = (New-RptDef -Criteria @(, @('STATUS', 'Pending Programming Peer Review')) -Columns @(@('REQID', 60), @('SYSTEM', 80), @('PROGRAMMER', 120), @('PGMRPEER', 120), @('TGTDATE', 90), @('PEERDUE', 90), @('SIMPLEDESC', 300)) -Sort @(@('PGMRPEER', 'Ascending'), @('TGTDATE', 'Ascending'))) },
        @{ Id = 9018; Type = 'O'; Usr = $anne; Org = 'Charlie Team'; Desc = 'Charlie Proposal Window'
           Def = (New-RptDef -Criteria @(@('SYSTEM', 'ERNIE Proposal'), @('TGTDATESTART', '12/18/2026'), @('TGTDATEEND', '02/28/2027')) -Columns @(@('REQID', 60), @('STATUS', 170), @('TGTDATE', 90), @('RELDATE', 90), @('PGMRDUE', 90), @('SIMPLEDESC', 300)) -Sort @(, @('TGTDATE', 'Ascending'))) }
    )
    $rows = New-Object System.Collections.ArrayList
    $k = 0
    foreach ($d in $defs) {
        $k++
        $r = Row
        $r.rptId = $d.Id; $r.rptType = $d.Type; $r.usrId = $d.Usr; $r.org = $d.Org; $r.rptDesc = $d.Desc
        $r.lastRunGMT = $script:AnchorUtc.AddHours(-(3 + 17 * $k)); $r.views = 2 + (7 * $k % 31); $r.rptDef = $d.Def
        [void]$rows.Add($r)
    }
    $T.tblReportDefs = $rows
}

function Format-RptWords($Parsed) {
    # plain-words rendering of a definition (informative: the app's own wording may differ, but each fragment must appear)
    $crit = @(); $sort = @()
    foreach ($c in $Parsed.Criteria) {
        $name = $c.Field; $f = $script:CatalogByFld[$name]
        if ($f) { $crit += ('{0} = {1}' -f $f.Disp, $c.Value); continue }
        if ($name -match '^(.+)(START|END)$' -and $script:CatalogByFld[$Matches[1]]) {
            $b = $script:CatalogByFld[$Matches[1]]
            $crit += $(if ($Matches[2] -eq 'START') { '{0} from {1}' -f $b.Disp, $c.Value } else { '{0} to {1}' -f $b.Disp, $c.Value })
        }
        else { $crit += ('{0} = {1}' -f $name, $c.Value) }
    }
    foreach ($s in @($Parsed.Sort | Sort-Object { $_.N })) {
        $f = $script:CatalogByFld[$s.Field]; $disp = if ($f) { $f.Disp } else { $s.Field }
        $sort += ('{0} ({1})' -f $disp, $s.Direction.ToLowerInvariant())
    }
    return @{ criteria = $crit; sort = $sort }
}

function Build-SavedReportGolden {
    $out = @()
    $byUsrId = @{}; foreach ($p in $script:People) { if ($p.InAcrs) { $byUsrId[[int]$p.UsrId] = $p } }
    foreach ($row in $script:T.tblReportDefs) {
        $parsed = Parse-RptDef $row.rptDef
        $parsed.RptType = $row.rptType
        $owner = $byUsrId[[int]$row.usrId]
        $res = Run-Report $parsed $owner
        $words = Format-RptWords $parsed
        $entry = [ordered]@{
            rptId = [int]$row.rptId; rptType = $row.rptType; owner = $(if ($owner) { $owner.Display } else { $null }); org = $row.org; rptDesc = $row.rptDesc
            rptDef = $row.rptDef
            parsed = [ordered]@{
                criteria = @($parsed.Criteria | ForEach-Object { [ordered]@{ field = $_.Field; value = $_.Value; n = $_.N } })
                columns = @($parsed.Columns | Sort-Object { $_.Pos }, { $_.Order } | ForEach-Object { [ordered]@{ field = $_.Field; position = $_.Pos; width = $_.Width } })
                sort = @($parsed.Sort | Sort-Object { $_.N } | ForEach-Object { [ordered]@{ field = $_.Field; direction = $_.Direction; n = $_.N } })
                unknownSegments = @($parsed.Unknown | ForEach-Object { [ordered]@{ segment = $_.segment; reason = $_.reason } })
            }
            wordsCriteria = @($words.criteria); wordsSort = @($words.sort)
            status = $res.status
            runnable = ($res.status -eq 'Ok')
            columns = @($res.columns)
            unsupportedParts = @($res.unsupported)
            clockDependentColumns = @($res.columns | Where-Object { $_.volatile } | ForEach-Object { $_.field })
            rowCount = $res.rowCount
            rows = @($res.rows)
        }
        if ($res.Contains('firstRows')) { $entry.firstRows = @($res.firstRows) }
        $out += $entry
    }
    return $out
}
