param(
    [string]$Version = '0.3.0',
    [string]$Project = 'src/WinTask.Desktop/WinTask.Desktop.csproj',
    [string]$OutDir = 'artifacts/release'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
$OutDir = if ([IO.Path]::IsPathRooted($OutDir)) { [IO.Path]::GetFullPath($OutDir) } else { [IO.Path]::GetFullPath((Join-Path $root $OutDir)) }
if (-not (Test-Path $OutDir)) {
    New-Item -ItemType Directory -Path $OutDir | Out-Null
}

$lockPath = Join-Path (Split-Path -Parent $Project) 'packages.lock.json'
if (-not (Test-Path $lockPath)) {
    throw "packages.lock.json not found: $lockPath"
}

$lock = Get-Content -Path $lockPath -Raw -Encoding UTF8 | ConvertFrom-Json
$deps = @{}
$types = @{}
foreach ($tfm in $lock.dependencies.PSObject.Properties) {
    if ($tfm.Name -like '*/*') { continue }
    foreach ($package in $tfm.Value.PSObject.Properties) {
        $info = $package.Value
        if ($info.type -eq 'Project') { continue }
        if (-not $deps.ContainsKey($package.Name)) {
            $deps[$package.Name] = [string]$info.resolved
            $types[$package.Name] = [string]$info.type
        }
    }
}

function Get-PackageMetadata {
    param([string]$Name, [string]$PkgVersion)
    $license = ''
    $projectUrl = ''
    $packageRoot = Join-Path $env:USERPROFILE ('.nuget\packages\' + $Name.ToLowerInvariant())
    $dir = Join-Path $packageRoot $PkgVersion
    if (-not (Test-Path $dir)) {
        $dir = Join-Path $packageRoot $PkgVersion.ToLowerInvariant()
    }

    if (Test-Path $dir) {
        $nuspec = Get-ChildItem -Path $dir -Filter '*.nuspec' -File | Select-Object -First 1
        if ($nuspec) {
            try {
                [xml]$doc = Get-Content -Path $nuspec.FullName -Raw -Encoding UTF8
                $meta = $doc.package.metadata
                if ($meta.projectUrl) { $projectUrl = [string]$meta.projectUrl }
                if ($meta.license) {
                    if ($meta.license.type -eq 'expression') {
                        $license = [string]$meta.license.'#text'
                    }
                    elseif ($meta.license.'#text') {
                        $licenseFile = Join-Path $dir ([string]$meta.license.'#text')
                        if (Test-Path $licenseFile) {
                            $licenseText = Get-Content -Path $licenseFile -Raw -Encoding UTF8
                            if ($licenseText -match 'MIT License') {
                                $license = 'MIT'
                            }
                            elseif ($licenseText -match 'Apache License') {
                                $license = 'Apache-2.0'
                            }
                            else {
                                $license = 'file:' + [string]$meta.license.'#text'
                            }
                        }
                        else {
                            $license = 'file:' + [string]$meta.license.'#text'
                        }
                    }
                    elseif ($meta.license.InnerText) {
                        $license = [string]$meta.license.InnerText
                    }
                }
                if (-not $license -and $meta.licenseUrl) {
                    $license = [string]$meta.licenseUrl
                }
            }
            catch {
                # Fall back to overrides or Unknown below.
            }
        }
    }

    # AwAUI nuspec files do not declare a license field; repository LICENSE is MIT.
    if (-not $license -and $Name -like 'AwAUI*') {
        $license = 'MIT'
    }
    if (-not $projectUrl -and $Name -like 'AwAUI*') {
        $projectUrl = 'https://github.com/AwAUI/AwAUI'
    }
    if (-not $license) {
        $license = 'Unknown'
    }

    return @{ License = $license; ProjectUrl = $projectUrl }
}

$components = New-Object System.Collections.ArrayList
$noticeRows = New-Object System.Collections.ArrayList
foreach ($name in ($deps.Keys | Sort-Object)) {
    $pkgVersion = $deps[$name]
    $meta = Get-PackageMetadata -Name $name -PkgVersion $pkgVersion
    $licenseValue = $meta.License
    if ($licenseValue -match '^[A-Za-z0-9.\-+]+$') {
        $licenses = @(@{ expression = $licenseValue })
    }
    else {
        $licenses = @(@{ license = @{ name = $licenseValue } })
    }

    $component = [ordered]@{
        type       = 'library'
        'bom-ref'  = "pkg:nuget/$name@$pkgVersion"
        name       = $name
        version    = $pkgVersion
        purl       = "pkg:nuget/$name@$pkgVersion"
        licenses   = $licenses
        properties = @(
            @{ name = 'wintask:lock-type'; value = $types[$name] }
        )
    }
    if ($meta.ProjectUrl -and $meta.ProjectUrl -match '^https?://') {
        $component.externalReferences = @(
            @{ type = 'website'; url = $meta.ProjectUrl }
        )
    }
    [void]$components.Add($component)

    $urlText = if ($meta.ProjectUrl) { $meta.ProjectUrl } else { '' }
    [void]$noticeRows.Add("| $name | $pkgVersion | $licenseValue | $urlText |")
}

$bom = [ordered]@{
    bomFormat   = 'CycloneDX'
    specVersion = '1.5'
    version     = 1
    metadata    = [ordered]@{
        timestamp = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
        tools     = @(
            @{ vendor = 'WinTask'; name = 'scripts/generate-sbom.ps1'; version = '1.0' }
        )
        component = [ordered]@{
            type     = 'application'
            name     = 'WinTask'
            version  = $Version
            purl     = "pkg:generic/wintask@$Version"
            licenses = @(@{ expression = 'MIT' })
        }
    }
    components  = $components
}

$sbomPath = Join-Path $OutDir ("wintask-{0}-sbom.cdx.json" -f $Version)
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText($sbomPath, ($bom | ConvertTo-Json -Depth 12), $utf8NoBom)

$noticeLines = New-Object System.Collections.Generic.List[string]
$noticeLines.Add("# Third-Party Notices - WinTask $Version")
$noticeLines.Add('')
$noticeLines.Add('WinTask is licensed under the MIT License (see LICENSE). It builds on the following third-party components:')
$noticeLines.Add('')
$noticeLines.Add('| Component | Version | License | Project |')
$noticeLines.Add('|---|---|---|---|')
$noticeLines.Add('| .NET Runtime / NativeAOT (Microsoft) | 11.0.x | MIT | https://github.com/dotnet/runtime |')
foreach ($row in $noticeRows) {
    $noticeLines.Add($row)
}
$noticeLines.Add('')
$noticeLines.Add('## Additional notices')
$noticeLines.Add('')
$noticeLines.Add('- Lucide icons bundled by AwAUI.Icons.Lucide are licensed under the ISC License; portions derived from the Feather project are licensed under the MIT License (Copyright (c) 2013-present Cole Bemis).')
$noticeLines.Add('- Shadcn UI and Tailwind CSS conventions are provided through AwAUI.Shadcn and AwAUI.Tailwind under the MIT License.')
$noticeLines.Add('- Component names and project URLs are listed above for attribution; each component remains under its own license.')
$noticeLines.Add('')
$noticeLines.Add('## License texts')
$noticeLines.Add('')
$noticeLines.Add('### MIT License')
$noticeLines.Add('')
$noticeLines.Add('The MIT License text below applies to WinTask and to the MIT-licensed components listed above. Copyright notices are retained by their respective authors and projects.')
$noticeLines.Add('')
$noticeLines.Add('MIT License')
$noticeLines.Add('')
$noticeLines.Add('Copyright (c) respective authors and contributors')
$noticeLines.Add('')
$noticeLines.Add('Permission is hereby granted, free of charge, to any person obtaining a copy')
$noticeLines.Add('of this software and associated documentation files (the "Software"), to deal')
$noticeLines.Add('in the Software without restriction, including without limitation the rights')
$noticeLines.Add('to use, copy, modify, merge, publish, distribute, sublicense, and/or sell')
$noticeLines.Add('copies of the Software, and to permit persons to whom the Software is')
$noticeLines.Add('furnished to do so, subject to the following conditions:')
$noticeLines.Add('')
$noticeLines.Add('The above copyright notice and this permission notice shall be included in all')
$noticeLines.Add('copies or substantial portions of the Software.')
$noticeLines.Add('')
$noticeLines.Add('THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR')
$noticeLines.Add('IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,')
$noticeLines.Add('FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE')
$noticeLines.Add('AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER')
$noticeLines.Add('LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,')
$noticeLines.Add('OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE')
$noticeLines.Add('SOFTWARE.')
$noticeLines.Add('')
$noticeLines.Add('### ISC License (Lucide icons)')
$noticeLines.Add('')
$noticeLines.Add('ISC License')
$noticeLines.Add('')
$noticeLines.Add('Copyright (c) 2026 Lucide Icons and Contributors')
$noticeLines.Add('')
$noticeLines.Add('Permission to use, copy, modify, and/or distribute this software for any')
$noticeLines.Add('purpose with or without fee is hereby granted, provided that the above')
$noticeLines.Add('copyright notice and this permission notice appear in all copies.')
$noticeLines.Add('')
$noticeLines.Add('THE SOFTWARE IS PROVIDED "AS IS" AND THE AUTHOR DISCLAIMS ALL WARRANTIES')
$noticeLines.Add('WITH REGARD TO THIS SOFTWARE INCLUDING ALL IMPLIED WARRANTIES OF')
$noticeLines.Add('MERCHANTABILITY AND FITNESS. IN NO EVENT SHALL THE AUTHOR BE LIABLE FOR')
$noticeLines.Add('ANY SPECIAL, DIRECT, INDIRECT, OR CONSEQUENTIAL DAMAGES OR ANY DAMAGES')
$noticeLines.Add('WHATSOEVER RESULTING FROM LOSS OF USE, DATA OR PROFITS, WHETHER IN AN')
$noticeLines.Add('ACTION OF CONTRACT, NEGLIGENCE OR OTHER TORTIOUS ACTION, ARISING OUT OF')
$noticeLines.Add('OR IN CONNECTION WITH THE USE OR PERFORMANCE OF THIS SOFTWARE.')
$noticeLines.Add('')
$noticeLines.Add('Portions of Lucide icons derived from the Feather project are licensed under')
$noticeLines.Add('the MIT License (Copyright (c) 2013-present Cole Bemis).')
$noticeLines.Add('')
$noticeLines.Add('End of third-party notices.')
$noticesPath = Join-Path $OutDir 'THIRD-PARTY-NOTICES.md'
[System.IO.File]::WriteAllText($noticesPath, ($noticeLines -join "`n") + "`n", $utf8NoBom)

Write-Output ("SBOM written: {0} ({1} components)" -f $sbomPath, $components.Count)
Write-Output ("Notices written: {0}" -f $noticesPath)
