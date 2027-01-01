<#
.SYNOPSIS
    Builds the NyanDesk native capture probe (C++20 / MSVC).

.DESCRIPTION
    Configures CMake with the Visual Studio 2026 generator, builds Release x64,
    and runs the display enumeration probe. Build output stays under
    artifacts/native/ so it is not mixed with the shipping MSI.

.PARAMETER Configuration
    CMake build configuration. Defaults to Release.

.PARAMETER SkipProbe
    Build the native library and probe executable without running the display
    enumeration probe. Used by packaging builds that do not need a desktop session.
#>
[CmdletBinding()]
param(
    [string]$Configuration = 'Release',

    [switch]$SkipProbe
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$source = Join-Path $root 'src/native'
$build = Join-Path $root 'artifacts/native'

Write-Host "Configuring NyanDesk native capture in $build" -ForegroundColor Cyan
& cmake -S $source -B $build -G 'Visual Studio 18 2026' -A x64
if ($LASTEXITCODE -ne 0) { throw 'CMake configure failed.' }

& cmake --build $build --config $Configuration
if ($LASTEXITCODE -ne 0) { throw 'Native build failed.' }

$library = Join-Path $build "NyanDesk.Capture/$Configuration/NyanDesk.Capture.dll"
if (-not (Test-Path $library) -or (Get-Item -LiteralPath $library).Length -le 0) {
    throw "Native capture library was not produced: $library"
}

$probe = Join-Path $build "NyanDesk.Capture/$Configuration/NyanDesk.CaptureProbe.exe"
if (-not (Test-Path $probe)) {
    throw "Capture probe was not produced: $probe"
}

Write-Host ''
Write-Host "Native library: $library" -ForegroundColor Green

if ($SkipProbe) {
    Write-Host 'Skipping display enumeration probe (-SkipProbe).' -ForegroundColor Yellow
    return
}

Write-Host 'Display enumeration:' -ForegroundColor Green
& $probe --list
if ($LASTEXITCODE -ne 0) {
    throw 'Capture probe failed to enumerate displays.'
}
