<#
.SYNOPSIS
    Drives `rede-lang server --stdio` through a full session the way a client does, and reports each step.

.DESCRIPTION
    Starts the server, then sends (JSON-RPC 2.0, LSP-style Content-Length framing):
      1. initialize   (protocol version handshake)
      2. rede/analyze (a conformance project's sources and capability sources, sent inline)
      3. shutdown
      4. exit
    and checks every response plus the process exit code (0 when shutdown preceded exit).
    Use it to verify an installed rede-lang independently of any client, and as a reference for writing one.

.EXAMPLE
    ./eng/server-smoke.ps1                                       # newest locally installed version, hello-world
    ./eng/server-smoke.ps1 -Exe path/to/rede-lang.exe -Case operation-errors
    ./eng/server-smoke.ps1 -ShowIr                               # also print the IR JSON
#>
[CmdletBinding()]
param(
    # The rede-lang executable; defaults to the newest version installed by eng/install-local.ps1.
    [string] $Exe = '',

    # A conformance case under tests/conformance whose project to analyze.
    [string] $Case = 'hello-world',

    # Print the IR returned by rede/analyze.
    [switch] $ShowIr
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$onWindows = [System.Environment]::OSVersion.Platform -eq [System.PlatformID]::Win32NT

if (-not $Exe) {
    $root = if ($onWindows) { Join-Path $env:LOCALAPPDATA 'Rede\toolchains\rede-lang' } else { Join-Path $HOME '.local/share/rede/toolchains/rede-lang' }
    $newest = Get-ChildItem $root -Directory -ErrorAction SilentlyContinue | Sort-Object { [version]($_.Name -replace '-.*$', '') } | Select-Object -Last 1
    if (-not $newest) { throw "No rede-lang installed under $root. Run eng/install-local.ps1 first, or pass -Exe." }
    $Exe = Join-Path $newest.FullName $(if ($onWindows) { 'rede-lang.exe' } else { 'rede-lang' })
}

# ---- Build the rede/analyze request from the case's manifest (a client would use its own project) ----

# Rede's JSON files may contain // comments; Windows PowerShell's ConvertFrom-Json doesn't accept them.
function Read-JsonFile([string] $path) {
    $text = [System.IO.File]::ReadAllText($path)
    $text = [regex]::Replace($text, '("(?:[^"\\]|\\.)*")|//[^\r\n]*', '$1')
    return $text | ConvertFrom-Json
}

$caseDir = Join-Path $repoRoot "tests/conformance/$Case"
$manifest = Read-JsonFile (Join-Path $caseDir 'rede.project.json')

function Read-Sources([string] $directory, $paths) {
    foreach ($path in @($paths)) {
        $full = Join-Path $directory $path
        $files = if (Test-Path $full -PathType Container) { Get-ChildItem $full -Recurse -Filter *.rede | Sort-Object FullName } else { Get-Item $full }
        foreach ($file in $files) {
            [ordered]@{ path = $file.Name; text = [System.IO.File]::ReadAllText($file.FullName) }
        }
    }
}

$capabilities = @()
if ($manifest.PSObject.Properties.Name -contains 'capabilities') {
    foreach ($designation in @($manifest.capabilities)) {
        $packageDir = Join-Path $caseDir $designation.path
        $package = Read-JsonFile (Join-Path $packageDir 'rede.capability.json')
        $capabilities += [ordered]@{ id = $designation.id; version = $designation.version; languageVersion = $package.languageVersion; documents = @(Read-Sources $packageDir $package.sources) }
    }
}

$analyzeParams = [ordered]@{
    documents       = @(Read-Sources $caseDir $manifest.sources)
    capabilities    = $capabilities
    languageVersion = $manifest.languageVersion
    includeIr       = $true
}

# ---- Framing ----
$utf8 = New-Object System.Text.UTF8Encoding($false)

function Send([System.IO.Stream] $stream, [string] $json) {
    $body = $utf8.GetBytes($json)
    $header = [System.Text.Encoding]::ASCII.GetBytes("Content-Length: $($body.Length)`r`n`r`n")
    $stream.Write($header, 0, $header.Length)
    $stream.Write($body, 0, $body.Length)
    $stream.Flush()
}

function Receive([System.IO.Stream] $stream) {
    $headerBytes = New-Object System.Collections.Generic.List[byte]
    while ($true) {
        $b = $stream.ReadByte()
        if ($b -lt 0) { throw 'The server closed its output before responding.' }
        $headerBytes.Add([byte]$b)
        $n = $headerBytes.Count
        if ($n -ge 4 -and $headerBytes[$n - 4] -eq 13 -and $headerBytes[$n - 3] -eq 10 -and $headerBytes[$n - 2] -eq 13 -and $headerBytes[$n - 1] -eq 10) { break }
    }
    $header = [System.Text.Encoding]::ASCII.GetString($headerBytes.ToArray())
    if ($header -notmatch 'Content-Length:\s*(\d+)') { throw "Bad header: $header" }
    $length = [int]$Matches[1]
    $buffer = New-Object byte[] $length
    $read = 0
    while ($read -lt $length) {
        $count = $stream.Read($buffer, $read, $length - $read)
        if ($count -le 0) { throw 'The server closed its output mid-message.' }
        $read += $count
    }
    return $utf8.GetString($buffer) | ConvertFrom-Json
}

function Check([bool] $condition, [string] $message) {
    if ($condition) { Write-Host "  [ok]   $message" -ForegroundColor Green }
    else { Write-Host "  [FAIL] $message" -ForegroundColor Red; $script:failures++ }
}

# ---- Session ----
$script:failures = 0
Write-Host "Server: $Exe"
Write-Host "Case:   $Case"

$startInfo = New-Object System.Diagnostics.ProcessStartInfo
$startInfo.FileName = $Exe
$startInfo.Arguments = 'server --stdio'
$startInfo.UseShellExecute = $false
$startInfo.RedirectStandardInput = $true
$startInfo.RedirectStandardOutput = $true
$startInfo.RedirectStandardError = $true
# .NET Framework writes the console input encoding's byte-order mark to a redirected stdin; use UTF-8 without one.
# (The server tolerates a leading BOM, but a clean stream is what a client should send.)
$previousInputEncoding = $null
try { $previousInputEncoding = [Console]::InputEncoding; [Console]::InputEncoding = $utf8 } catch { }
try {
    $process = [System.Diagnostics.Process]::Start($startInfo)
}
finally {
    if ($previousInputEncoding) { try { [Console]::InputEncoding = $previousInputEncoding } catch { } }
}
$stderrTask = $process.StandardError.ReadToEndAsync()
$in = $process.StandardInput.BaseStream
$out = $process.StandardOutput.BaseStream

try {
    Write-Host '1. initialize'
    Send $in (@{ jsonrpc = '2.0'; id = 1; method = 'initialize'; params = @{ protocolVersions = @(1); clientName = 'server-smoke' } } | ConvertTo-Json -Depth 5 -Compress)
    $init = Receive $out
    Check ($null -ne $init.PSObject.Properties['result']) 'initialize returned a result'
    if ($init.PSObject.Properties['result']) {
        Check ($init.result.protocolVersion -eq 1) "negotiated protocol version $($init.result.protocolVersion)"
        Write-Host "         tool $($init.result.tool.toolVersion), IR version $($init.result.tool.irVersion), languages $($init.result.tool.languageVersions -join ', ')"
    }

    Write-Host '2. rede/analyze'
    Send $in (@{ jsonrpc = '2.0'; id = 2; method = 'rede/analyze'; params = $analyzeParams } | ConvertTo-Json -Depth 20 -Compress)
    $analysis = Receive $out
    Check ($null -ne $analysis.PSObject.Properties['result']) 'rede/analyze returned a result'
    if ($analysis.PSObject.Properties['result']) {
        $result = $analysis.result
        Write-Host "         success: $($result.success); diagnostics: $(@($result.diagnostics).Count); IR complete: $($result.ir.isComplete)"
        foreach ($d in @($result.diagnostics)) {
            $where = if ($d.PSObject.Properties['location']) { "$($d.location.path)($($d.location.startLine),$($d.location.startColumn)): " } else { '' }
            Write-Host "         $where$($d.severity) $($d.code): $($d.message)"
        }
        foreach ($o in @($result.ir.operations)) {
            $external = if ($o.isExternal) { ' (external)' } else { '' }
            Write-Host "         operation $($o.id)$external, $(@($o.body).Count) statement(s)"
        }
        if ($Case -eq 'hello-world') {
            Check ($result.success -and $result.ir.isComplete) 'hello world analyzes without errors'
            Check ((@($result.ir.operations).id) -contains '$app:Output Hello World') 'the IR contains $app:Output Hello World'
        }
        if ($ShowIr) { $result.ir | ConvertTo-Json -Depth 30 }
    }

    Write-Host '3. shutdown'
    Send $in (@{ jsonrpc = '2.0'; id = 3; method = 'shutdown' } | ConvertTo-Json -Compress)
    $shutdown = Receive $out
    Check ($null -ne $shutdown.PSObject.Properties['result'] -and $null -eq $shutdown.result) 'shutdown returned null'

    Write-Host '4. exit'
    Send $in (@{ jsonrpc = '2.0'; method = 'exit' } | ConvertTo-Json -Compress)
    if (-not $process.WaitForExit(10000)) { $process.Kill(); throw 'The server did not exit within 10 seconds.' }
    Check ($process.ExitCode -eq 0) "server exited with code $($process.ExitCode)"
}
finally {
    if (-not $process.HasExited) { $process.Kill() }
    $stderr = $stderrTask.Result
    if ($stderr) { Write-Host "Server log (stderr):`n$stderr" }
}

if ($script:failures -gt 0) { throw "$script:failures check(s) failed." }
Write-Host 'All checks passed.' -ForegroundColor Green
