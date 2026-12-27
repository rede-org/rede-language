<#
.SYNOPSIS
    Adds a release to the release index (release-index.json) that Reder uses to find and install rede-lang versions.

.DESCRIPTION
    Reads the tool's self-description (output of `rede-lang version --json`), hashes every package in
    -PackagesDirectory named rede-lang-<version>-<rid>.(zip|tar.gz), and writes an index containing the new
    release followed by every release from -ExistingIndexPath (an entry with the same version is replaced).
    The shape matches Rede.Language.Contracts.Tooling.ReleaseIndexDto.

.EXAMPLE
    ./eng/update-release-index.ps1 -ToolInfoPath artifacts/tool-info.json -PackagesDirectory artifacts/packages `
        -BaseUrl https://github.com/rede-org/rede-language/releases/download/v0.1.0 `
        -ExistingIndexPath artifacts/previous/release-index.json -OutputPath artifacts/release-index.json
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)] [string] $ToolInfoPath,
    [Parameter(Mandatory = $true)] [string] $PackagesDirectory,
    [Parameter(Mandatory = $true)] [string] $BaseUrl,
    [Parameter(Mandatory = $true)] [string] $OutputPath,
    [string] $ExistingIndexPath = ''
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$indexSchemaVersion = 1 # keep in sync with ContractVersions.ReleaseIndex

$info = Get-Content $ToolInfoPath -Raw | ConvertFrom-Json
$version = $info.toolVersion
$prefix = "rede-lang-$version-"

$assets = [ordered]@{}
foreach ($file in Get-ChildItem $PackagesDirectory -File | Sort-Object Name) {
    if (-not $file.Name.StartsWith($prefix)) { continue }
    $rest = $file.Name.Substring($prefix.Length)
    if ($rest.EndsWith('.tar.gz')) { $format = 'tar.gz'; $rid = $rest.Substring(0, $rest.Length - 7) }
    elseif ($rest.EndsWith('.zip')) { $format = 'zip'; $rid = $rest.Substring(0, $rest.Length - 4) }
    else { continue }

    $assets[$rid] = [ordered]@{
        url    = "$($BaseUrl.TrimEnd('/'))/$($file.Name)"
        sha256 = (Get-FileHash $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        format = $format
    }
}

if ($assets.Count -eq 0) { throw "No packages for version $version found in $PackagesDirectory." }

$release = [ordered]@{
    version                      = $version
    protocolVersions             = @($info.protocolVersions)
    irVersion                    = $info.irVersion
    capabilityPackageVersion     = $info.capabilityPackageVersion
    projectManifestVersion       = $info.projectManifestVersion
    languageVersions             = @($info.languageVersions)
    defaultLanguageVersion       = $info.defaultLanguageVersion
    assets                       = $assets
}

$releases = @($release)
if ($ExistingIndexPath -and (Test-Path $ExistingIndexPath)) {
    $existing = Get-Content $ExistingIndexPath -Raw | ConvertFrom-Json
    $releases += @($existing.releases | Where-Object { $_.version -ne $version })
}

$index = [ordered]@{
    schemaVersion = $indexSchemaVersion
    releases      = $releases
}

$directory = Split-Path -Parent ([System.IO.Path]::GetFullPath($OutputPath))
New-Item -ItemType Directory -Force -Path $directory | Out-Null
$index | ConvertTo-Json -Depth 10 | Set-Content -Path $OutputPath -Encoding utf8
Write-Host "Wrote $OutputPath with $($releases.Count) release(s)."
