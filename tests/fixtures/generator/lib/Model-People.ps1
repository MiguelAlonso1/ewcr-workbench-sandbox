# People (14 invented people). Source files stay ASCII: accents are built from code points.
$script:NameJose = 'Jos' + [char]0xE9 + ' Mu' + [char]0xF1 + 'oz'      # accented name
$script:NameSean = "Sean O'Brien"                                       # apostrophe
$script:NameAnne = 'Anne-Marie Dupont'                                  # hyphen
$script:NameChris = 'Chris Lee'                                         # two different people with this display name
$script:CurrentUserName = 'Test Developer'
$script:CurrentUserLogin = 'AETH\N900001'

function New-Person {
    param([int]$N, [string]$First, [string]$Last, [string]$Display, [string]$Login, [string]$Email, [bool]$InAcrs = $true, [bool]$InErnie = $true,
          [bool]$Active = $true, [string]$Loc, [string]$UType, [string[]]$Bits = @(), [string]$Note)
    return @{ N = $N; UserName = ('N{0}' -f $N); First = $First; Last = $Last; Display = $Display; Login = $Login; Email = $Email
              InAcrs = $InAcrs; InErnie = $InErnie; Active = $Active; Loc = $Loc; UType = $UType; Bits = $Bits; Note = $Note }
}

function Build-People {
    $script:People = @(
        (New-Person 900001 'Test' 'Developer' 'Test Developer' 'AETH\N900001' 'test.developer@example.test' -Loc 'Mock City North' -UType 'Developer' -Bits 'Dev', 'Adv', 'Med', 'Den', 'Vis' -Note 'Current user for all tests.')
        (New-Person 900002 ('Jos' + [char]0xE9) ('Mu' + [char]0xF1 + 'oz') $script:NameJose 'AETH\N900002' 'jose.munoz@example.test' -Loc 'Mock City North' -UType 'Developer' -Bits 'Dev', 'Med', 'Vis' -Note 'Accented name.')
        (New-Person 900003 'Sean' "O'Brien" $script:NameSean 'AETH\N900003' 'sean.obrien@example.test' -Loc 'Mock City South' -UType 'Developer' -Bits 'Dev', 'Den' -Note "Apostrophe in the name; text with 'quotes'.")
        (New-Person 900004 'Anne-Marie' 'Dupont' $script:NameAnne 'AETH\N900004' 'anne-marie.dupont@example.test' -Loc 'Remote' -UType 'Developer' -Bits 'Dev', 'Admin', 'AppOwner', 'Med', 'Den', 'Vis' -Note 'Hyphen in the first name.')
        (New-Person 900005 'Chris' 'Lee' $script:NameChris 'AETH\N900005' 'chris.lee@example.test' -Loc 'Mock City South' -UType 'Developer' -Bits 'Dev', 'Med' -Note 'First of two people named Chris Lee.')
        (New-Person 900006 'Chris' 'Lee' $script:NameChris 'AETH\N900006' 'chris.lee2@example.test' -Loc 'Mock City North' -UType 'Tester' -Bits 'Test', 'Den', 'Vis' -Note 'Second person named Chris Lee (different login).')
        (New-Person 900007 'Priya' 'Raman' 'Priya Raman' 'AETH\N900007' 'priya.raman@example.test' -Loc 'Remote' -UType 'Developer' -Bits 'Dev', 'Adv', 'Med' -Note '')
        (New-Person 900008 'Tomasz' 'Kowalski' 'Tomasz Kowalski' 'AETH\N900008' 'tomasz.kowalski@example.test' -Loc 'Mock City South' -UType 'Lead' -Bits 'Dev', 'Admin', 'ProposalOwner', 'Den' -Note '')
        (New-Person 900009 'Fatima' 'Al-Sayed' 'Fatima Al-Sayed' 'AETH\N900009' 'fatima.al-sayed@example.test' -Loc 'Mock City North' -UType 'Developer' -Bits 'Dev', 'Med', 'Den' -Note '')
        (New-Person 900010 'Wei' 'Zhang' 'Wei Zhang' 'AETH\N900010' 'wei.zhang@example.test' -Active $false -Loc 'Mock City North' -UType 'Developer' -Bits 'Dev', 'Disabled', 'Med' -Note 'Disabled user (left the team).')
        (New-Person 900011 'Olivia' 'Brandt' 'Olivia Brandt' 'AETH\N900011' 'olivia.brandt@example.test' -InErnie $false -Loc 'Remote' -UType 'Analyst' -Bits @() -Note 'In ACRS only (no ERNIE profile row).')
        (New-Person 900012 'Marcus' 'Webb' 'Marcus Webb' 'AETH\N900012' 'marcus.webb@example.test' -InAcrs $false -Loc 'Mock City South' -UType 'Analyst' -Bits 'ReadOnly', 'Sales', 'Corp', 'Mkt' -Note 'In ERNIE only (no ACRS user row).')
        (New-Person 900013 'Hannah' 'Fischer' 'Hannah Fischer' 'aeth\n900013' 'hannah.fischer@example.test' -Loc 'Mock City South' -UType 'Developer' -Bits 'Dev', 'Test' -Note 'ACRS login stored in lower case (case-insensitive match test).')
        (New-Person 900014 'Diego' 'Alvarez' 'Diego Alvarez' 'AETH\N900014' 'diego.alvarez@example.test' -Loc 'Remote' -UType 'Developer' -Bits 'Dev', 'Med', 'Den', 'Vis' -Note '')
    )
    $script:PersonByName = @{}
    foreach ($p in $script:People) { if ($p.InAcrs -and -not $script:PersonByName.ContainsKey($p.Display)) { $script:PersonByName[$p.Display] = $p } }
}

function Build-UserTables {
    # tblUsers (ACRS) and tblUserNew (ERNIE)
    $users = New-Object System.Collections.ArrayList
    $ernie = New-Object System.Collections.ArrayList
    $usrId = 0
    $mgr = $script:NameAnne
    $k = 0
    foreach ($p in $script:People) {
        $k++
        if ($p.InAcrs) {
            $usrId++
            $p.UsrId = $usrId
            $r = Row
            $r.usrId = $usrId; $r.loginName = $p.Login; $r.usrName = $p.Display; $r.admin = [bool]($p.Bits -contains 'Admin'); $r.active = [bool]$p.Active
            $r.usrEMail = $p.Email; $r.eMailAssigned = $true; $r.autoWatchEntered = [bool]($k % 2 -eq 0); $r.autoWatchLead = [bool]($k % 3 -eq 0)
            $r.sortOrderAttach = 'Newest'; $r.sortOrderHistory = 'Newest'; $r.defaultSystem = 'ERNIE Web'
            $r.mgrName = $(if ($p.Display -eq $mgr) { 'Tomasz Kowalski' } else { $mgr })
            $r.lastLoginGMT = $script:AnchorUtc.AddHours( - (2 + 7 * $k)); $r.lastLogoffGMT = $script:AnchorUtc.AddHours( - (6 + 7 * $k)); $r.feVersion = '5.4.1.0'
            [void]$users.Add($r)
        }
        if ($p.InErnie) {
            $e = Row
            $e.ID = 1000 + $k
            $e.UserName = $p.UserName; $e.UserFirstName = $p.First; $e.UserLastName = $p.Last
            $e.AdministratorRights = [bool]($p.Bits -contains 'Admin'); $e.DeveloperRights = [bool]($p.Bits -contains 'Dev'); $e.AccessAdvancedFunctions = [bool]($p.Bits -contains 'Adv')
            $e.DisabledUser = [bool]($p.Bits -contains 'Disabled'); $e.MarketingAdmin = [bool]($p.Bits -contains 'Mkt'); $e.TestUser = [bool]($p.Bits -contains 'Test')
            $e.CurrentlyLoggedIn = [bool]($k -le 2)
            $e.LastLogin = $script:AnchorLocal.AddHours( - (1 + 5 * $k)); $e.LastLogout = $(if ($k -le 2) { $null } else { $script:AnchorLocal.AddHours( - (2 + 5 * $k)) })
            $e.UserLocation = $p.Loc; $e.APID = $(if ($k % 4 -eq 0) { 800000 + $k } else { $null }); $e.QuoteID = $(if ($k % 4 -eq 0) { 900000 + $k } else { $null })
            $e.UserType = $p.UType; $e.ReadOnlyQuote = $false; $e.ReadOnlyUser = [bool]($p.Bits -contains 'ReadOnly')
            $e.Phone = ('555-01{0:00}' -f $k); $e.AetnaID = ('MOCK{0:0000}' -f $k); $e.Email = $p.Email
            $e.CorpUser = [bool]($p.Bits -contains 'Corp'); $e.SalesAccess = [bool]($p.Bits -contains 'Sales'); $e.ApplicationOwner = [bool]($p.Bits -contains 'AppOwner')
            $e.Notes = $p.Note
            $e.ProposalOwner = [bool]($p.Bits -contains 'ProposalOwner')
            $e.Medical = [bool]($p.Bits -contains 'Med'); $e.Dental = [bool]($p.Bits -contains 'Den'); $e.Vision = [bool]($p.Bits -contains 'Vis')
            [void]$ernie.Add($e)
        }
    }
    $script:T.tblUsers = $users
    $script:T.tblUserNew = $ernie
}
