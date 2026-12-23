param(
    [string]$Version = '0.3.0',
    [string]$PublishDir = 'artifacts/publish/win-x64',
    [string]$OutDir = 'artifacts/release',
    [switch]$Publish,
    [string]$SigningCertThumbprint = '',
    [string]$TimestampServer = ''
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
$PublishDir = if ([IO.Path]::IsPathRooted($PublishDir)) { [IO.Path]::GetFullPath($PublishDir) } else { [IO.Path]::GetFullPath((Join-Path $root $PublishDir)) }
$OutDir = if ([IO.Path]::IsPathRooted($OutDir)) { [IO.Path]::GetFullPath($OutDir) } else { [IO.Path]::GetFullPath((Join-Path $root $OutDir)) }

if ($Publish) {
    $publishArgs = @('publish', 'src/WinTask.Desktop/WinTask.Desktop.csproj', '-c', 'Release', '-r', 'win-x64', '-p:PublishAot=true', ("-p:Version={0}" -f $Version), '-o', $PublishDir)
    & dotnet @publishArgs
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed with exit code $LASTEXITCODE"
    }
}

$exe = Join-Path $PublishDir 'WinTask.exe'
if (-not (Test-Path $exe)) {
    throw "Published WinTask.exe not found: $exe. Run 'dotnet publish src/WinTask.Desktop -c Release -r win-x64 -p:PublishAot=true -o $PublishDir' first, or pass -Publish."
}

if (-not (Test-Path $OutDir)) {
    New-Item -ItemType Directory -Path $OutDir | Out-Null
}

# Single-file release: keep only WinTask.exe and SHA256SUMS.txt at the top level.
# Remove legacy packaging outputs from earlier versions of this script.
$legacy = @(
    'WinTask.exe',
    'SHA256SUMS.txt',
    ("WinTask-{0}-setup.exe" -f $Version),
    ("wintask-{0}-win-x64-portable.zip" -f $Version),
    ("RELEASE-NOTES-{0}.md" -f $Version),
    'THIRD-PARTY-NOTICES.md',
    ("wintask-{0}-sbom.cdx.json" -f $Version),
    ("wintask-{0}-win-x64" -f $Version)
)
foreach ($name in $legacy) {
    $path = Join-Path $OutDir $name
    if (Test-Path $path) {
        Remove-Item -LiteralPath $path -Recurse -Force
    }
}

$signingCertificate = $null
if (-not [string]::IsNullOrWhiteSpace($SigningCertThumbprint)) {
    $thumb = ($SigningCertThumbprint -replace '\s', '').ToUpperInvariant()
    foreach ($store in @('Cert:\CurrentUser\My', 'Cert:\LocalMachine\My')) {
        $candidate = Get-ChildItem -Path $store -ErrorAction SilentlyContinue | Where-Object { $_.Thumbprint -eq $thumb } | Select-Object -First 1
        if ($candidate) {
            $signingCertificate = $candidate
            break
        }
    }
    if (-not $signingCertificate) {
        throw "Signing certificate not found in CurrentUser\\My or LocalMachine\\My: $SigningCertThumbprint"
    }
    if (-not $signingCertificate.HasPrivateKey) {
        throw "Signing certificate has no private key: $SigningCertThumbprint"
    }
}

$releaseExe = Join-Path $OutDir 'WinTask.exe'
Copy-Item -Path $exe -Destination $releaseExe -Force

if ($signingCertificate) {
    $params = @{
        FilePath      = $releaseExe
        Certificate   = $signingCertificate
        HashAlgorithm = 'SHA256'
    }
    if (-not [string]::IsNullOrWhiteSpace($TimestampServer)) {
        $params.TimestampServer = $TimestampServer
    }
    $result = Set-AuthenticodeSignature @params
    if ($result.Status -ne 'Valid') {
        throw "Authenticode signature verification failed for ${releaseExe}: $($result.Status) $($result.StatusMessage)"
    }
    Write-Output ("Signed: {0} (thumbprint {1})" -f $releaseExe, $signingCertificate.Thumbprint)
}

# SBOM and third-party notices are archived as CI artifacts, not published as Release assets.
$sbomDir = Join-Path $OutDir 'sbom'
if (-not (Test-Path $sbomDir)) {
    New-Item -ItemType Directory -Path $sbomDir | Out-Null
}
& (Join-Path $PSScriptRoot 'generate-sbom.ps1') -Version $Version -OutDir $sbomDir

& (Join-Path $PSScriptRoot 'checksums.ps1') -Directory $OutDir -Output (Join-Path $OutDir 'SHA256SUMS.txt')

if (-not $signingCertificate) {
    Write-Warning 'Binaries are not Authenticode-signed. Pass -SigningCertThumbprint <EV certificate thumbprint> (and optionally -TimestampServer) for a release build.'
}
