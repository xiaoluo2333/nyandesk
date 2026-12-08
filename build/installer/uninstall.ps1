<#
.SYNOPSIS
    Uninstalls NyanDesk.

.DESCRIPTION
    Requires an elevated PowerShell session. Stops and deletes the Windows
    service, removes URL protocol registrations, the installation directory
    and (unless -KeepData) the service data directory.

.PARAMETER InstallDir
    Installation directory. Defaults to %ProgramFiles%\NyanDesk.

.PARAMETER KeepData
    Keep %ProgramData%\NyanDesk (device identity and future local data).

.EXAMPLE
    pwsh ./build/installer/uninstall.ps1
#>
[CmdletBinding()]
param(
    [string]$InstallDir = (Join-Path $env:ProgramFiles 'NyanDesk'),
    [switch]$KeepData
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$serviceName = 'NyanDesk'

function Test-IsAdministrator {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = [Security.Principal.WindowsPrincipal]::new($identity)
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

if (-not (Test-IsAdministrator)) {
    throw 'Administrator rights are required to uninstall the NyanDesk service.'
}

$service = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
if ($service) {
    Write-Host 'Stopping NyanDesk service...'
    Stop-Service -Name $serviceName -Force -ErrorAction SilentlyContinue
    & sc.exe delete $serviceName | Out-Null
    for ($i = 0; $i -lt 20; $i++) {
        if (-not (Get-Service -Name $serviceName -ErrorAction SilentlyContinue)) { break }
        Start-Sleep -Milliseconds 250
    }
}

foreach ($scheme in @('nyandesk', 'xlrd')) {
    $key = "HKLM:\SOFTWARE\Classes\$scheme"
    if (Test-Path $key) {
        Remove-Item -Path $key -Recurse -Force
    }
}

if (Test-Path $InstallDir) {
    Write-Host "Removing $InstallDir"
    Remove-Item -Path $InstallDir -Recurse -Force
}

if (-not $KeepData) {
    $dataDir = Join-Path $env:ProgramData 'NyanDesk'
    if (Test-Path $dataDir) {
        Write-Host "Removing $dataDir"
        Remove-Item -Path $dataDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}

Write-Host 'NyanDesk was uninstalled.' -ForegroundColor Green
if ($KeepData) {
    Write-Host 'Device identity was kept in %ProgramData%\NyanDesk.'
}
