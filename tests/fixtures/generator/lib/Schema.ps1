# Table schemas: the 4 verified ACRS tables come from contracts\acrs-schema.csv (INFORMATION_SCHEMA export), the ERNIE profile table from
# contracts\ernie-tbluser-columns.csv, the other ACRS tables are GUESSES built from the README (see contracts\assumptions.md).

function Col([string]$Name, [string]$Type, [bool]$Nullable = $true, [string]$Default = '', [string]$Source = 'guess') {
    return @{ Name = $Name; Type = $Type; Null = $Nullable; Default = $Default; Source = $Source }
}

function Convert-CsvType($row) {
    $t = $row.DATA_TYPE
    switch ($t) {
        'nvarchar' { if ($row.CHARACTER_MAXIMUM_LENGTH -eq '-1') { return 'nvarchar(max)' } else { return "nvarchar($($row.CHARACTER_MAXIMUM_LENGTH))" } }
        'varchar'  { if ($row.CHARACTER_MAXIMUM_LENGTH -eq '-1') { return 'varchar(max)' } else { return "varchar($($row.CHARACTER_MAXIMUM_LENGTH))" } }
        'datetime2' { return "datetime2($($row.DATETIME_PRECISION))" }
        default { return $t }
    }
}

function Load-Schema([string]$ContractsDir) {
    $s = [ordered]@{}
    $acrs = Import-Csv -LiteralPath (Join-Path $ContractsDir 'acrs-schema.csv')
    foreach ($g in ($acrs | Group-Object TABLE_NAME)) {
        $cols = @()
        foreach ($c in ($g.Group | Sort-Object { [int]$_.ORDINAL_POSITION })) {
            $cols += (Col $c.COLUMN_NAME (Convert-CsvType $c) ($c.IS_NULLABLE -eq 'YES') $c.COLUMN_DEFAULT 'verified')
        }
        $s[$g.Name] = @{ Db = 'EwcrMockAcrs'; Columns = $cols; Verified = $true }
    }
    # ---- guessed ACRS tables ----
    $s['tblStatus'] = @{ Db = 'EwcrMockAcrs'; Verified = $false; Pk = 'system, status'; Columns = @(
        (Col 'system' 'nvarchar(25)' $false), (Col 'status' 'nvarchar(50)' $false), (Col 'orderBy' 'int' $false '((0))')) }
    $s['tblRequestMilestones'] = @{ Db = 'EwcrMockAcrs'; Verified = $false; Pk = 'intSysId, seq'; Columns = @(
        (Col 'intSysId' 'int' $false), (Col 'seq' 'int' $false), (Col 'status' 'nvarchar(50)' $true), (Col 'environment' 'nvarchar(15)' $true),
        (Col 'enteredDateGMT' 'datetime2(0)' $true), (Col 'enteredBy' 'nvarchar(50)' $true)) }
    $s['tblHistory'] = @{ Db = 'EwcrMockAcrs'; Verified = $false; Pk = 'histId'; Columns = @(
        (Col 'intSysId' 'int' $false), (Col 'histId' 'int' $false), (Col 'noteType' 'nvarchar(25)' $true), (Col 'dateEnteredGMT' 'datetime2(0)' $true),
        (Col 'enteredBy' 'nvarchar(50)' $true), (Col 'role' 'nvarchar(50)' $true), (Col 'note' 'nvarchar(max)' $true)) }
    $s['tblObstacles'] = @{ Db = 'EwcrMockAcrs'; Verified = $false; Pk = 'obstacleId'; Columns = @(
        (Col 'intSysId' 'int' $false), (Col 'obstacleId' 'int' $false), (Col 'obstacleDesc' 'nvarchar(max)' $true), (Col 'status' 'nvarchar(15)' $true),
        (Col 'enteredDateGMT' 'datetime2(0)' $true), (Col 'enteredBy' 'nvarchar(50)' $true)) }
    $s['tblUserMRV'] = @{ Db = 'EwcrMockAcrs'; Verified = $false; Pk = 'usrId, intSysId'; Columns = @(
        (Col 'usrId' 'int' $false), (Col 'intSysId' 'int' $false), (Col 'lastViewedGMT' 'datetime2(0)' $true)) }
    $s['tblReleases'] = @{ Db = 'EwcrMockAcrs'; Verified = $false; Pk = 'releaseDesc'; Columns = @(
        (Col 'releaseDesc' 'nvarchar(50)' $false), (Col 'releaseDate' 'datetime2(0)' $true), (Col 'codeFreezeDate' 'datetime2(0)' $true)) }
    $s['tblReportFields'] = @{ Db = 'EwcrMockAcrs'; Verified = $false; Pk = 'fldName'; Columns = @(
        (Col 'fldName' 'nvarchar(50)' $false), (Col 'fldType' 'nvarchar(1)' $false), (Col 'displayFldName' 'nvarchar(50)' $true), (Col 'sqlFldName' 'nvarchar(max)' $true),
        (Col 'default' 'bit' $true '((0))'), (Col 'memoFld' 'bit' $true '((0))'), (Col 'rptGrp' 'nvarchar(1)' $true), (Col 'fldChk' 'nvarchar(50)' $true)) }
    $s['tblReportDefs'] = @{ Db = 'EwcrMockAcrs'; Verified = $false; Pk = 'rptId'; Columns = @(
        (Col 'rptId' 'int' $false), (Col 'rptType' 'nvarchar(1)' $false), (Col 'usrId' 'int' $true), (Col 'org' 'nvarchar(50)' $true), (Col 'rptDesc' 'nvarchar(100)' $true),
        (Col 'lastRunGMT' 'datetime2(0)' $true), (Col 'views' 'int' $true '((0))'), (Col 'rptDef' 'nvarchar(max)' $true)) }
    # ---- ERNIE ----
    $e = Import-Csv -LiteralPath (Join-Path $ContractsDir 'ernie-tbluser-columns.csv')
    $ecols = @()
    foreach ($c in $e) {
        $type = $c.DATA_TYPE
        if ($type -eq 'varchar') { if ($c.CHARACTER_MAXIMUM_LENGTH -eq '-1') { $type = 'varchar(max)' } else { $type = "varchar($($c.CHARACTER_MAXIMUM_LENGTH))" } }
        $ecols += (Col $c.COLUMN_NAME $type ($c.IS_NULLABLE -eq 'YES') '' 'verified')
    }
    $s['tblUserNew'] = @{ Db = 'EwcrMockErnie'; Columns = $ecols; Verified = $true; Pk = 'ID' }
    # primary keys that are GUESSES on the verified tables (real keys not verified)
    $s['tblRequests'].Pk = 'intSysId'; $s['tblRequestDateTime'].Pk = 'intSysId'; $s['tblRequestAssignments'].Pk = 'intSysId, role, usrName'; $s['tblUsers'].Pk = 'usrId'
    $script:Schema = $s
    return $s
}

function Table-Columns([string]$Table, [string]$Alias) {
    $map = @{ r = 'tblRequests'; dt = 'tblRequestDateTime'; rl = 'tblReleases' }
    $t = if ($Alias) { $map[$Alias] } else { $Table }
    if (-not $t) { return $null }
    return @($script:Schema[$t].Columns | ForEach-Object { $_.Name })
}

function Bracket([string]$name) { return '[' + $name + ']' }
