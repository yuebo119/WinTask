#Requires -Version 7.0
param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('GenerateKey', 'WriteConfig', 'SignManifest')]
    [string]$Action,
    [string]$OutDir = 'local/keys',
    [string]$KeyId = 'wintask-release-2026',
    [string]$ManifestUrl = '',
    [string]$PublicKeyFile = '',
    [string]$PrivateKeyFile = '',
    [string]$Version = '',
    [string]$PackageUrl = '',
    [string]$PackageSha256 = '',
    [string]$MinVersion = '0.1.0',
    [string]$SignedAt = '',
    [string]$OutFile = '',
    [string[]]$RevokedKeyIds = @()
)

# Release-time update channel helpers (ECDSA P-256/SHA-256, DER signature, HTTPS-only).
# Requires PowerShell 7+ for PEM export/import. Private keys stay under local/ (gitignored)
# and must never be committed or embedded in the application.

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)

function Resolve-RepoPath([string]$path) {
    if ([IO.Path]::IsPathRooted($path)) { return [IO.Path]::GetFullPath($path) }
    return [IO.Path]::GetFullPath((Join-Path $root $path))
}

function New-P256Key() {
    $curve = [System.Security.Cryptography.ECCurve+NamedCurves]::nistP256
    return [System.Security.Cryptography.ECDsa]::Create($curve)
}

switch ($Action) {
    'GenerateKey' {
        if (-not (Test-Path $OutDir)) { New-Item -ItemType Directory -Path $OutDir | Out-Null }
        $privatePath = Join-Path $OutDir ("update-private-{0}.pem" -f $KeyId)
        $publicPath = Join-Path $OutDir ("update-public-{0}.pem" -f $KeyId)
        if ((Test-Path $privatePath) -or (Test-Path $publicPath)) {
            throw "Key files already exist: $privatePath / $publicPath. Move or delete them before generating a new key."
        }
        $ecdsa = New-P256Key
        try {
            $privatePem = $ecdsa.ExportPkcs8PrivateKeyPem()
            $publicPem = $ecdsa.ExportSubjectPublicKeyInfoPem()
        }
        finally {
            $ecdsa.Dispose()
        }
        [System.IO.File]::WriteAllText($privatePath, $privatePem + "`n", $utf8NoBom)
        [System.IO.File]::WriteAllText($publicPath, $publicPem + "`n", $utf8NoBom)
        Write-Output ("Private key written (keep offline, never commit): {0}" -f $privatePath)
        Write-Output ("Public key written: {0}" -f $publicPath)
    }

    'WriteConfig' {
        if ([string]::IsNullOrWhiteSpace($ManifestUrl) -or $ManifestUrl -notmatch '^https://') {
            throw 'ManifestUrl must be an absolute https:// URL.'
        }
        if ([string]::IsNullOrWhiteSpace($PublicKeyFile)) { throw 'PublicKeyFile is required.' }
        $publicPath = Resolve-RepoPath $PublicKeyFile
        if (-not (Test-Path $publicPath)) { throw "Public key not found: $publicPath" }
        if ([string]::IsNullOrWhiteSpace($OutFile)) { $OutFile = Join-Path 'local' ("update-channel-{0}.json" -f $KeyId) }
        $outPath = Resolve-RepoPath $OutFile
        $outDir = Split-Path -Parent $outPath
        if ($outDir -and -not (Test-Path $outDir)) { New-Item -ItemType Directory -Path $outDir | Out-Null }
        $config = [ordered]@{
            manifestUrl   = $ManifestUrl
            keyId         = $KeyId
            publicKeyPem  = ((Get-Content -Path $publicPath -Raw).Trim() + "`n")
            revokedKeyIds = @($RevokedKeyIds)
        }
        [System.IO.File]::WriteAllText($outPath, ($config | ConvertTo-Json -Depth 5), $utf8NoBom)
        Write-Output ("Update channel config written: {0}" -f $outPath)
        Write-Output ("Embed at publish time with: dotnet publish src/WinTask.Desktop -c Release -r win-x64 -p:PublishAot=true -p:WinTaskUpdateChannelConfig={0}" -f $outPath)
    }

    'SignManifest' {
        if ([string]::IsNullOrWhiteSpace($PrivateKeyFile)) { throw 'PrivateKeyFile is required.' }
        if ([string]::IsNullOrWhiteSpace($Version)) { throw 'Version is required.' }
        if ($PackageUrl -notmatch '^https://') { throw 'PackageUrl must be an absolute https:// URL.' }
        if ($PackageSha256 -notmatch '^[0-9a-fA-F]{64}$') { throw 'PackageSha256 must be 64 hex characters.' }
        if ([string]::IsNullOrWhiteSpace($SignedAt)) { $SignedAt = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ') }
        $keyPath = Resolve-RepoPath $PrivateKeyFile
        if (-not (Test-Path $keyPath)) { throw "Private key not found: $keyPath" }
        $payload = "{0}`n{1}`n{2}`n{3}`n{4}`n{5}`n{6}" -f 1, $Version, $PackageUrl, $PackageSha256.ToLowerInvariant(), $MinVersion, $SignedAt, $KeyId
        $ecdsa = New-P256Key
        try {
            $ecdsa.ImportFromPem((Get-Content -Path $keyPath -Raw))
            $signature = $ecdsa.SignData(
                [System.Text.Encoding]::UTF8.GetBytes($payload),
                [System.Security.Cryptography.HashAlgorithmName]::SHA256,
                [System.Security.Cryptography.DSASignatureFormat]::Rfc3279DerSequence)
            $verified = $ecdsa.VerifyData(
                [System.Text.Encoding]::UTF8.GetBytes($payload),
                $signature,
                [System.Security.Cryptography.HashAlgorithmName]::SHA256,
                [System.Security.Cryptography.DSASignatureFormat]::Rfc3279DerSequence)
            if (-not $verified) { throw 'Self-verification of the ECDSA signature failed.' }
        }
        finally {
            $ecdsa.Dispose()
        }
        if ([string]::IsNullOrWhiteSpace($OutFile)) { $OutFile = Join-Path 'local' ("update-manifest-{0}.json" -f $Version) }
        $outPath = Resolve-RepoPath $OutFile
        $outDir = Split-Path -Parent $outPath
        if ($outDir -and -not (Test-Path $outDir)) { New-Item -ItemType Directory -Path $outDir | Out-Null }
        $manifest = [ordered]@{
            schemaVersion = 1
            version       = $Version
            url           = $PackageUrl
            sha256        = $PackageSha256.ToLowerInvariant()
            minVersion    = $MinVersion
            signedAt      = $SignedAt
            keyId         = $KeyId
            signature     = [Convert]::ToBase64String($signature)
        }
        [System.IO.File]::WriteAllText($outPath, ($manifest | ConvertTo-Json -Depth 5), $utf8NoBom)
        Write-Output ("Signed update manifest written: {0}" -f $outPath)
    }
}
