# Common helpers for New-MockData.ps1 (dot-sourced). No real data, no network, no database access.
$inv = [System.Globalization.CultureInfo]::InvariantCulture

# ---- anchor date (all relative data is computed from this; tests inject it through TimeProvider) ----
$script:AnchorDate = [datetime]::new(2026, 12, 18, 0, 0, 0)            # Friday
$script:AnchorLocal = [datetime]::new(2026, 12, 18, 8, 0, 0)           # "now" for tests, local time
$script:AnchorUtc = [datetime]::new(2026, 12, 18, 13, 0, 0)            # 08:00 local = 13:00Z (assumes UTC-5, America/New_York in winter)

# ---- seeded random (System.Random with a seed is deterministic; never enumerate unordered hashtables where order matters) ----
function Initialize-Rng([int]$Seed) { $script:Rng = [System.Random]::new($Seed) }
function RInt([int]$Min, [int]$MaxExclusive) { return $script:Rng.Next($Min, $MaxExclusive) }
function RPick($Items) { $a = @($Items); return $a[$script:Rng.Next(0, $a.Count)] }
function RChance([double]$P) { return ($script:Rng.NextDouble() -lt $P) }

# ---- date helpers ----
function D([string]$s) { return [datetime]::ParseExact($s, 'yyyy-MM-dd', $inv) }
function DT([string]$s) { return [datetime]::ParseExact($s, 'yyyy-MM-ddTHH:mm:ss', $inv) }
function Is-Weekend([datetime]$d) { return ($d.DayOfWeek -eq 'Saturday' -or $d.DayOfWeek -eq 'Sunday') }
function Next-Weekday([datetime]$d) { while (Is-Weekend $d) { $d = $d.AddDays(1) }; return $d }
function Prev-Weekday([datetime]$d) { while (Is-Weekend $d) { $d = $d.AddDays(-1) }; return $d }
function Add-WorkDays([datetime]$d, [int]$n) {
    $step = if ($n -ge 0) { 1 } else { -1 }; $left = [math]::Abs($n)
    while ($left -gt 0) { $d = $d.AddDays($step); if (-not (Is-Weekend $d)) { $left-- } }
    return $d
}
function Next-WorkDay([datetime]$d) { return Add-WorkDays $d 1 }
function IsoDate($d) { if ($null -eq $d) { return $null }; return ([datetime]$d).ToString('yyyy-MM-dd', $inv) }
function IsoLocal($d) { if ($null -eq $d) { return $null }; return ([datetime]$d).ToString('yyyy-MM-ddTHH:mm:ss', $inv) }
function IsoUtc($d) { if ($null -eq $d) { return $null }; return ([datetime]$d).ToString('yyyy-MM-ddTHH:mm:ss', $inv) + 'Z' }
function UsDate($d) { if ($null -eq $d) { return $null }; return ([datetime]$d).ToString('MM/dd/yyyy', $inv) }

# ---- T-SQL literal ----
function SqlLit($v) {
    if ($null -eq $v) { return 'NULL' }
    if ($v -is [bool]) { if ($v) { return '1' } else { return '0' } }
    if ($v -is [int] -or $v -is [long] -or $v -is [int16]) { return ([long]$v).ToString($inv) }
    if ($v -is [double] -or $v -is [single] -or $v -is [decimal]) { return ([double]$v).ToString('R', $inv) }
    if ($v -is [datetime]) { return "'" + $v.ToString('yyyy-MM-ddTHH:mm:ss', $inv) + "'" }
    $s = [string]$v
    $s = $s.Replace("'", "''")
    if ($s -match "[\r\n\t]") {
        $s = $s.Replace("`r`n", "' + NCHAR(13) + NCHAR(10) + N'").Replace("`n", "' + NCHAR(10) + N'").Replace("`r", "' + NCHAR(13) + N'").Replace("`t", "' + NCHAR(9) + N'")
        return "CAST(N'" + $s + "' AS nvarchar(max))"
    }
    return "N'" + $s + "'"
}

# ---- file writers ----
$script:Utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$script:Utf8Bom = New-Object System.Text.UTF8Encoding($true)
function Write-TextFile([string]$Path, [string]$Text, [switch]$Bom) {
    $dir = Split-Path -Parent $Path
    if ($dir -and -not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
    $enc = if ($Bom) { $script:Utf8Bom } else { $script:Utf8NoBom }
    [System.IO.File]::WriteAllText($Path, ($Text -replace "`r`n", "`n"), $enc)
    $script:WrittenFiles += $Path
}
function Write-JsonFile([string]$Path, $Object, [int]$Depth = 12) {
    $json = ConvertTo-Json -InputObject $Object -Depth $Depth
    Write-TextFile $Path ($json + "`n")
}
$script:WrittenFiles = @()

# ---- row helpers ----
function Row { return [ordered]@{} }
function Pick-Cols($Row, [string[]]$Cols) {
    $o = [ordered]@{}
    foreach ($c in $Cols) { $o[$c] = $Row[$c] }
    return $o
}
function Json-Row($Row) {
    # DateTime -> ISO strings (columns named *GMT are UTC and get a Z), everything else unchanged
    $o = [ordered]@{}
    foreach ($k in $Row.Keys) {
        $v = $Row[$k]
        if ($v -is [datetime]) { $o[$k] = if ($k -match 'GMT$') { IsoUtc $v } else { IsoLocal $v } }
        else { $o[$k] = $v }
    }
    return $o
}
