param(
    [string]$Exe = 'artifacts/publish/win-x64/WinTask.exe',
    [string]$AppArgs = '--software',
    [int]$Runs = 5,
    [int]$WarmupRuns = 1,
    [int]$ProbeSeconds = 3,
    [string]$OutDir = 'artifacts/cold-start',
    [string]$ProbeExe = 'tests/WinTask.StartupProbe/bin/Release/net11.0/WinTask.StartupProbe.exe',
    [ValidateSet('Standby', 'Full')]
    [string]$PurgeMode = 'Standby',
    [int]$SettleMs = 2500
)

# Measures cold start (process start -> visible window) with a cold file cache.
# Run from an elevated PowerShell session. Before each run the standby list (and, in Full
# mode, all working sets) is purged; the probe is then launched at medium integrity through
# explorer.exe + wscript so the measured executable starts as a standard user, matching a
# normal desktop launch. Warm up once before the measured runs (AGENTS.md §9).
# Keep other workloads idle while measuring: a global standby purge also evicts other
# processes' pages, so concurrent activity adds disk contention noise.

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = New-Object Security.Principal.WindowsPrincipal($identity)
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'This script must run in an elevated PowerShell session (memory purge requires SeProfileSingleProcessPrivilege).'
}

$exePath = [IO.Path]::GetFullPath((Join-Path $root $Exe))
$probePath = [IO.Path]::GetFullPath((Join-Path $root $ProbeExe))
$outPath = [IO.Path]::GetFullPath((Join-Path $root $OutDir))
if (-not (Test-Path $exePath)) { throw "WinTask executable not found: $exePath" }
if (-not (Test-Path $probePath)) { throw "StartupProbe not found: $probePath. Build tests/WinTask.StartupProbe in Release first." }
if (-not (Test-Path $outPath)) { New-Item -ItemType Directory -Path $outPath | Out-Null }

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;

public static class WinTaskMemoryPurger
{
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct TokenPrivileges
    {
        public int Count;
        public long Luid;
        public int Attributes;
    }

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool LookupPrivilegeValue(string system, string name, out long luid);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool AdjustTokenPrivileges(IntPtr token, bool disableAll, ref TokenPrivileges state, int length, IntPtr previous, IntPtr returnLength);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("ntdll.dll")]
    private static extern int NtSetSystemInformation(int infoClass, ref int info, int length);

    private static void Enable(string privilege)
    {
        IntPtr token;
        if (!OpenProcessToken(GetCurrentProcess(), 0x28, out token)) { throw new InvalidOperationException("OpenProcessToken failed: " + Marshal.GetLastWin32Error()); }
        long luid;
        if (!LookupPrivilegeValue(null, privilege, out luid)) { throw new InvalidOperationException("LookupPrivilegeValue failed: " + Marshal.GetLastWin32Error()); }
        var state = new TokenPrivileges { Count = 1, Luid = luid, Attributes = 2 };
        if (!AdjustTokenPrivileges(token, false, ref state, 0, IntPtr.Zero, IntPtr.Zero)) { throw new InvalidOperationException("AdjustTokenPrivileges failed: " + Marshal.GetLastWin32Error()); }
    }

    public static void Purge(string mode)
    {
        Enable("SeProfileSingleProcessPrivilege");
        Enable("SeIncreaseQuotaPrivilege");
        const int SystemMemoryListInformation = 80;
        // 3 = flush modified list, 4 = purge standby list, 2 = empty working sets.
        int[] commands = mode == "Full" ? new int[] { 3, 4, 2 } : new int[] { 3, 4 };
        foreach (int command in commands)
        {
            int value = command;
            int status = NtSetSystemInformation(SystemMemoryListInformation, ref value, 4);
            if (status != 0) { throw new InvalidOperationException("NtSetSystemInformation(" + command + ") failed: 0x" + status.ToString("X8")); }
        }
    }
}
'@

function Quote-Arg([string]$value) {
    if ($value -match '[\s"]') { return '"' + ($value -replace '"', '\"') + '"' }
    return $value
}

$runsData = @()
$totalRuns = $WarmupRuns + $Runs
for ($run = 1; $run -le $totalRuns; $run++) {
    $isWarmup = $run -le $WarmupRuns
    $officialRun = $run - $WarmupRuns
    $label = if ($isWarmup) { "warmup-{0}" -f $run } else { "run-{0}" -f $officialRun }
    $runOut = Join-Path $outPath ($label + '.json')
    $doneFile = Join-Path $outPath ($label + '.done')
    $cmdFile = Join-Path $outPath ($label + '.cmd')
    $vbsFile = Join-Path $outPath ($label + '.vbs')
    foreach ($f in @($runOut, $doneFile, $cmdFile, $vbsFile)) { if (Test-Path $f) { Remove-Item -Path $f -Force } }

    $probeArgs = @('--exe', $exePath, '--runs', '1', '--probe-seconds', $ProbeSeconds)
    if (-not [string]::IsNullOrWhiteSpace($AppArgs)) { $probeArgs += @('--app-args', $AppArgs) }
    $probeArgs += @('--out', $runOut)
    $cmdLine = '"' + $probePath + '" ' + (($probeArgs | ForEach-Object { Quote-Arg $_ }) -join ' ')
    $cmdContent = "@echo off`r`n$cmdLine`r`nif exist `"$runOut`" (echo ok> `"$doneFile`") else (echo fail> `"$doneFile`")`r`n"
    Set-Content -Path $cmdFile -Value $cmdContent -Encoding ASCII
    $vbsContent = "Set sh = CreateObject(`"WScript.Shell`")`r`nsh.Run `"cmd.exe /c `"`"$cmdFile`"`"`", 0, True`r`n"
    Set-Content -Path $vbsFile -Value $vbsContent -Encoding ASCII

    [WinTaskMemoryPurger]::Purge($PurgeMode)
    Start-Sleep -Milliseconds $SettleMs

    Start-Process explorer.exe -ArgumentList ('"' + $vbsFile + '"')
    $deadline = (Get-Date).AddSeconds(60)
    while ((Get-Date) -lt $deadline -and -not (Test-Path $doneFile)) {
        Start-Sleep -Milliseconds 50
    }
    if (-not (Test-Path $doneFile)) { throw "Run $run timed out waiting for probe output: $runOut" }
    if (-not (Test-Path $runOut)) { throw "Run $run produced no probe output: $runOut" }

    $data = Get-Content -Path $runOut -Raw | ConvertFrom-Json
    $first = $data.runs[0]
    if ($isWarmup) {
        Write-Output ("warmup {0}: windowReady={1:0.0}ms mainToReady={2:0.0}ms" -f $run, $first.windowReadyMs, $first.mainToReadyMs)
        continue
    }
    $runsData += [pscustomobject]@{
        run = $officialRun
        windowReadyMs = [double]$first.windowReadyMs
        inputIdleMs = [double]$first.inputIdleMs
        mainToReadyMs = [double]$first.mainToReadyMs
        uiTickP95Ms = [double]$first.uiTickP95Ms
        workingSetMb = [double]$first.workingSetMb
        privateMb = [double]$first.privateMb
    }
    Write-Output ("cold run {0}: windowReady={1:0.0}ms inputIdle={2:0.0}ms mainToReady={3:0.0}ms uiTickP95={4:0.00}ms" -f $officialRun, $first.windowReadyMs, $first.inputIdleMs, $first.mainToReadyMs, $first.uiTickP95Ms)
}

$values = @($runsData | ForEach-Object { $_.windowReadyMs } | Sort-Object)
$index = [Math]::Ceiling($values.Count * 0.95) - 1
$p95 = $values[[Math]::Max(0, [Math]::Min($index, $values.Count - 1))]
$average = ($runsData | Measure-Object -Property windowReadyMs -Average).Average
$summary = [pscustomobject]@{
    exe = $exePath
    appArgs = $AppArgs
    purgeMode = $PurgeMode
    warmupRuns = $WarmupRuns
    settleMs = $SettleMs
    method = 'NtSetSystemInformation purge (Standby = flush modified + purge standby; Full also empties working sets), settle wait, then probe launched at medium integrity via explorer/wscript'
    runs = $runsData
    averageWindowReadyMs = [Math]::Round($average, 2)
    p95WindowReadyMs = [Math]::Round($p95, 2)
    maxWindowReadyMs = [Math]::Round(($values | Measure-Object -Maximum).Maximum, 2)
}
$summaryPath = Join-Path $outPath 'summary.json'
$summary | ConvertTo-Json -Depth 5 | Set-Content -Path $summaryPath -Encoding UTF8
Write-Output ("cold start (windowReady): avg={0:0.00}ms p95={1:0.00}ms max={2:0.00}ms" -f $summary.averageWindowReadyMs, $summary.p95WindowReadyMs, $summary.maxWindowReadyMs)
Write-Output ("summary written: {0}" -f $summaryPath)
