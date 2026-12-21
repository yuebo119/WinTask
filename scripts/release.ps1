param(
    [string]$Version = '0.1.0',
    [string]$PublishDir = 'artifacts/publish/win-x64',
    [string]$OutDir = 'artifacts/release',
    [switch]$SkipInstaller
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

$exe = Join-Path $PublishDir 'WinTask.exe'
if (-not (Test-Path $exe)) {
    throw "Published WinTask.exe not found: $exe. Run 'dotnet publish src/WinTask.Desktop -c Release -r win-x64 -p:PublishAot=true -o $PublishDir' first."
}

if (-not (Test-Path $OutDir)) {
    New-Item -ItemType Directory -Path $OutDir | Out-Null
}
$stage = Join-Path $OutDir ("wintask-{0}-win-x64" -f $Version)
if (-not (Test-Path $stage)) {
    New-Item -ItemType Directory -Path $stage | Out-Null
}

Copy-Item -Path $exe -Destination (Join-Path $stage 'WinTask.exe') -Force
foreach ($doc in @('README.md', 'LICENSE', 'CHANGELOG.md')) {
    if (Test-Path $doc) {
        Copy-Item -Path $doc -Destination (Join-Path $stage $doc) -Force
    }
}

& (Join-Path $PSScriptRoot 'generate-sbom.ps1') -Version $Version -OutDir $stage

$zip = Join-Path $OutDir ("wintask-{0}-win-x64-portable.zip" -f $Version)
$zipped = $false
for ($attempt = 1; $attempt -le 5 -and -not $zipped; $attempt++) {
    try {
        Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip -Force
        $zipped = $true
    }
    catch {
        if ($attempt -eq 5) { throw }
        Start-Sleep -Milliseconds 400
    }
}
Write-Output ("Portable ZIP written: {0}" -f $zip)

if (-not $SkipInstaller) {
    $makensis = Get-Command makensis -ErrorAction SilentlyContinue
    if ($makensis) {
        $setup = Join-Path $OutDir ("WinTask-{0}-setup.exe" -f $Version)
        $nsi = Join-Path $root 'packaging\wintask.nsi'
        & $makensis.Source "/DVERSION=$Version" "/DPUBLISH_DIR=$stage" "/DOUT_FILE=$setup" $nsi
        if ($LASTEXITCODE -ne 0) {
            throw "NSIS build failed with exit code $LASTEXITCODE"
        }
        Write-Output ("NSIS installer written: {0}" -f $setup)
    }
    else {
        Write-Warning 'makensis not found; skipping NSIS installer. Install NSIS (makensis) and re-run, or use the portable ZIP.'
    }
}

& (Join-Path $PSScriptRoot 'checksums.ps1') -Directory $OutDir -Output (Join-Path $OutDir 'SHA256SUMS.txt')
