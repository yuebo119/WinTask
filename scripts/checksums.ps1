param(
    [Parameter(Mandatory = $true)]
    [string]$Directory,
    [string]$Output = ''
)

$ErrorActionPreference = 'Stop'
if (-not (Test-Path $Directory)) {
    throw "Directory not found: $Directory"
}

$files = Get-ChildItem -Path $Directory -File | Where-Object { $_.Name -ne 'SHA256SUMS.txt' } | Sort-Object Name
$lines = foreach ($file in $files) {
    $hash = (Get-FileHash -Path $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $($file.Name)"
}

$text = (($lines -join "`n") + "`n")
if ($Output) {
    Set-Content -Path $Output -Value $text -Encoding ASCII -NoNewline
    Write-Output ("SHA-256 checksums written: {0} ({1} files)" -f $Output, $files.Count)
}
else {
    Write-Output $text
}
