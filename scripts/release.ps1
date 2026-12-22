param(
    [string]$Version = '0.1.0',
    [string]$PublishDir = 'artifacts/publish/win-x64',
    [string]$OutDir = 'artifacts/release',
    [switch]$SkipInstaller,
    [switch]$Publish,
    [string]$UpdateChannelConfig = '',
    [string]$SigningCertThumbprint = '',
    [string]$TimestampServer = '',
    [string]$NsisPath = ''
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
$PublishDir = if ([IO.Path]::IsPathRooted($PublishDir)) { [IO.Path]::GetFullPath($PublishDir) } else { [IO.Path]::GetFullPath((Join-Path $root $PublishDir)) }
$OutDir = if ([IO.Path]::IsPathRooted($OutDir)) { [IO.Path]::GetFullPath($OutDir) } else { [IO.Path]::GetFullPath((Join-Path $root $OutDir)) }

if ($Publish) {
    $publishArgs = @('publish', 'src/WinTask.Desktop/WinTask.Desktop.csproj', '-c', 'Release', '-r', 'win-x64', '-p:PublishAot=true', '-o', $PublishDir)
    if (-not [string]::IsNullOrWhiteSpace($UpdateChannelConfig)) {
        $configPath = if ([IO.Path]::IsPathRooted($UpdateChannelConfig)) { [IO.Path]::GetFullPath($UpdateChannelConfig) } else { [IO.Path]::GetFullPath((Join-Path $root $UpdateChannelConfig)) }
        if (-not (Test-Path $configPath)) { throw "Update channel config not found: $configPath" }
        $publishArgs += ("-p:WinTaskUpdateChannelConfig={0}" -f $configPath)
    }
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
$stage = Join-Path $OutDir ("wintask-{0}-win-x64" -f $Version)
if (Test-Path $stage) {
    Remove-Item -Path $stage -Recurse -Force
}
New-Item -ItemType Directory -Path $stage | Out-Null

# Release top-level assets: installer, portable ZIP, SHA256SUMS; remove legacy top-level attachments.
foreach ($legacy in @(("RELEASE-NOTES-{0}.md" -f $Version), 'THIRD-PARTY-NOTICES.md', ("wintask-{0}-sbom.cdx.json" -f $Version))) {
    $legacyPath = Join-Path $OutDir $legacy
    if (Test-Path $legacyPath) {
        Remove-Item -LiteralPath $legacyPath -Force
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

function Sign-ReleaseFile {
    param([string]$Path)
    if (-not $signingCertificate) { return }
    $params = @{
        FilePath      = $Path
        Certificate   = $signingCertificate
        HashAlgorithm = 'SHA256'
    }
    if (-not [string]::IsNullOrWhiteSpace($TimestampServer)) {
        $params.TimestampServer = $TimestampServer
    }
    $result = Set-AuthenticodeSignature @params
    if ($result.Status -ne 'Valid') {
        throw "Authenticode signature verification failed for ${Path}: $($result.Status) $($result.StatusMessage)"
    }
    Write-Output ("Signed: {0} (thumbprint {1})" -f $Path, $signingCertificate.Thumbprint)
}

Copy-Item -Path $exe -Destination (Join-Path $stage 'WinTask.exe') -Force
foreach ($doc in @('README.md', 'LICENSE', 'CHANGELOG.md')) {
    if (Test-Path $doc) {
        Copy-Item -Path $doc -Destination (Join-Path $stage $doc) -Force
    }
}
$releaseNotes = Join-Path $root (Join-Path 'docs' ("release-notes-{0}.md" -f $Version))
if (Test-Path $releaseNotes) {
    Copy-Item -Path $releaseNotes -Destination (Join-Path $stage 'RELEASE-NOTES.md') -Force
}
else {
    throw "Release notes not found: $releaseNotes"
}

Sign-ReleaseFile -Path (Join-Path $stage 'WinTask.exe')

& (Join-Path $PSScriptRoot 'generate-sbom.ps1') -Version $Version -OutDir $stage

# Archive the SBOM as a CI artifact (artifacts/release/sbom/); keep it out of the portable ZIP, installer, and Release assets.
$sbomName = "wintask-{0}-sbom.cdx.json" -f $Version
$stageSbom = Join-Path $stage $sbomName
if (-not (Test-Path $stageSbom)) {
    throw "SBOM not found: $stageSbom"
}
$sbomDir = Join-Path $OutDir 'sbom'
if (-not (Test-Path $sbomDir)) {
    New-Item -ItemType Directory -Path $sbomDir | Out-Null
}
Move-Item -Path $stageSbom -Destination (Join-Path $sbomDir $sbomName) -Force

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
    $makensis = $null
    if (-not [string]::IsNullOrWhiteSpace($NsisPath)) {
        $candidate = if ([IO.Path]::IsPathRooted($NsisPath)) { [IO.Path]::GetFullPath($NsisPath) } else { [IO.Path]::GetFullPath((Join-Path $root $NsisPath)) }
        if (Test-Path $candidate -PathType Container) {
            $candidate = Join-Path $candidate 'makensis.exe'
        }
        if (Test-Path $candidate) { $makensis = $candidate }
    }
    if (-not $makensis) {
        $command = Get-Command makensis -ErrorAction SilentlyContinue
        if ($command) { $makensis = $command.Source }
    }
    if ($makensis) {
        $setup = Join-Path $OutDir ("WinTask-{0}-setup.exe" -f $Version)
        $nsi = Join-Path $root 'packaging\wintask.nsi'
        $stageFull = [IO.Path]::GetFullPath($stage)
        $setupFull = [IO.Path]::GetFullPath($setup)
        $iconFull = [IO.Path]::GetFullPath((Join-Path $root 'assets\branding\wintask.ico'))
        & $makensis "/DVERSION=$Version" "/DPUBLISH_DIR=$stageFull" "/DOUT_FILE=$setupFull" "/DICON_FILE=$iconFull" $nsi
        if ($LASTEXITCODE -ne 0) {
            throw "NSIS build failed with exit code $LASTEXITCODE"
        }
        Sign-ReleaseFile -Path $setup
        Write-Output ("NSIS installer written: {0}" -f $setup)
    }
    else {
        Write-Warning 'makensis not found; skipping NSIS installer. Pass -NsisPath <dir|makensis.exe>, add makensis to PATH, or use the portable ZIP.'
    }
}

& (Join-Path $PSScriptRoot 'checksums.ps1') -Directory $OutDir -Output (Join-Path $OutDir 'SHA256SUMS.txt')

if (-not $signingCertificate) {
    Write-Warning 'Binaries are not Authenticode-signed. Pass -SigningCertThumbprint <EV certificate thumbprint> (and optionally -TimestampServer) for a release build.'
}
