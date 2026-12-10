<#
.SYNOPSIS
    Noční bezpečnostní audit Windows Serveru pro Elsa NightlyShells.

.DESCRIPTION
    Hlásí pouze věci, které je potřeba řešit hned. Každý nález je jeden řádek na chybovém
    výstupu (stderr) – NightlyShells z nich sestaví mail. Ostatní informace jdou jen do logu.

    Typy kontrol:
      STAV     Nebezpečná konfigurace (vypnutý firewall nebo Defender, staré aktualizace, SMBv1,
               RDP bez NLA, zadní vrátka přes nástroje usnadnění, zapisovatelné binárky služeb...).
               Hlásí se při každém běhu, dokud se neopraví nebo nepotlačí v ignore souboru.
      ZMĚNA    Porovnání s uloženým stavem: nový člen skupiny Administrators, nový účet, nová nebo
               změněná služba, naplánovaná úloha, autostart, pravidlo firewallu, naslouchající port,
               sdílená složka, výjimka Defenderu. Hlásí se jen jednou, pak se bere jako známá.
               První běh jen uloží výchozí stav.
      UDÁLOST  Od minulého běhu: vymazání protokolu událostí, detekce malwaru Defenderem.

    Záměrně se NEHLÁSÍ běžný šum typu neúspěšná přihlášení, pokusy o RDP nebo skenování portů.

    Soubory ve State\ (vedle skriptu):
      SecurityAudit.state.json   Uložený stav. Smazáním se výchozí stav vytvoří znovu.
      SecurityAudit.ignore.txt   Potlačení známých nálezů – každý řádek je text, který když nález
                                 obsahuje, nehlásí se. Řádky začínající # jsou komentáře.

    Vyžaduje práva administrátora (účet, pod kterým běží Elsa JobLauncher) a 64bit PowerShell 5.1+.

    Návratový kód: 0 = audit proběhl (nálezy jsou na stderr), 1 = audit selhal, 2 = chybí oprávnění.
#>
[CmdletBinding()]
param(
    [string]$StateDirectory = (Join-Path $PSScriptRoot 'State'),
    [int]$MaxDaysWithoutUpdate = 45,
    [int]$MaxDefenderSignatureAgeDays = 7,
    [int]$MaxPendingRebootDays = 7
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$script:StateFile = Join-Path $StateDirectory 'SecurityAudit.state.json'
$script:IgnoreFile = Join-Path $StateDirectory 'SecurityAudit.ignore.txt'
$script:NowUtc = [DateTime]::UtcNow
$script:FindingCount = 0
$script:SuppressedCount = 0
$script:IgnorePatterns = @()
$script:Baselines = @{}
$script:LastRunUtc = $script:NowUtc.AddDays(-1)
$script:PendingRebootSinceUtc = $null

# Skupiny, které znamenají "kdokoli": Everyone, Authenticated Users, Users, Interactive, Anonymous
$script:BroadSids = @('S-1-1-0', 'S-1-5-11', 'S-1-5-32-545', 'S-1-5-4', 'S-1-5-7')

# Práva umožňující přepsat/nahradit soubor: WriteData, AppendData, Delete, WriteDAC, WriteOwner, GenericAll, GenericWrite
$FILE_WRITE_MASK = 0x500D0006
# Práva umožňující nahradit soubor v adresáři: DeleteChild, WriteDAC, WriteOwner, GenericAll
$DIR_REPLACE_MASK = 0x100C0040
# Práva umožňující přidat soubor/podadresář: AddFile, AddSubdirectory
$DIR_ADD_MASK = 0x6

#region Pomocné funkce

function Write-Info([string]$Message) {
    [Console]::Out.WriteLine($Message)
}

function Add-Finding([string]$Category, [string]$Message) {
    $line = ("[$Category] $Message" -replace '[\r\n]+', ' ').Trim()

    foreach ($pattern in $script:IgnorePatterns) {
        if ($line.IndexOf($pattern, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
            $script:SuppressedCount++
            Write-Info "  (potlačeno) $line"
            return
        }
    }

    $script:FindingCount++
    [Console]::Error.WriteLine($line)
}

function Invoke-Check([string]$Name, [scriptblock]$Body) {
    Write-Info "--- $Name"
    try {
        & $Body
    }
    catch {
        Add-Finding 'AUDIT' "Kontrolu '$Name' se nepodařilo provést: $($_.Exception.Message)"
    }
}

function Get-RegValue([string]$Path, [string]$Name) {
    $key = Get-Item -LiteralPath $Path -ErrorAction SilentlyContinue
    if ($key) {
        return $key.GetValue($Name)
    }

    return $null
}

function Get-RegValues([string]$Path) {
    $key = Get-Item -LiteralPath $Path -ErrorAction SilentlyContinue
    if (-not $key) {
        return
    }

    foreach ($name in $key.GetValueNames()) {
        if ($name -eq '') {
            continue
        }

        [pscustomobject]@{ Name = $name; Value = $key.GetValue($name) }
    }
}

function Remove-Versions([string]$Text) {
    # Čísla verzí v cestách a názvech (Defender, Edge, Google updater...) se mění s aktualizacemi
    return [regex]::Replace($Text, '\d+(\.\d+){2,}(-\d+)?', '#')
}

function Get-NormalizedText($Value) {
    if ($null -eq $Value) {
        return ''
    }

    if ($Value -is [array]) {
        $Value = $Value -join ';'
    }

    $text = Remove-Versions (([string]$Value).Trim().ToLowerInvariant())
    $text = [regex]::Replace($text, '\s+', ' ')
    if ($text.Length -gt 300) {
        $text = $text.Substring(0, 300) + '...'
    }

    return $text
}

function ConvertTo-UtcDate($Value) {
    if ($null -eq $Value -or "$Value" -eq '') {
        return $null
    }

    if ($Value -is [DateTime]) {
        return $Value.ToUniversalTime()
    }

    return [DateTime]::Parse([string]$Value, [Globalization.CultureInfo]::InvariantCulture,
        [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime()
}

function Get-ExecutablePath([string]$CommandLine) {
    if (-not $CommandLine) {
        return $null
    }

    $cmd = [Environment]::ExpandEnvironmentVariables($CommandLine.Trim())
    if ($cmd -match '^"([^"]+)"') {
        $path = $Matches[1]
    }
    elseif ($cmd -match '^(.+?\.(exe|com|bat|cmd|ps1))(\s|$)') {
        $path = $Matches[1]
    }
    else {
        $path = ($cmd -split '\s+')[0]
    }

    $path = $path -replace '^\\\?\?\\', ''
    $path = $path -replace '^\\SystemRoot\\', ($env:windir + '\')

    if ([IO.Path]::IsPathRooted($path) -and (Test-Path -LiteralPath $path -PathType Leaf)) {
        return $path
    }

    return $null
}

function Get-WeakAccess([string]$Path, [int]$Mask, [switch]$IsDirectory) {
    $acl = Get-Acl -LiteralPath $Path
    foreach ($ace in $acl.Access) {
        if ($ace.AccessControlType -ne 'Allow') {
            continue
        }

        if ($IsDirectory -and ($ace.PropagationFlags -band [Security.AccessControl.PropagationFlags]::InheritOnly)) {
            continue
        }

        if (-not ($ace.FileSystemRights.value__ -band $Mask)) {
            continue
        }

        try {
            $sid = $ace.IdentityReference.Translate([Security.Principal.SecurityIdentifier]).Value
        }
        catch {
            continue
        }

        if ($script:BroadSids -contains $sid) {
            "$($ace.IdentityReference) ($($ace.FileSystemRights))"
        }
    }
}

function Resolve-IndirectString([string]$Text) {
    # Názvy vestavěných pravidel firewallu jsou ve tvaru "@FirewallAPI.dll,-28502"
    if (-not $Text -or -not $Text.StartsWith('@')) {
        return $Text
    }

    try {
        if (-not ('SecAudit.NativeStrings' -as [type])) {
            Add-Type -Namespace SecAudit -Name NativeStrings -MemberDefinition @'
[DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
public static extern int SHLoadIndirectString(string pszSource, System.Text.StringBuilder pszOutBuf, int cchOutBuf, IntPtr ppvReserved);
'@
        }

        $buffer = New-Object System.Text.StringBuilder 1024
        if ([SecAudit.NativeStrings]::SHLoadIndirectString($Text, $buffer, $buffer.Capacity, [IntPtr]::Zero) -eq 0) {
            return $buffer.ToString()
        }
    }
    catch {
    }

    return $Text
}

function Format-FirewallRule([string]$Raw) {
    $name = ''; $app = ''; $svc = ''; $protocol = ''
    $ports = @(); $remote = @()

    foreach ($part in $Raw.Split('|')) {
        $i = $part.IndexOf('=')
        if ($i -lt 1) {
            continue
        }

        $key = $part.Substring(0, $i)
        $value = $part.Substring($i + 1)

        if ($key -eq 'Name') { $name = Resolve-IndirectString $value }
        elseif ($key -eq 'App') { $app = $value }
        elseif ($key -eq 'Svc') { $svc = $value }
        elseif ($key -eq 'Protocol') { $protocol = switch ($value) { '6' { 'TCP' } '17' { 'UDP' } default { $value } } }
        elseif ($key -like 'LPort*') { $ports += $value }
        elseif ($key -like 'RA4*' -or $key -like 'RA6*') { $remote += $value }
    }

    $text = "'$name'"
    if ($protocol) { $text += " $protocol" }
    if ($ports.Count) { $text += " port $($ports -join ',')" }
    if ($app) { $text += " program $app" }
    if ($svc) { $text += " služba $svc" }
    if ($remote.Count) { $text += " odkud $($remote -join ',')" } else { $text += ' odkudkoli' }

    return $text
}

function Compare-Baseline {
    param(
        [string]$Category,
        [string]$Label,
        [hashtable]$Current,
        [scriptblock]$Describe,
        [switch]$KeepMissing
    )

    $previous = $script:Baselines[$Category]
    if ($null -eq $previous) {
        $script:Baselines[$Category] = $Current
        Write-Info "  Uložen výchozí stav ($($Current.Count) položek), změny se budou hlásit od příštího běhu."
        return
    }

    foreach ($key in ($Current.Keys | Sort-Object)) {
        $value = $Current[$key]
        $shown = if ($Describe) { & $Describe $value } else { $value }

        if (-not $previous.ContainsKey($key)) {
            if ($shown) {
                Add-Finding $Label "NOVÉ: $key => $shown"
            }
            else {
                Add-Finding $Label "NOVÉ: $key"
            }
        }
        elseif ($previous[$key] -ne $value) {
            $old = if ($Describe) { & $Describe $previous[$key] } else { $previous[$key] }
            Add-Finding $Label "ZMĚNA: $key : '$old' => '$shown'"
        }
    }

    $removed = @($previous.Keys | Where-Object { -not $Current.ContainsKey($_) })
    if ($KeepMissing) {
        # Položky, které se objevují a mizí (porty zastavených služeb, registry odhlášených uživatelů)
        foreach ($key in $removed) {
            $Current[$key] = $previous[$key]
        }
    }
    elseif ($removed.Count -gt 0) {
        Write-Info "  Odebráno: $($removed -join '; ')"
    }

    $script:Baselines[$Category] = $Current
    Write-Info "  Položek: $($Current.Count)"
}

#endregion

#region Stav

function Read-AuditState {
    if (-not (Test-Path -LiteralPath $StateDirectory)) {
        New-Item -ItemType Directory -Path $StateDirectory | Out-Null
    }

    if (-not (Test-Path -LiteralPath $script:IgnoreFile)) {
        $template = @(
            '# Potlačení známých nálezů bezpečnostního auditu.',
            '# Každý řádek je text; nález, který ho obsahuje, se nebude hlásit (bez ohledu na velikost písmen).',
            '# Příklad:',
            '# [SMB] Je zapnutý protokol SMBv1'
        )
        [IO.File]::WriteAllLines($script:IgnoreFile, $template, (New-Object Text.UTF8Encoding $true))
    }

    $script:IgnorePatterns = @(Get-Content -LiteralPath $script:IgnoreFile -Encoding UTF8 |
        ForEach-Object { $_.Trim() } |
        Where-Object { $_ -and -not $_.StartsWith('#') })

    if (-not (Test-Path -LiteralPath $script:StateFile)) {
        Write-Info "Soubor stavu neexistuje – první běh, ukládá se výchozí stav."
        return
    }

    try {
        $state = Get-Content -LiteralPath $script:StateFile -Raw -Encoding UTF8 | ConvertFrom-Json
    }
    catch {
        Add-Finding 'AUDIT' "Soubor stavu $($script:StateFile) je poškozený (možná manipulace), výchozí stav se vytvoří znovu: $($_.Exception.Message)"
        return
    }

    $lastRun = ConvertTo-UtcDate $state.LastRunUtc
    if ($lastRun) {
        $script:LastRunUtc = $lastRun
    }

    $script:PendingRebootSinceUtc = ConvertTo-UtcDate $state.PendingRebootSinceUtc

    if ($state.Baselines) {
        foreach ($category in $state.Baselines.PSObject.Properties) {
            $map = @{}
            foreach ($item in $category.Value.PSObject.Properties) {
                $map[$item.Name] = [string]$item.Value
            }

            $script:Baselines[$category.Name] = $map
        }
    }

    Write-Info "Minulý běh: $($script:LastRunUtc.ToLocalTime())"
}

function Save-AuditState {
    $pendingSince = $null
    if ($script:PendingRebootSinceUtc) {
        $pendingSince = $script:PendingRebootSinceUtc.ToString('o')
    }

    $state = [ordered]@{
        Version               = 1
        LastRunUtc            = $script:NowUtc.ToString('o')
        PendingRebootSinceUtc = $pendingSince
        Baselines             = $script:Baselines
    }

    $json = $state | ConvertTo-Json -Depth 6
    $tmp = "$($script:StateFile).tmp"
    [IO.File]::WriteAllText($tmp, $json, (New-Object Text.UTF8Encoding $false))

    if (Test-Path -LiteralPath $script:StateFile) {
        [IO.File]::Replace($tmp, $script:StateFile, $null)
    }
    else {
        [IO.File]::Move($tmp, $script:StateFile)
    }
}

#endregion

#region Kontroly

function Test-Firewall {
    Invoke-Check 'Windows Firewall' {
        foreach ($p in Get-NetFirewallProfile -PolicyStore ActiveStore) {
            if ([string]$p.Enabled -ne 'True') {
                Add-Finding 'FIREWALL' "Profil '$($p.Name)' je vypnutý."
            }
            elseif ([string]$p.DefaultInboundAction -eq 'Allow') {
                Add-Finding 'FIREWALL' "Profil '$($p.Name)' má výchozí akci pro příchozí provoz Povolit – firewall fakticky nic neblokuje."
            }
        }
    }

    Invoke-Check 'Pravidla firewallu (povolený příchozí provoz)' {
        $sources = @(
            @{ Name = 'Local'; Path = 'HKLM:\SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\FirewallRules' },
            @{ Name = 'GPO'; Path = 'HKLM:\SOFTWARE\Policies\Microsoft\WindowsFirewall\FirewallRules' }
        )

        $current = @{}
        foreach ($source in $sources) {
            foreach ($v in Get-RegValues $source.Path) {
                $raw = [string]$v.Value
                if ($raw -notmatch '\|Action=Allow\|' -or $raw -notmatch '\|Dir=In\|' -or $raw -notmatch '\|Active=TRUE\|') {
                    continue
                }

                # Prefix "v2.30|" se mění s verzí Windows
                $current["$($source.Name)|$($v.Name)"] = Remove-Versions ($raw -replace '^v[\d\.]+\|', '')
            }
        }

        Compare-Baseline -Category 'FirewallInboundAllow' -Label 'FIREWALL-PRAVIDLO' -Current $current -Describe { param($raw) Format-FirewallRule $raw }
    }
}

function Test-Defender {
    Invoke-Check 'Microsoft Defender' {
        $service = Get-Service -Name WinDefend -ErrorAction SilentlyContinue
        if (-not $service -or $service.Status -ne 'Running') {
            Write-Info '  Defender není nainstalovaný nebo neběží – předpokládám jiný antivir (ověřte ručně, že je server chráněný).'
            return
        }

        $status = Get-MpComputerStatus
        $mode = 'Normal'
        if ($status.PSObject.Properties['AMRunningMode'] -and $status.AMRunningMode) {
            $mode = [string]$status.AMRunningMode
        }

        if ($mode -ne 'Normal') {
            Write-Info "  Defender běží v režimu '$mode' – ochranu zajišťuje jiný produkt."
            return
        }

        if (-not $status.AntivirusEnabled) {
            Add-Finding 'ANTIVIR' 'Antivirová ochrana Microsoft Defender je vypnutá.'
        }

        if (-not $status.RealTimeProtectionEnabled) {
            Add-Finding 'ANTIVIR' 'Ochrana Defenderu v reálném čase je vypnutá.'
        }

        if ($status.AntivirusSignatureAge -gt $MaxDefenderSignatureAgeDays) {
            Add-Finding 'ANTIVIR' "Definice Defenderu jsou staré $($status.AntivirusSignatureAge) dní (poslední aktualizace $($status.AntivirusSignatureLastUpdated)) – aktualizace definic nefungují."
        }

        Write-Info "  Definice $($status.AntivirusSignatureVersion), stáří $($status.AntivirusSignatureAge) dní"

        # Výjimky – útočníci si je přidávají, aby Defender jejich nástroje ignoroval
        $preferences = Get-MpPreference
        $current = @{}
        foreach ($kind in 'ExclusionPath', 'ExclusionProcess', 'ExclusionExtension', 'ExclusionIpAddress') {
            foreach ($value in @($preferences.$kind)) {
                if ($value -and $value -notlike 'N/A*') {
                    $current["$kind|$value"] = ''
                }
            }
        }

        Compare-Baseline -Category 'DefenderExclusions' -Label 'ANTIVIR-VÝJIMKA' -Current $current

        # Detekce od minulého běhu
        $since = $script:LastRunUtc.ToLocalTime()
        $names = @{}
        foreach ($threat in @(Get-MpThreat -ErrorAction SilentlyContinue)) {
            $names[[string]$threat.ThreatID] = $threat.ThreatName
        }

        foreach ($detection in @(Get-MpThreatDetection -ErrorAction SilentlyContinue | Where-Object { $_.InitialDetectionTime -gt $since })) {
            $name = $names[[string]$detection.ThreatID]
            if (-not $name) {
                $name = "ThreatID $($detection.ThreatID)"
            }

            $resources = (@($detection.Resources) | Select-Object -First 3) -join ', '
            Add-Finding 'MALWARE' "Defender detekoval '$name' ($($detection.InitialDetectionTime.ToString('d.M. HH:mm'))), zásah úspěšný: $($detection.ActionSuccess), objekt: $resources"
        }
    }
}

function Test-Updates {
    Invoke-Check 'Windows Update' {
        $dates = @()

        try {
            $searcher = (New-Object -ComObject Microsoft.Update.Session).CreateUpdateSearcher()
            $total = $searcher.GetTotalHistoryCount()
            if ($total -gt 0) {
                # Definice Defenderu a MSRT se instalují často a nic neříkají o záplatách systému
                $excluded = 'Defender|KB2267602|KB4052623|KB890830|Security Intelligence|Definition Update|Antimalware'
                $installed = @($searcher.QueryHistory(0, [Math]::Min($total, 1000)) | Where-Object {
                        $_.Operation -eq 1 -and ($_.ResultCode -eq 2 -or $_.ResultCode -eq 3) -and $_.Title -notmatch $excluded
                    })

                if ($installed.Count -gt 0) {
                    $dates += ($installed | Sort-Object Date -Descending | Select-Object -First 1).Date.ToLocalTime()
                }
            }
        }
        catch {
            Write-Info "  Historii Windows Update nelze načíst: $($_.Exception.Message)"
        }

        $hotfix = Get-HotFix -ErrorAction SilentlyContinue | Where-Object { $_.InstalledOn } | Sort-Object InstalledOn -Descending | Select-Object -First 1
        if ($hotfix) {
            $dates += $hotfix.InstalledOn
        }

        if ($dates.Count -eq 0) {
            Add-Finding 'AKTUALIZACE' 'Nepodařilo se zjistit, kdy byly naposledy nainstalovány aktualizace Windows.'
            return
        }

        $last = $dates | Sort-Object -Descending | Select-Object -First 1
        $days = [int]((Get-Date) - $last).TotalDays
        if ($days -gt $MaxDaysWithoutUpdate) {
            Add-Finding 'AKTUALIZACE' "Poslední aktualizace Windows byla nainstalována před $days dny ($($last.ToString('d.M.yyyy'))) – serveru pravděpodobně chybí bezpečnostní záplaty."
        }
        else {
            Write-Info "  Poslední aktualizace před $days dny ($($last.ToString('d.M.yyyy')))"
        }
    }

    Invoke-Check 'Restart po aktualizacích' {
        $pending = (Test-Path 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending') -or
            (Test-Path 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired')

        if (-not $pending) {
            $script:PendingRebootSinceUtc = $null
            Write-Info '  Restart nečeká.'
            return
        }

        if (-not $script:PendingRebootSinceUtc) {
            $script:PendingRebootSinceUtc = $script:NowUtc
        }

        $days = [int]($script:NowUtc - $script:PendingRebootSinceUtc).TotalDays
        if ($days -ge $MaxPendingRebootDays) {
            Add-Finding 'AKTUALIZACE' "Server čeká na restart po instalaci aktualizací nejméně $days dní – nainstalované záplaty nejsou aktivní."
        }
        else {
            Write-Info "  Restart čeká $days dní."
        }
    }
}

function Test-Hardening {
    Invoke-Check 'SMB' {
        if ((Get-SmbServerConfiguration).EnableSMB1Protocol) {
            Add-Finding 'SMB' 'Je zapnutý protokol SMBv1 (zneužívaný např. ransomwarem WannaCry). Vypnutí: Set-SmbServerConfiguration -EnableSMB1Protocol $false'
        }
    }

    Invoke-Check 'Vzdálená plocha' {
        $policy = 'HKLM:\SOFTWARE\Policies\Microsoft\Windows NT\Terminal Services'
        $rdpTcp = 'HKLM:\SYSTEM\CurrentControlSet\Control\Terminal Server\WinStations\RDP-Tcp'

        $deny = Get-RegValue $policy 'fDenyTSConnections'
        if ($null -eq $deny) {
            $deny = Get-RegValue 'HKLM:\SYSTEM\CurrentControlSet\Control\Terminal Server' 'fDenyTSConnections'
        }

        if ($null -eq $deny -or $deny -eq 1) {
            Write-Info '  RDP je vypnuté.'
            return
        }

        $nla = Get-RegValue $policy 'UserAuthentication'
        if ($null -eq $nla) {
            $nla = Get-RegValue $rdpTcp 'UserAuthentication'
        }

        if ($nla -ne 1) {
            Add-Finding 'RDP' 'Vzdálená plocha je zapnutá bez ověřování na úrovni sítě (NLA) – přihlašovací obrazovka je dostupná bez ověření a server je zranitelnější vůči útokům na RDP.'
        }

        Write-Info "  RDP zapnuté, port $(Get-RegValue $rdpTcp 'PortNumber'), NLA=$nla"
    }

    Invoke-Check 'Ochrana přihlašovacích údajů' {
        $lsa = 'HKLM:\SYSTEM\CurrentControlSet\Control\Lsa'

        if ((Get-RegValue 'HKLM:\SYSTEM\CurrentControlSet\Control\SecurityProviders\WDigest' 'UseLogonCredential') -eq 1) {
            Add-Finding 'HESLA' 'WDigest UseLogonCredential=1 – hesla přihlášených uživatelů jsou v paměti v čitelné podobě (typická příprava na krádež hesel, např. Mimikatz).'
        }

        $lm = Get-RegValue $lsa 'LmCompatibilityLevel'
        if ($null -ne $lm -and $lm -lt 3) {
            Add-Finding 'HESLA' "LmCompatibilityLevel=$lm – server používá LM/NTLMv1, jejichž hashe jdou snadno prolomit. Doporučeno 5."
        }

        if ((Get-RegValue $lsa 'NoLMHash') -eq 0) {
            Add-Finding 'HESLA' 'NoLMHash=0 – Windows ukládá snadno prolomitelné LM hashe hesel.'
        }

        if ((Get-RegValue 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\Installer' 'AlwaysInstallElevated') -eq 1) {
            Add-Finding 'PRIVILEGIA' 'AlwaysInstallElevated=1 – kterýkoli uživatel může instalovat MSI balíčky s právy SYSTEM.'
        }
    }

    Invoke-Check 'Zadní vrátka přes nástroje usnadnění' {
        $system32 = Join-Path $env:windir 'System32'

        $shellHashes = @{}
        foreach ($file in "$system32\cmd.exe", "$system32\WindowsPowerShell\v1.0\powershell.exe", "$env:windir\explorer.exe", "$system32\taskmgr.exe") {
            if (Test-Path -LiteralPath $file) {
                $shellHashes[(Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash] = Split-Path $file -Leaf
            }
        }

        foreach ($exe in 'sethc.exe', 'utilman.exe', 'osk.exe', 'Magnify.exe', 'Narrator.exe', 'DisplaySwitch.exe', 'AtBroker.exe') {
            $debugger = Get-RegValue "HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\$exe" 'Debugger'
            if ($debugger) {
                Add-Finding 'BACKDOOR' "$exe má v Image File Execution Options nastavený Debugger '$debugger' – zadní vrátka, která spustí příkazový řádek z přihlašovací obrazovky RDP bez hesla."
            }

            $path = Join-Path $system32 $exe
            if (Test-Path -LiteralPath $path) {
                $hash = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash
                if ($shellHashes.ContainsKey($hash)) {
                    Add-Finding 'BACKDOOR' "$path je kopií $($shellHashes[$hash]) – zadní vrátka na přihlašovací obrazovce."
                }
            }
        }
    }
}

function Test-Accounts {
    $isDomainController = (Get-CimInstance Win32_OperatingSystem).ProductType -eq 2

    Invoke-Check 'Lokální účty' {
        if ($isDomainController) {
            Write-Info '  Doménový řadič – lokální účty se nekontrolují.'
            return
        }

        $current = @{}
        foreach ($user in @(Get-CimInstance Win32_UserAccount -Filter 'LocalAccount=True')) {
            if ($user.Disabled) {
                continue
            }

            if ($user.SID -like '*-501') {
                Add-Finding 'ÚČTY' "Účet Guest ($($user.Name)) je povolený."
            }

            if (-not $user.PasswordRequired) {
                Add-Finding 'ÚČTY' "Povolený účet '$($user.Name)' nevyžaduje heslo (příznak PASSWD_NOTREQD) – může mít prázdné heslo."
            }

            $current[$user.Name] = $user.SID
        }

        Compare-Baseline -Category 'EnabledLocalUsers' -Label 'ÚČTY' -Current $current
    }

    Invoke-Check 'Privilegované skupiny' {
        # Administrators, Remote Desktop Users, Backup Operators, Remote Management Users
        $current = @{}
        foreach ($sid in 'S-1-5-32-544', 'S-1-5-32-555', 'S-1-5-32-551', 'S-1-5-32-580') {
            try {
                $groupName = (New-Object Security.Principal.SecurityIdentifier($sid)).Translate([Security.Principal.NTAccount]).Value.Split('\')[-1]
            }
            catch {
                continue
            }

            $group = [ADSI]"WinNT://$env:COMPUTERNAME/$groupName,group"
            foreach ($member in @($group.psbase.Invoke('Members'))) {
                $path = $member.GetType().InvokeMember('ADsPath', 'GetProperty', $null, $member, $null)
                $current["$groupName|$path"] = ''
            }
        }

        Compare-Baseline -Category 'PrivilegedGroups' -Label 'SKUPINY' -Current $current
    }
}

function Test-Persistence {
    Invoke-Check 'Služby' {
        $current = @{}
        foreach ($service in Get-CimInstance Win32_Service) {
            # Per-user instance služeb (CDPUserSvc_4b0c1...) vznikají s každým přihlášením
            if ($service.Name -match '_[0-9a-f]{4,}$') {
                continue
            }

            $current[(Remove-Versions $service.Name)] = "$(Get-NormalizedText $service.PathName) | $(Get-NormalizedText $service.StartName)"
        }

        Compare-Baseline -Category 'Services' -Label 'SLUŽBY' -Current $current
    }

    Invoke-Check 'Naplánované úlohy' {
        $trustedRoots = @($env:windir, $env:ProgramFiles, ${env:ProgramFiles(x86)}) | Where-Object { $_ } | ForEach-Object { $_.TrimEnd('\') + '\' }

        $current = @{}
        foreach ($task in Get-ScheduledTask) {
            $actions = @()
            $untrusted = $false

            foreach ($action in @($task.Actions)) {
                if ($action.Execute) {
                    $exe = [Environment]::ExpandEnvironmentVariables($action.Execute.Trim().Trim('"'))
                    if ($exe.Contains('\') -and -not ($trustedRoots | Where-Object { $exe.StartsWith($_, [StringComparison]::OrdinalIgnoreCase) })) {
                        $untrusted = $true
                    }

                    $actions += "$($action.Execute) $($action.Arguments)".Trim()
                }
                elseif ($action.ClassId) {
                    $actions += "COM:$($action.ClassId)"
                }
            }

            # Vestavěné úlohy Windows mění aktualizace; hlídají se jen ty, které spouští něco mimo Windows/Program Files
            if ($task.TaskPath -like '\Microsoft\*' -and -not $untrusted) {
                continue
            }

            $principal = "$($task.Principal.UserId)$($task.Principal.GroupId)"
            $current[(Remove-Versions "$($task.TaskPath)$($task.TaskName)")] = "$(Get-NormalizedText ($actions -join ' ; ')) | $(Get-NormalizedText $principal)"
        }

        Compare-Baseline -Category 'ScheduledTasks' -Label 'ÚLOHY' -Current $current
    }

    Invoke-Check 'Automaticky spouštěné programy' {
        $current = @{}

        $runKeys = @(
            'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run',
            'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce',
            'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run',
            'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\RunOnce',
            'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Explorer\Run'
        )
        foreach ($key in $runKeys) {
            foreach ($v in Get-RegValues $key) {
                $current["$key|$($v.Name)"] = Get-NormalizedText $v.Value
            }
        }

        $winlogon = 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon'
        foreach ($name in 'Userinit', 'Shell') {
            $current["Winlogon|$name"] = Get-NormalizedText (Get-RegValue $winlogon $name)
        }

        # Balíčky LSA – podvržená DLL zde vidí hesla všech přihlášení
        $lsa = 'HKLM:\SYSTEM\CurrentControlSet\Control\Lsa'
        foreach ($name in 'Authentication Packages', 'Notification Packages', 'Security Packages') {
            $current["Lsa|$name"] = Get-NormalizedText (Get-RegValue $lsa $name)
        }

        foreach ($key in 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Windows', 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows NT\CurrentVersion\Windows') {
            $appInit = Get-RegValue $key 'AppInit_DLLs'
            if ($appInit) {
                $current["$key|AppInit_DLLs"] = Get-NormalizedText $appInit
            }
        }

        $ifeo = 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options'
        foreach ($sub in Get-ChildItem -LiteralPath $ifeo -ErrorAction SilentlyContinue) {
            $debugger = $sub.GetValue('Debugger')
            if ($debugger) {
                $current["IFEO Debugger|$($sub.PSChildName)"] = Get-NormalizedText $debugger
            }
        }

        $silentExit = 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\SilentProcessExit'
        foreach ($sub in Get-ChildItem -LiteralPath $silentExit -ErrorAction SilentlyContinue) {
            $monitor = $sub.GetValue('MonitorProcess')
            if ($monitor) {
                $current["SilentProcessExit|$($sub.PSChildName)"] = Get-NormalizedText $monitor
            }
        }

        $startup = Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs\StartUp'
        foreach ($file in Get-ChildItem -LiteralPath $startup -File -Force -ErrorAction SilentlyContinue) {
            if ($file.Name -ne 'desktop.ini') {
                $current["Startup|$($file.Name)"] = ''
            }
        }

        # WMI event subscriptions – oblíbená "bezsouborová" persistence
        foreach ($consumer in @(Get-CimInstance -Namespace root\subscription -ClassName __EventConsumer -ErrorAction SilentlyContinue)) {
            $detail = @($consumer.CommandLineTemplate, $consumer.ExecutablePath, $consumer.ScriptFileName, $consumer.ScriptText) | Where-Object { $_ } | Select-Object -First 1
            $current["WMI|$($consumer.CimClass.CimClassName)|$($consumer.Name)"] = Get-NormalizedText $detail
        }

        Compare-Baseline -Category 'Autoruns' -Label 'AUTOSTART' -Current $current

        # Run klíče načtených uživatelských profilů (služební účty, přihlášení uživatelé)
        $userCurrent = @{}
        foreach ($hive in Get-ChildItem Registry::HKEY_USERS | Where-Object { $_.PSChildName -match '^S-1-5-(18|19|20|21-[\d-]+)$' }) {
            foreach ($relative in 'Software\Microsoft\Windows\CurrentVersion\Run', 'Software\Microsoft\Windows\CurrentVersion\RunOnce') {
                foreach ($v in Get-RegValues "Registry::HKEY_USERS\$($hive.PSChildName)\$relative") {
                    $userCurrent["$($hive.PSChildName)\$relative|$($v.Name)"] = Get-NormalizedText $v.Value
                }
            }
        }

        Compare-Baseline -Category 'AutorunsUser' -Label 'AUTOSTART-UŽIVATEL' -Current $userCurrent -KeepMissing
    }
}

function Test-Exposure {
    Invoke-Check 'Naslouchající TCP porty' {
        $dynamicStart = 49152
        try {
            $starts = @(Get-NetTCPSetting | Where-Object { $_.DynamicPortRangeStartPort } | ForEach-Object { [int]$_.DynamicPortRangeStartPort })
            if ($starts.Count -gt 0) {
                $dynamicStart = ($starts | Measure-Object -Minimum).Minimum
            }
        }
        catch {
        }

        $servicesByProcess = @{}
        foreach ($service in Get-CimInstance Win32_Service -Filter 'ProcessId > 0') {
            $processId = [int]$service.ProcessId
            if (-not $servicesByProcess.ContainsKey($processId)) {
                $servicesByProcess[$processId] = New-Object System.Collections.Generic.List[string]
            }

            $servicesByProcess[$processId].Add($service.Name)
        }

        $current = @{}
        foreach ($connection in Get-NetTCPConnection -State Listen -ErrorAction SilentlyContinue) {
            if ($connection.LocalAddress -like '127.*' -or $connection.LocalAddress -eq '::1') {
                continue
            }

            $processId = [int]$connection.OwningProcess
            $process = if ($processId -eq 4) { 'System' } else { (Get-Process -Id $processId -ErrorAction SilentlyContinue).ProcessName }
            if (-not $process) {
                $process = 'neznámý'
            }

            if ($process -eq 'svchost' -and $servicesByProcess.ContainsKey($processId)) {
                $process = "svchost($(($servicesByProcess[$processId] | Sort-Object) -join ','))"
            }

            # Dynamické porty (RPC apod.) se mění při každém startu
            $port = if ([int]$connection.LocalPort -ge $dynamicStart) { 'dynamický' } else { [string]$connection.LocalPort }
            $current["$process|$port"] = ''
        }

        Compare-Baseline -Category 'ListeningPorts' -Label 'PORTY' -Current $current -KeepMissing
    }

    Invoke-Check 'Sdílené složky' {
        $current = @{}
        foreach ($share in Get-SmbShare | Where-Object { -not $_.Special }) {
            $access = @(Get-SmbShareAccess -Name $share.Name -ErrorAction SilentlyContinue |
                ForEach-Object { "$($_.AccountName):$($_.AccessControlType):$($_.AccessRight)" } |
                Sort-Object) -join ', '

            $current[$share.Name] = "$($share.Path) | $access"
        }

        Compare-Baseline -Category 'Shares' -Label 'SDÍLENÍ' -Current $current
    }
}

function Test-FilePermissions {
    Invoke-Check 'Zapisovatelné programy služeb a naplánovaných úloh' {
        $files = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)

        foreach ($service in Get-CimInstance Win32_Service) {
            $path = Get-ExecutablePath $service.PathName
            if ($path) {
                [void]$files.Add($path)
            }
        }

        foreach ($task in Get-ScheduledTask) {
            foreach ($action in @($task.Actions)) {
                if ($action.Execute) {
                    $path = Get-ExecutablePath ('"' + $action.Execute.Trim().Trim('"') + '"')
                    if ($path) {
                        [void]$files.Add($path)
                    }
                }
            }
        }

        $directories = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
        foreach ($file in $files) {
            try {
                foreach ($weak in Get-WeakAccess $file $FILE_WRITE_MASK) {
                    Add-Finding 'PRÁVA' "Program $file (služba nebo naplánovaná úloha) může přepsat $weak – kdokoli přihlášený tak získá práva služby, často SYSTEM."
                }
            }
            catch {
                Write-Info "  Nelze přečíst oprávnění $($file): $($_.Exception.Message)"
            }

            [void]$directories.Add((Split-Path -Parent $file))
        }

        foreach ($directory in $directories) {
            try {
                foreach ($weak in Get-WeakAccess $directory $DIR_REPLACE_MASK -IsDirectory) {
                    Add-Finding 'PRÁVA' "V adresáři $directory (programy služeb nebo úloh) může $weak mazat a nahrazovat soubory – kdokoli přihlášený tak získá práva služby."
                }
            }
            catch {
                Write-Info "  Nelze přečíst oprávnění $($directory): $($_.Exception.Message)"
            }
        }

        Write-Info "  Zkontrolováno $($files.Count) programů v $($directories.Count) adresářích."
    }

    Invoke-Check 'Oprávnění adresáře NightlyShells' {
        # Skripty odsud běží v noci s právy Elsa JobLauncheru – zápis sem = spuštění kódu s jeho právy
        foreach ($directory in @($PSScriptRoot, $StateDirectory)) {
            if (-not (Test-Path -LiteralPath $directory)) {
                continue
            }

            foreach ($weak in Get-WeakAccess $directory ($DIR_ADD_MASK -bor $DIR_REPLACE_MASK) -IsDirectory) {
                Add-Finding 'PRÁVA' "Do adresáře $directory může zapisovat $weak – může tak podvrhnout noční skript nebo stav auditu."
            }

            foreach ($file in Get-ChildItem -LiteralPath $directory -File) {
                foreach ($weak in Get-WeakAccess $file.FullName $FILE_WRITE_MASK) {
                    Add-Finding 'PRÁVA' "Soubor $($file.FullName) může přepsat $weak."
                }
            }
        }

        $parent = Split-Path -Parent $PSScriptRoot
        if ($parent) {
            foreach ($weak in Get-WeakAccess $parent $DIR_REPLACE_MASK -IsDirectory) {
                Add-Finding 'PRÁVA' "V adresáři $parent může $weak mazat a přejmenovávat podadresáře – včetně adresáře s nočními skripty."
            }
        }
    }
}

function Test-Events {
    Invoke-Check 'Mazání protokolů událostí' {
        $since = $script:LastRunUtc.ToLocalTime()

        foreach ($query in @(@{ LogName = 'Security'; Id = 1102 }, @{ LogName = 'System'; Id = 104 })) {
            $events = @()
            try {
                $events = @(Get-WinEvent -FilterHashtable @{ LogName = $query.LogName; Id = $query.Id; StartTime = $since } -ErrorAction Stop)
            }
            catch {
                if ($_.FullyQualifiedErrorId -notlike 'NoMatchingEventsFound*') {
                    throw
                }
            }

            foreach ($logEvent in $events) {
                $xml = [xml]$logEvent.ToXml()
                $user = ($xml.SelectNodes("//*[local-name()='SubjectUserName']") | Select-Object -First 1).InnerText
                $domain = ($xml.SelectNodes("//*[local-name()='SubjectDomainName']") | Select-Object -First 1).InnerText
                $channel = ($xml.SelectNodes("//*[local-name()='Channel']") | Select-Object -Last 1).InnerText

                Add-Finding 'LOGY' "Protokol událostí '$channel' byl vymazán $($logEvent.TimeCreated.ToString('d.M. HH:mm')) uživatelem $domain\$user – útočníci tak zahlazují stopy."
            }
        }
    }
}

#endregion

try {
    if ([Environment]::Is64BitOperatingSystem -and -not [Environment]::Is64BitProcess) {
        [Console]::Error.WriteLine('[AUDIT] Skript běží v 32bit PowerShellu – registry a System32 jsou přesměrované a výsledky by nebyly správné.')
        exit 1
    }

    $principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        [Console]::Error.WriteLine("[AUDIT] Bezpečnostní audit vyžaduje práva administrátora, běží pod účtem $([Security.Principal.WindowsIdentity]::GetCurrent().Name).")
        exit 2
    }

    Write-Info "Bezpečnostní audit $env:COMPUTERNAME, $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')"

    Read-AuditState

    Test-Firewall
    Test-Defender
    Test-Updates
    Test-Hardening
    Test-Accounts
    Test-Persistence
    Test-Exposure
    Test-FilePermissions
    Test-Events

    Save-AuditState

    Write-Info ''
    Write-Info "Audit dokončen: nálezů $($script:FindingCount), potlačeno $($script:SuppressedCount)."
    exit 0
}
catch {
    $position = ($_.InvocationInfo.PositionMessage -replace '[\r\n]+', ' ')
    [Console]::Error.WriteLine("[AUDIT] Bezpečnostní audit selhal: $($_.Exception.Message) $position")
    exit 1
}
