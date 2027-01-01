<#
.SYNOPSIS
    Builds, prunes and packages NyanDesk for Windows.

.DESCRIPTION
    Publishes the Windows service and the WinUI 3 desktop shell as self-contained
    win-x64 builds, keeps only Simplified Chinese satellite resources, and builds
    an MSI package with WiX Toolset v6 into a versioned folder:

      dist_windows/<version>/service
      dist_windows/<version>/desktop
      dist_windows/<version>/installer/NyanDesk-<version>.msi

    Artifacts are never written directly to dist_windows/. The version folder name
    must match the version used in the git commit title, for example
    0.0.1-alpha-1a2b3c.

.PARAMETER Version
    Version label used for the output folder, for example 0.0.1-alpha-1a2b3c.

.PARAMETER Configuration
    Build configuration. Defaults to Release.

.PARAMETER Dotnet
    Path to the .NET 10 SDK executable. Defaults to "dotnet".

.PARAMETER Wix
    Path to wix.exe (WiX Toolset v6). Defaults to the PATH or the standard
    "C:\Program Files\WiX Toolset v6.0\bin\wix.exe" install location.

.EXAMPLE
    pwsh ./build/win_build.ps1 -Version 0.0.1-alpha-1a2b3c -Dotnet C:\Users\me\.local\share\dotnet10\dotnet.exe
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^[0-9A-Za-z][0-9A-Za-z.\-]*$')]
    [string]$Version,

    [string]$Configuration = 'Release',

    [string]$Dotnet = 'dotnet',

    [string]$Wix
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$outputRoot = Join-Path $root 'dist_windows'
$versionRoot = Join-Path $outputRoot $Version

if (-not (Test-Path $Dotnet) -and -not (Get-Command $Dotnet -ErrorAction SilentlyContinue)) {
    throw "dotnet executable was not found: $Dotnet"
}

if (-not $Wix) {
    $wixCommand = Get-Command wix -ErrorAction SilentlyContinue
    if ($wixCommand) {
        $Wix = $wixCommand.Source
    }
    elseif (Test-Path 'C:\Program Files\WiX Toolset v6.0\bin\wix.exe') {
        $Wix = 'C:\Program Files\WiX Toolset v6.0\bin\wix.exe'
    }
    else {
        throw 'WiX Toolset v6 (wix.exe) was not found. Install it or pass -Wix <path>.'
    }
}

$msiMatch = [regex]::Match($Version, '^(\d+)\.(\d+)\.(\d+)')
if (-not $msiMatch.Success) {
    throw "Version '$Version' must start with a numeric major.minor.patch value for MSI."
}

$msiVersion = '{0}.{1}.{2}.0' -f $msiMatch.Groups[1].Value, $msiMatch.Groups[2].Value, $msiMatch.Groups[3].Value

function Remove-PublishNoise {
    param([Parameter(Mandatory = $true)][string]$Directory)

    Get-ChildItem -LiteralPath $Directory -Recurse -File -Include '*.pdb', '*.xml' |
        Remove-Item -Force -ErrorAction SilentlyContinue
}

function Remove-NonChineseSatellites {
    param([Parameter(Mandatory = $true)][string]$Directory)

    # .NET/WinUI require culture subdirectories next to the binaries. They cannot be
    # centralized into one folder without breaking resource lookup, so keep Chinese
    # only: zh-Hans for the application resources, zh-CN because WinUI's framework
    # MUI lookup hard-requires that folder name on Simplified Chinese Windows.
    $keep = @('Assets', 'Microsoft.UI.Xaml', 'runtimes', 'zh-Hans', 'zh-CN')
    Get-ChildItem -LiteralPath $Directory -Directory |
        Where-Object { $_.Name -notin $keep } |
        Remove-Item -Recurse -Force
}

function Write-ServiceComponents {
    param(
        [Parameter(Mandatory = $true)][string]$ServiceDirectory,
        [Parameter(Mandatory = $true)][string]$Destination
    )

    $directories = Get-ChildItem -LiteralPath $ServiceDirectory -Directory
    if ($directories) {
        throw "The service publish output contains subdirectories, which the MSI generator does not expect: $($directories.Name -join ', ')"
    }

    $escape = { param([string]$value) [System.Security.SecurityElement]::Escape($value) }
    $builder = [System.Text.StringBuilder]::new()
    [void]$builder.AppendLine('<?xml version="1.0" encoding="utf-8"?>')
    [void]$builder.AppendLine('<Wix xmlns="http://wixtoolset.org/schemas/v4/wxs">')
    [void]$builder.AppendLine('  <Fragment>')
    [void]$builder.AppendLine('    <ComponentGroup Id="ServiceComponents">')

    $index = 0
    foreach ($file in Get-ChildItem -LiteralPath $ServiceDirectory -File | Sort-Object Name) {
        $index++
        $id = 'SvcFile{0:D4}' -f $index
        $source = & $escape $file.FullName
        [void]$builder.AppendLine(('      <Component Id="{0}" Directory="SERVICEDIR" Guid="*" Bitness="always64">' -f $id))
        [void]$builder.AppendLine(('        <File Id="{0}" Source="{1}" KeyPath="yes" />' -f $id, $source))
        if ($file.Name -eq 'NyanDesk.Service.exe') {
            [void]$builder.AppendLine('        <ServiceInstall Id="NyanDeskServiceInstall" Name="NyanDesk" DisplayName="NyanDesk Service" Description="NyanDesk server login, device identity and local IPC service." Type="ownProcess" Start="auto" ErrorControl="normal" Account="LocalSystem" />')
            [void]$builder.AppendLine('        <ServiceControl Id="NyanDeskServiceControl" Name="NyanDesk" Stop="both" Remove="uninstall" Wait="yes" />')
        }

        [void]$builder.AppendLine('      </Component>')
    }

    [void]$builder.AppendLine('    </ComponentGroup>')
    [void]$builder.AppendLine('  </Fragment>')
    [void]$builder.AppendLine('</Wix>')
    Set-Content -LiteralPath $Destination -Value $builder.ToString() -Encoding utf8
}

New-Item -ItemType Directory -Path $versionRoot -Force | Out-Null
$serviceOutput = Join-Path $versionRoot 'service'
$desktopOutput = Join-Path $versionRoot 'desktop'
$installerOutput = Join-Path $versionRoot 'installer'

Write-Host "Publishing NyanDesk $Version to $versionRoot" -ForegroundColor Cyan

Write-Host "Building native capture library ($Configuration)..." -ForegroundColor Cyan
& (Join-Path $PSScriptRoot 'native_build.ps1') -Configuration $Configuration -SkipProbe
$nativeLibrary = Join-Path $root "artifacts/native/NyanDesk.Capture/$Configuration/NyanDesk.Capture.dll"
if (-not (Test-Path $nativeLibrary)) {
    throw "Native capture library was not produced: $nativeLibrary"
}

& $Dotnet publish (Join-Path $root 'src/NyanDesk.Service/NyanDesk.Service.csproj') `
    -c $Configuration `
    -f 'net10.0-windows' `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=false `
    -o $serviceOutput
if ($LASTEXITCODE -ne 0) { throw 'Service publish failed.' }

& $Dotnet publish (Join-Path $root 'src/NyanDesk.Desktop/NyanDesk.Desktop.csproj') `
    -c $Configuration `
    -f 'net10.0-windows10.0.19041.0' `
    -r win-x64 `
    --self-contained true `
    -p:WindowsAppSDKSelfContained=true `
    -p:PublishSingleFile=false `
    -o $desktopOutput
if ($LASTEXITCODE -ne 0) { throw 'Desktop publish failed.' }

$publishedNative = Join-Path $desktopOutput 'NyanDesk.Capture.dll'
if (-not (Test-Path $publishedNative)) {
    throw "Desktop publish output is missing the native capture library: $publishedNative"
}

Remove-PublishNoise -Directory $serviceOutput
Remove-PublishNoise -Directory $desktopOutput
Remove-NonChineseSatellites -Directory $serviceOutput
Remove-NonChineseSatellites -Directory $desktopOutput

New-Item -ItemType Directory -Path $installerOutput -Force | Out-Null
$wixWorking = Join-Path $versionRoot '.wix'
New-Item -ItemType Directory -Path $wixWorking -Force | Out-Null
$serviceComponents = Join-Path $wixWorking 'ServiceComponents.wxs'
Write-ServiceComponents -ServiceDirectory $serviceOutput -Destination $serviceComponents

$msiName = "NyanDesk-$Version.msi"
$msiPath = Join-Path $installerOutput $msiName
Write-Host 'Building MSI package...' -ForegroundColor Cyan
& $Wix build (Join-Path $root 'build/installer/Package.wxs') $serviceComponents `
    -arch x64 `
    -pdbtype none `
    -d VersionLabel=$Version `
    -d MsiVersion=$msiVersion `
    -d DesktopDir=$desktopOutput `
    -d ServiceDir=$serviceOutput `
    -o $msiPath
if ($LASTEXITCODE -ne 0) { throw 'MSI build failed.' }

Remove-Item -LiteralPath $wixWorking -Recurse -Force

Copy-Item (Join-Path $root 'LICENSE') $installerOutput -Force
Copy-Item (Join-Path $root 'docs/THIRD_PARTY_NOTICES.md') $installerOutput -Force
Copy-Item (Join-Path $root 'build/installer/README.txt') $installerOutput -Force

$sdkVersion = (& $Dotnet --version).Trim()
$commit = (& git -C $root rev-parse --short=6 HEAD 2>$null)
$branch = (& git -C $root rev-parse --abbrev-ref HEAD 2>$null)
if (-not $commit) { $commit = 'unknown' }
if (-not $branch) { $branch = 'unknown' }
$dirtyLines = & git -C $root status --porcelain --untracked-files=no 2>$null
$gitDirty = -not [string]::IsNullOrWhiteSpace(($dirtyLines | Out-String))

$provenance = [ordered]@{
    schemaVersion = 1
    product = 'NyanDesk'
    version = $Version
    configuration = $Configuration
    runtimeIdentifier = 'win-x64'
    selfContained = $true
    dotnetSdk = $sdkVersion
    gitCommit = $commit
    gitBranch = $branch
    gitDirty = $gitDirty
    builtAtUtc = (Get-Date).ToUniversalTime().ToString('o')
    builder = [System.Environment]::UserName
    installer = $msiName
    installerVersion = $msiVersion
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
Write-Host "MSI: $msiPath"
Write-Host 'Install (elevated):'
Write-Host ("  msiexec /i `"{0}`" /qn" -f $msiPath)
Write-Host 'Uninstall (elevated):'
Write-Host '  Settings > Apps > NyanDesk > Uninstall'
Write-Host ("  msiexec /x `"{0}`" /qn" -f $msiPath)
