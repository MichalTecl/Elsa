#requires -Version 5.1
<#
.SYNOPSIS
Records SQL waits and local process metrics independently of IIS.
.DESCRIPTION
Run on the IIS/SQL host using Windows authentication with VIEW SERVER STATE
(SQL Server 2022+: VIEW SERVER PERFORMANCE STATE). No SQL configuration changes.
Keep running during business hours; Ctrl+C stops it. Files contain SQL text.
Copy the output folder after a complaint, with the approximate incident time.
Samples are not a trace: requests shorter than the interval can be missed.
CPU seconds are cumulative per PID/start time; compare consecutive samples.
Each file is at most approximately 10 MiB plus one sample. Only this script's
elsa-perf-*.jsonl files in OutputDirectory are rotated (50 files / 7 days).
.EXAMPLE
.\Watch-ElsaPerformance.ps1 -SqlServer 'localhost' -OutputDirectory 'C:\Elsa\Log\Performance'
.EXAMPLE
.\Watch-ElsaPerformance.ps1 -SqlServer 'localhost\SQLEXPRESS' -Samples 3 -OutputDirectory 'C:\Elsa\Log\PerformanceTest'
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$SqlServer,
    [string]$OutputDirectory = 'C:\Elsa\Log\Performance',
    [ValidateRange(1, 60)][int]$IntervalSeconds = 2,
    [ValidateRange(0, 2147483647)][int]$Samples = 0,
    [ValidateRange(1, 30)][int]$RetentionDays = 7,
    [ValidateRange(2, 500)][int]$MaxFiles = 50
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Data

$query = @'
SET NOCOUNT ON;
SELECT TOP (100)
    s.session_id, s.status AS session_status, s.host_name, s.host_process_id,
    s.program_name, s.open_transaction_count,
    s.last_request_start_time, s.last_request_end_time,
    r.status AS request_status, DB_NAME(r.database_id) AS database_name,
    r.total_elapsed_time AS elapsed_ms, r.cpu_time AS cpu_ms,
    r.logical_reads, r.reads, r.writes, r.wait_type, r.wait_time AS wait_ms,
    r.wait_resource, r.blocking_session_id,
    b.host_process_id AS blocker_pid, b.program_name AS blocker_program,
    b.status AS blocker_status, b.open_transaction_count AS blocker_transactions,
    LEFT(txt.text, 8000) AS batch_text,
    LEFT(bt.text, 8000) AS blocker_last_batch
FROM sys.dm_exec_sessions s
LEFT JOIN sys.dm_exec_requests r ON r.session_id = s.session_id
LEFT JOIN sys.dm_exec_connections c ON c.session_id = s.session_id
    AND (r.connection_id IS NULL OR c.connection_id = r.connection_id)
LEFT JOIN sys.dm_exec_sessions b ON b.session_id = r.blocking_session_id
OUTER APPLY (SELECT TOP (1) most_recent_sql_handle
    FROM sys.dm_exec_connections WHERE session_id = b.session_id
    ORDER BY connect_time DESC) bc
OUTER APPLY sys.dm_exec_sql_text(COALESCE(r.sql_handle, c.most_recent_sql_handle)) txt
OUTER APPLY sys.dm_exec_sql_text(bc.most_recent_sql_handle) bt
WHERE s.is_user_process = 1 AND s.session_id <> @@SPID
    AND (r.total_elapsed_time >= 1000 OR r.blocking_session_id <> 0
         OR s.open_transaction_count > 0)
ORDER BY CASE WHEN r.blocking_session_id > 0 THEN 0 ELSE 1 END,
         r.total_elapsed_time DESC, s.session_id;
'@
$builder = New-Object System.Data.SqlClient.SqlConnectionStringBuilder
$builder['Data Source'] = $SqlServer
$builder['Initial Catalog'] = 'master'
$builder['Integrated Security'] = $true
$builder['Application Name'] = 'Elsa performance recorder'
$builder['Connect Timeout'] = 3
$builder['Enlist'] = $false
$builder['Max Pool Size'] = 1

function Read-SqlRows([string]$Sql) {
    $connection = New-Object System.Data.SqlClient.SqlConnection $builder.ConnectionString
    try {
        $connection.Open()
        $command = $connection.CreateCommand()
        try {
            $command.CommandTimeout = 3
            $command.CommandText = $Sql
            $reader = $command.ExecuteReader()
            try {
                while ($reader.Read()) {
                    $row = [ordered]@{}
                    for ($column = 0; $column -lt $reader.FieldCount; $column++) {
                        $row[$reader.GetName($column)] = if ($reader.IsDBNull($column)) { $null } else { $reader.GetValue($column) }
                    }
                    [pscustomobject]$row
                }
            } finally { $reader.Dispose() }
        } finally { $command.Dispose() }
    } finally { $connection.Dispose() }
}

# Fail visibly rather than silently recording only the recorder's own session.
$permission = @(Read-SqlRows @'
SELECT CASE WHEN IS_SRVROLEMEMBER('sysadmin') = 1 THEN 1
    WHEN CONVERT(int, SERVERPROPERTY('ProductMajorVersion')) >= 16
        THEN HAS_PERMS_BY_NAME(NULL, NULL, 'VIEW SERVER PERFORMANCE STATE')
    ELSE HAS_PERMS_BY_NAME(NULL, NULL, 'VIEW SERVER STATE') END AS allowed;
'@)
if ($permission.Count -ne 1 -or $permission[0].allowed -ne 1) {
    throw 'The current Windows account needs permission to view server-wide SQL performance state.'
}

$directory = [System.IO.Directory]::CreateDirectory($OutputDirectory).FullName
$runId = [Guid]::NewGuid().ToString('N')
$utf8 = New-Object System.Text.UTF8Encoding $false
$part = 0
$count = 0
$outputPath = $null
$nextCleanup = [DateTime]::MinValue
Write-Host "Recording to $directory. Stop with Ctrl+C. SQL samples are limited to 100 rows and 8000 characters per SQL text."
while ($Samples -eq 0 -or $count -lt $Samples) {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $record = [ordered]@{ capturedAt = [DateTimeOffset]::Now.ToString('O'); machine = $env:COMPUTERNAME; processes = @(); sql = @(); errors = @() }
    foreach ($process in @(Get-Process -Name w3wp,sqlservr,Elsa.JobLauncher,wkhtmltopdf -ErrorAction SilentlyContinue)) {
        try {
            $record.processes += [ordered]@{
                name = $process.ProcessName; pid = $process.Id
                startedAt = $process.StartTime.ToUniversalTime().ToString('O')
                cpuSeconds = $process.TotalProcessorTime.TotalSeconds
                privateBytes = $process.PrivateMemorySize64; workingSetBytes = $process.WorkingSet64
                threads = $process.Threads.Count; handles = $process.HandleCount
            }
        } catch { $record.errors += "Process metrics unavailable for PID $($process.Id): $($_.Exception.Message)" }
        finally { $process.Dispose() }
    }
    try { $record.sql = @(Read-SqlRows $query) }
    catch { $record.errors += "SQL sample failed: $($_.Exception.Message)" }
    $record.collectionMs = $watch.ElapsedMilliseconds
    if (!$outputPath -or (Get-Item -LiteralPath $outputPath).Length -ge 10MB) {
        $part++
        $outputPath = Join-Path $directory ("elsa-perf-{0}-{1}-{2:D5}.jsonl" -f [DateTime]::UtcNow.ToString('yyyyMMddTHHmmss'), $runId, $part)
    }
    [System.IO.File]::AppendAllText($outputPath, (($record | ConvertTo-Json -Depth 8 -Compress) + "`r`n"), $utf8)
    if ([DateTime]::UtcNow -ge $nextCleanup) {
        $files = @(Get-ChildItem -LiteralPath $directory -Filter 'elsa-perf-*.jsonl' -File | Sort-Object LastWriteTimeUtc -Descending)
        for ($index = 0; $index -lt $files.Count; $index++) {
            $file = $files[$index]
            if ($file.FullName -eq $outputPath) { continue }
            if ($index -ge $MaxFiles -or $file.LastWriteTimeUtc -lt [DateTime]::UtcNow.AddDays(-$RetentionDays)) {
                # Only individual owned files directly inside the verified output directory.
                if ($file.Directory.FullName -ne $directory) { throw 'Unexpected retention path.' }
                Remove-Item -LiteralPath $file.FullName
            }
        }
        $nextCleanup = [DateTime]::UtcNow.AddMinutes(1)
    }
    $count++
    if ($Samples -ne 0 -and $count -ge $Samples) { break }
    $remainingMs = [int][Math]::Max(100, $IntervalSeconds * 1000 - $watch.ElapsedMilliseconds)
    Start-Sleep -Milliseconds $remainingMs
}
