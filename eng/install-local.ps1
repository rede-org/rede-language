<#
.SYNOPSIS
    Builds rede-lang and installs it locally exactly as Reder would install a released version, for testing.

.DESCRIPTION
    1. Publishes and packages rede-lang (eng/publish.ps1) into artifacts/packages.
    2. Installs it side by side with other versions in the toolchain directory Reder uses:
         Windows: %LOCALAPPDATA%\Rede\toolchains\rede-lang\<version>\
         Others:  ~/.local/share/rede/toolchains/rede-lang/<version>/
    3. Runs the installed binary's `version --json` and checks it reports the expected version.
    4. Writes a local release index, artifacts/local-index/release-index.json, whose download URLs are file:
       URLs to the local packages (with SHA-256 hashes), so Reder's install logic can be tested against it
       without a GitHub release. Repeated runs for new versions are merged into the same index.

.EXAMPLE
    ./eng/install-local.ps1 -NoAot                  # no C++ toolchain needed
    ./eng/install-local.ps1                         # Native AOT (needs the AOT prerequisites)
    ./eng/install-local.ps1 -NoAot -Version 0.1.1   # install another version alongside
#>
[CmdletBinding()]
param(
    # Runtime identifier; defaults to the current Windows architecture. Required on other operating systems.
    [string] $Rid = '',

    # Tool version; defaults to <Version> from Directory.Build.props.
    [string] $Version = '',

    # Publish a self-contained single-file executable instead of Native AOT (see eng/publish.ps1).
    [switch] $NoAot,

    # Where versions are installed; defaults to the toolchain directory described above.
    [string] $ToolchainRoot = ''
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$artifacts = Join-Path $repoRoot 'artifacts'
$onWindows = [System.Environment]::OSVersion.Platform -eq [System.PlatformID]::Win32NT

if (-not $Rid) {
    if (-not $onWindows) { throw 'Pass -Rid (e.g. linux-x64, osx-arm64) on this operating system.' }
    $Rid = if ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64') { 'win-arm64' } else { 'win-x64' }
}

if (-not $Version) {
    $project = Join-Path $repoRoot 'src/Rede.Language.Cli/Rede.Language.Cli.csproj'
    $Version = (& dotnet msbuild $project -getProperty:Version).Trim()
    if ($LASTEXITCODE -ne 0 -or -not $Version) { throw 'Could not determine the tool version.' }
}

if (-not $ToolchainRoot) {
    $ToolchainRoot = if ($onWindows) {
        Join-Path $env:LOCALAPPDATA 'Rede\toolchains\rede-lang'
    } else {
        Join-Path $HOME '.local/share/rede/toolchains/rede-lang'
    }
}

# 1. Publish and package.
& (Join-Path $PSScriptRoot 'publish.ps1') -Rid $Rid -Version $Version -NoAot:$NoAot
$packagesDir = Join-Path $artifacts 'packages'
$archive = Get-ChildItem $packagesDir -File | Where-Object { $_.Name -in @("rede-lang-$Version-$Rid.zip", "rede-lang-$Version-$Rid.tar.gz") } | Select-Object -First 1
if (-not $archive) { throw "Package for $Version/$Rid not found in $packagesDir." }

# 2. Install into <toolchain root>/<version>/, replacing any previous install of the same version.
$installDir = Join-Path $ToolchainRoot $Version
if (Test-Path $installDir) { Remove-Item $installDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $installDir | Out-Null
if ($archive.Name.EndsWith('.zip')) {
    Expand-Archive -Path $archive.FullName -DestinationPath $installDir
} else {
    & tar -xzf $archive.FullName -C $installDir
    if ($LASTEXITCODE -ne 0) { throw 'tar failed.' }
}

$exe = Join-Path $installDir $(if ($Rid -like 'win-*') { 'rede-lang.exe' } else { 'rede-lang' })
if (-not (Test-Path $exe)) { throw "Installed executable not found: $exe" }

# 3. Confirm the installed binary describes itself as the expected version.
$toolInfoPath = Join-Path $artifacts "local-index/tool-info-$Version.json"
New-Item -ItemType Directory -Force -Path (Split-Path $toolInfoPath) | Out-Null
$toolInfoJson = (& $exe version --json) -join "`n"
if ($LASTEXITCODE -ne 0) { throw "The installed rede-lang failed to run (exit code $LASTEXITCODE)." }
Set-Content -Path $toolInfoPath -Value $toolInfoJson -Encoding utf8
$toolInfo = $toolInfoJson | ConvertFrom-Json
if ($toolInfo.toolVersion -ne $Version) {
    throw "The installed binary reports version $($toolInfo.toolVersion), expected $Version."
}

# 4. Local release index with file: URLs.
$indexPath = Join-Path $artifacts 'local-index/release-index.json'
$baseUrl = ([System.Uri](Resolve-Path $packagesDir).Path).AbsoluteUri
& (Join-Path $PSScriptRoot 'update-release-index.ps1') `
    -ToolInfoPath $toolInfoPath `
    -PackagesDirectory $packagesDir `
    -BaseUrl $baseUrl `
    -ExistingIndexPath $indexPath `
    -OutputPath $indexPath

Write-Host ''
Write-Host "Installed rede-lang $Version ($Rid) to: $installDir"
Write-Host "Executable:                         $exe"
Write-Host "Local release index:                $indexPath"
Write-Host "Protocol versions: $($toolInfo.protocolVersions -join ', ')   IR version: $($toolInfo.irVersion)   Language versions: $($toolInfo.languageVersions -join ', ')"
