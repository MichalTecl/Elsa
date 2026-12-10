<#
.SYNOPSIS
    Noční kontrola volného místa na lokálních discích pro Elsa NightlyShells.

.DESCRIPTION
    Hlásí (jeden řádek na stderr = mail z NightlyShells):
      - svazek, na kterém je málo místa: méně než MinFreePercent % kapacity, nejvýš však MaxThresholdGB
        (u velkých disků nemá smysl hlídat 10 % z několika TB) a nejméně MinFreeGB,
      - svazek, který se při současném tempu zaplní do ForecastDays dní (podle historie za posledních
        TrendWindowDays dní, nutná alespoň 3denní historie).

    Kontrolují se pevné lokální svazky včetně svazků připojených do složky (bez písmene jednotky).
    Historie měření je ve State\DiskSpace.state.json vedle skriptu.

    Návratový kód: 0 = kontrola proběhla (nálezy jsou na stderr), 1 = kontrola selhala.
#>
[CmdletBinding()]
param(
    [string]$StateDirectory = (Join-Path $PSScriptRoot 'State'),
    [double]$MinFreePercent = 10,
    [double]$MinFreeGB = 5,
    [double]$MaxThresholdGB = 50,
    [int]$ForecastDays = 7,
    [int]$TrendWindowDays = 7
)

$ErrorActionPreference = 'Stop'

$GB = 1GB
$stateFile = Join-Path $StateDirectory 'DiskSpace.state.json'
$nowUtc = [DateTime]::UtcNow
$findings = 0

function Write-Finding([string]$Message) {
    $script:findings++
    [Console]::Error.WriteLine("[DISK] $Message")
}

function Format-GB([double]$Bytes) {
    return ('{0:N1} GB' -f ($Bytes / $GB))
}

try {
    # Historie: { "C:\\": [ { "t": "2026-12-10T01:00:00Z", "free": 123 }, ... ] }
    $history = @{}
    if (Test-Path -LiteralPath $stateFile) {
        try {
            $saved = Get-Content -LiteralPath $stateFile -Raw -Encoding UTF8 | ConvertFrom-Json
            foreach ($volume in $saved.PSObject.Properties) {
                $samples = New-Object System.Collections.Generic.List[object]
                foreach ($sample in @($volume.Value)) {
                    $time = if ($sample.t -is [DateTime]) { $sample.t.ToUniversalTime() } else {
                        [DateTime]::Parse([string]$sample.t, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime()
                    }

                    $samples.Add([pscustomobject]@{ t = $time; free = [double]$sample.free })
                }

                $history[$volume.Name] = $samples
            }
        }
        catch {
            [Console]::Out.WriteLine("Historii nelze načíst, začíná se znovu: $($_.Exception.Message)")
            $history = @{}
        }
    }

    # DriveType 3 = pevný lokální disk; vynechají se systémové oddíly bez písmene a bez přípojného bodu
    $volumes = @(Get-CimInstance Win32_Volume -Filter 'DriveType = 3' |
        Where-Object { $_.Capacity -gt 0 -and $_.Name -notlike '\\?\Volume*' })

    foreach ($volume in $volumes) {
        $name = $volume.Name
        $label = if ($volume.Label) { "$name ($($volume.Label))" } else { $name }
        $capacity = [double]$volume.Capacity
        $free = [double]$volume.FreeSpace
        $freePercent = 100 * $free / $capacity

        $threshold = [Math]::Max($MinFreeGB * $GB, [Math]::Min($capacity * $MinFreePercent / 100, $MaxThresholdGB * $GB))

        [Console]::Out.WriteLine(('{0}: volno {1} z {2} ({3:N1} %), limit {4}' -f $label, (Format-GB $free), (Format-GB $capacity), $freePercent, (Format-GB $threshold)))

        if ($free -lt $threshold) {
            Write-Finding ('Na {0} zbývá jen {1} ({2:N1} %) z {3}, limit je {4}.' -f $label, (Format-GB $free), $freePercent, (Format-GB $capacity), (Format-GB $threshold))
        }

        if (-not $history.ContainsKey($name)) {
            $history[$name] = New-Object System.Collections.Generic.List[object]
        }

        $samples = $history[$name]
        $samples.Add([pscustomobject]@{ t = $nowUtc; free = $free })

        # Ponechá se jen historie potřebná pro trend
        $kept = @($samples | Where-Object { $_.t -ge $nowUtc.AddDays(-($TrendWindowDays + 1)) } | Sort-Object t)
        $history[$name] = $kept

        # Trend: úbytek mezi nejstarším měřením v okně a současností
        $oldest = $kept | Select-Object -First 1
        $spanDays = ($nowUtc - $oldest.t).TotalDays
        if ($spanDays -ge 3 -and $free -ge $threshold) {
            $dailyLoss = ($oldest.free - $free) / $spanDays
            if ($dailyLoss -gt 0) {
                $daysLeft = $free / $dailyLoss
                if ($daysLeft -lt $ForecastDays) {
                    Write-Finding ('{0} se zaplňuje o {1} denně, při tomto tempu dojde místo za {2:N0} dní (volno {3}).' -f $label, (Format-GB $dailyLoss), $daysLeft, (Format-GB $free))
                }
            }
        }
    }

    if (-not (Test-Path -LiteralPath $StateDirectory)) {
        New-Item -ItemType Directory -Path $StateDirectory | Out-Null
    }

    $out = [ordered]@{}
    foreach ($key in $history.Keys) {
        $out[$key] = @($history[$key] | ForEach-Object { [ordered]@{ t = $_.t.ToString('o'); free = $_.free } })
    }

    $tmp = "$stateFile.tmp"
    [IO.File]::WriteAllText($tmp, ($out | ConvertTo-Json -Depth 4), (New-Object Text.UTF8Encoding $false))
    if (Test-Path -LiteralPath $stateFile) {
        [IO.File]::Replace($tmp, $stateFile, $null)
    }
    else {
        [IO.File]::Move($tmp, $stateFile)
    }

    [Console]::Out.WriteLine("Kontrola dokončena, nálezů: $findings")
    exit 0
}
catch {
    $position = ($_.InvocationInfo.PositionMessage -replace '[\r\n]+', ' ')
    [Console]::Error.WriteLine("[DISK] Kontrola místa na disku selhala: $($_.Exception.Message) $position")
    exit 1
}
