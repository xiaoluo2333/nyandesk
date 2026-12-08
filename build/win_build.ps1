<#
.SYNOPSIS
    Builds and publishes NyanDesk for Windows.

.DESCRIPTION
    Publishes the Windows service and the WinUI 3 desktop shell as self-contained
    win-x64 builds into a versioned folder:

      dist_windows/<version>/service
      dist_windows/<version>/desktop
      dist_windows/<version>/installer

    Artifacts are never written directly to dist_windows/. The version folder name
    must match the version used in the git commit title, for example
    0.0.1-alpha-1a2b3c.

.PARAMETER Version
    Version label used for the output folder. Example: 0.0.1-alpha-1a2b3c.

.PARAMETER Configuration
    Build configuration. Defaults to Release.

.PARAMETER Dotnet
    Path to the .NET 10 SDK executable. Defaults to "dotnet".

.EXAMPLE
    pwsh ./build/win_build.ps1 -Version 0.0.1-alpha-1a2b3c -Dotnet C:\Users\me\.local\share\dotnet10\dotnet.exe
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^[0-9A-Za-z][0-9A-Za-z.\-]*$')]
    [string]$Version,

    [string]$Configuration = 'Release',

    [string]$Dotnet = 'dotnet'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$outputRoot = Join-Path $root 'dist_windows'
$versionRoot = Join-Path $outputRoot $Version

if (-not (Test-Path $Dotnet) -and -not (Get-Command $Dotnet -ErrorAction SilentlyContinue)) {
    throw "dotnet executable was not found: $Dotnet"
}

New-Item -ItemType Directory -Path $versionRoot -Force | Out-Null
$serviceOutput = Join-Path $versionRoot 'service'
$desktopOutput = Join-Path $versionRoot 'desktop'
$installerOutput = Join-Path $versionRoot 'installer'

Write-Host "Publishing NyanDesk $Version to $versionRoot" -ForegroundColor Cyan

& $Dotnet publish (Join-Path $root 'src/NyanDesk.Service/NyanDesk.Service.csproj') `
    -c $Configuration `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=false `
    -o $serviceOutput
if ($LASTEXITCODE -ne 0) { throw 'Service publish failed.' }

& $Dotnet publish (Join-Path $root 'src/NyanDesk.Desktop/NyanDesk.Desktop.csproj') `
    -c $Configuration `
    -r win-x64 `
    --self-contained true `
    -p:WindowsAppSDKSelfContained=true `
    -p:PublishSingleFile=false `
    -o $desktopOutput
if ($LASTEXITCODE -ne 0) { throw 'Desktop publish failed.' }

New-Item -ItemType Directory -Path $installerOutput -Force | Out-Null
Copy-Item (Join-Path $root 'build/installer/install.ps1') $installerOutput -Force
Copy-Item (Join-Path $root 'build/installer/uninstall.ps1') $installerOutput -Force
Copy-Item (Join-Path $root 'LICENSE') $installerOutput -Force
Copy-Item (Join-Path $root 'docs/THIRD_PARTY_NOTICES.md') $installerOutput -Force

$sdkVersion = (& $Dotnet --version).Trim()
$commit = (& git -C $root rev-parse --short=6 HEAD 2>$null)
$branch = (& git -C $root rev-parse --abbrev-ref HEAD 2>$null)
if (-not $commit) { $commit = 'unknown' }
if (-not $branch) { $branch = 'unknown' }

$provenance = [ordered]@{
    product = 'NyanDesk'
    version = $Version
    configuration = $Configuration
    runtimeIdentifier = 'win-x64'
    selfContained = $true
    dotnetSdk = $sdkVersion
    gitCommit = $commit
    gitBranch = $branch
    builtAtUtc = (Get-Date).ToUniversalTime().ToString('o')
    builder = [System.Environment]::UserName
}
$provenance | ConvertTo-Json -Depth 4 | Set-Content (Join-Path $versionRoot 'build-provenance.json') -Encoding utf8

$hashLines = Get-ChildItem -Path $versionRoot -Recurse -File |
    Where-Object { $_.Name -ne 'sha256sums.txt' } |
    Sort-Object FullName |
    ForEach-Object {
        $relative = $_.FullName.Substring($versionRoot.Length).TrimStart('\', '/').Replace('\', '/')
        $hash = (Get-FileHash -Path $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        "$hash  $relative"
    }
$hashLines | Set-Content (Join-Path $versionRoot 'sha256sums.txt') -Encoding ascii

Write-Host ''
Write-Host "Build complete: $versionRoot" -ForegroundColor Green
Write-Host 'Install with:'
Write-Host ("  pwsh `"{0}`" -ServiceSourceDir `"{1}`" -DesktopSourceDir `"{2}`"" -f `
    (Join-Path $installerOutput 'install.ps1'), $serviceOutput, $desktopOutput)
