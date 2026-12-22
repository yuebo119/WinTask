param(
    [double]$Hours = 72,
    [int]$DurationSeconds = 0,
    [int]$IntervalSeconds = 10,
    [string]$ExePath = 'artifacts/publish/win-x64/WinTask.exe',
    [string]$OutDir = 'artifacts/soak'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
if (-not [IO.Path]::IsPathRooted($ExePath)) {
    $ExePath = Join-Path $root $ExePath
}
if (-not (Test-Path $ExePath)) {
    throw "WinTask executable not found: $ExePath (run scripts/release.ps1 -Publish first)"
}
if (-not (Test-Path $OutDir)) {
    New-Item -ItemType Directory -Path $OutDir | Out-Null
}
$OutDir = [IO.Path]::GetFullPath((Join-Path $root $OutDir))
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$csvPath = Join-Path $OutDir ("soak-{0}.csv" -f $stamp)
$summaryPath = Join-Path $OutDir ("soak-{0}.txt" -f $stamp)

$totalSeconds = if ($DurationSeconds -gt 0) { $DurationSeconds } else { [int]($Hours * 3600) }
$started = Get-Date
$deadline = $started.AddSeconds($totalSeconds)
$process = Start-Process -FilePath $ExePath -ArgumentList '--background' -PassThru
if ($null -eq $process) {
    throw 'Unable to start WinTask for soak'
}

"timestamp,elapsedSeconds,workingSetBytes,privateBytes,handleCount,threads" | Set-Content -Path $csvPath -Encoding UTF8
$first = $null
$last = $null
$exitReason = 'completed'

try {
    while ((Get-Date) -lt $deadline) {
        Start-Sleep -Seconds ([Math]::Max(1, $IntervalSeconds))
        $live = Get-Process -Id $process.Id -ErrorAction SilentlyContinue
        if ($null -eq $live) {
            $exitReason = 'process-exited'
            break
        }
        $sample = [pscustomobject]@{
            Timestamp = (Get-Date).ToString('o')
            ElapsedSeconds = [Math]::Round(((Get-Date) - $started).TotalSeconds, 1)
            WorkingSetBytes = $live.WorkingSet64
            PrivateBytes = $live.PrivateMemorySize64
            HandleCount = $live.HandleCount
            Threads = $live.Threads.Count
        }
        if ($null -eq $first) { $first = $sample }
        $last = $sample
        Add-Content -Path $csvPath -Encoding UTF8 -Value ("{0},{1},{2},{3},{4},{5}" -f $sample.Timestamp, $sample.ElapsedSeconds, $sample.WorkingSetBytes, $sample.PrivateBytes, $sample.HandleCount, $sample.Threads)
    }
}
finally {
    $stillRunning = Get-Process -Id $process.Id -ErrorAction SilentlyContinue
    if ($null -ne $stillRunning) {
        Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue
    }
}

$summary = New-Object System.Collections.Generic.List[string]
$summary.Add(("started={0}" -f $started.ToString('o')))
$summary.Add(("durationSeconds={0}" -f [Math]::Round(((Get-Date) - $started).TotalSeconds, 1)))
$summary.Add(("reason={0}" -f $exitReason))
if ($null -ne $first -and $null -ne $last) {
    $summary.Add(("workingSetStart={0}" -f $first.WorkingSetBytes))
    $summary.Add(("workingSetEnd={0}" -f $last.WorkingSetBytes))
    $summary.Add(("privateStart={0}" -f $first.PrivateBytes))
    $summary.Add(("privateEnd={0}" -f $last.PrivateBytes))
    $summary.Add(("handlesStart={0}" -f $first.HandleCount))
    $summary.Add(("handlesEnd={0}" -f $last.HandleCount))
}
$summary.Add(("csv={0}" -f $csvPath))
$summary | Set-Content -Path $summaryPath -Encoding UTF8
$summary | ForEach-Object { Write-Output $_ }
if ($exitReason -ne 'completed') {
    exit 1
}
