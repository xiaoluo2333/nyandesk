<#
.SYNOPSIS
    Installs NyanDesk (Windows service + optional desktop shell).

.DESCRIPTION
    Requires an elevated PowerShell session. Copies published files to
    %ProgramFiles%\NyanDesk, registers the NyanDesk service with a minimal
    privilege set, optionally registers the nyandesk:// and xlrd:// URL
    protocols, and starts the service.

.PARAMETER ServiceSourceDir
    Directory containing NyanDesk.Service.exe (usually the publish output).

.PARAMETER DesktopSourceDir
    Optional directory containing NyanDesk.Desktop.exe and its dependencies.

.PARAMETER InstallDir
    Installation directory. Defaults to %ProgramFiles%\NyanDesk.

.PARAMETER NoStart
    Do not start the service after installation.

.EXAMPLE
    pwsh ./build/installer/install.ps1 -ServiceSourceDir ./dist_windows/0.0.1-alpha-abc123/service -DesktopSourceDir ./dist_windows/0.0.1-alpha-abc123/desktop
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$ServiceSourceDir,

    [string]$DesktopSourceDir,

    [string]$InstallDir = (Join-Path $env:ProgramFiles 'NyanDesk'),

    [switch]$NoStart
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
    throw 'Administrator rights are required to install the NyanDesk service.'
}

$serviceSource = (Resolve-Path $ServiceSourceDir).Path
$serviceExeSource = Join-Path $serviceSource 'NyanDesk.Service.exe'
if (-not (Test-Path $serviceExeSource)) {
    throw "NyanDesk.Service.exe was not found in $serviceSource."
}

$desktopSource = $null
if ($DesktopSourceDir) {
    $desktopSource = (Resolve-Path $DesktopSourceDir).Path
    if (-not (Test-Path (Join-Path $desktopSource 'NyanDesk.Desktop.exe'))) {
        throw "NyanDesk.Desktop.exe was not found in $desktopSource."
    }
}

Write-Host "Installing NyanDesk to $InstallDir" -ForegroundColor Cyan
New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null

# Remove a previous service so the binary path and privileges are recreated cleanly.
$existing = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
if ($existing) {
    Write-Host 'Stopping existing NyanDesk service...'
    Stop-Service -Name $serviceName -Force -ErrorAction SilentlyContinue
    & sc.exe delete $serviceName | Out-Null
    for ($i = 0; $i -lt 20; $i++) {
        if (-not (Get-Service -Name $serviceName -ErrorAction SilentlyContinue)) { break }
        Start-Sleep -Milliseconds 250
    }
}

Copy-Item -Path (Join-Path $serviceSource '*') -Destination $InstallDir -Recurse -Force
if ($desktopSource) {
    Copy-Item -Path (Join-Path $desktopSource '*') -Destination $InstallDir -Recurse -Force
}

$serviceExe = Join-Path $InstallDir 'NyanDesk.Service.exe'
Write-Host 'Registering Windows service...'
New-Service `
    -Name $serviceName `
    -BinaryPathName ('"{0}"' -f $serviceExe) `
    -DisplayName 'NyanDesk Service' `
    -Description 'NyanDesk device identity, local IPC and future remote-session service.' `
    -StartupType Automatic | Out-Null

# Minimal privileges per SPEC section 5.3. Some names may be unavailable on older builds;
# report but do not fail the installation.
$privileges = @(
    'SeChangeNotifyPrivilege',
    'SeAuditPrivilege',
    'SeImpersonatePrivilege',
    'SeTcbPrivilege',
    'SeAssignPrimaryTokenPrivilege',
    'SeIncreaseQuotaPrivilege',
    'SeShutdownPrivilege'
) -join '/'
$privsOutput = & sc.exe privs $serviceName $privileges 2>&1
if ($LASTEXITCODE -ne 0) {
    Write-Warning "Could not apply the minimal privilege set: $privsOutput"
}

if ($desktopSource) {
    $desktopExe = Join-Path $InstallDir 'NyanDesk.Desktop.exe'
    foreach ($scheme in @('nyandesk', 'xlrd')) {
        $key = "HKLM:\SOFTWARE\Classes\$scheme"
        New-Item -Path $key -Force | Out-Null
        Set-ItemProperty -Path $key -Name '(Default)' -Value 'URL:NyanDesk Protocol'
        Set-ItemProperty -Path $key -Name 'URL Protocol' -Value '' -Type String
        New-Item -Path (Join-Path $key 'shell\open\command') -Force | Out-Null
        Set-ItemProperty -Path (Join-Path $key 'shell\open\command') -Name '(Default)' -Value ('"{0}" "%1"' -f $desktopExe)
    }
    Write-Host 'Registered nyandesk:// and xlrd:// protocols.'
}

if (-not $NoStart) {
    Write-Host 'Starting NyanDesk service...'
    Start-Service -Name $serviceName
    (Get-Service -Name $serviceName).WaitForStatus('Running', [TimeSpan]::FromSeconds(15))
    Write-Host 'NyanDesk service is running.' -ForegroundColor Green

    try {
        $identityOutput = & $serviceExe --query-identity 2>&1
        if ($LASTEXITCODE -eq 0) {
            Write-Host 'Device identity:'
            $identityOutput | ForEach-Object { Write-Host "  $_" }
        }
        else {
            Write-Warning 'Service started but the device identity could not be queried yet.'
        }
    }
    catch {
        Write-Warning "Device identity query failed: $($_.Exception.Message)"
    }
}

Write-Host ''
Write-Host 'Installation complete.' -ForegroundColor Green
Write-Host 'Uninstall with: pwsh ./build/installer/uninstall.ps1'
