<#
.SYNOPSIS
    NyanDesk dependency license gate.

.DESCRIPTION
    Scans every obj/project.assets.json in the repository, reads the resolved
    NuGet package graph (including transitive dependencies), inspects each
    package's .nuspec license metadata and fails when a license is missing or
    outside the allowlist defined in approved-packages.json.

    Platform SDK packages listed in platformSdkPackagePrefixes are reported as
    "Platform-SDK-Exception" per SPEC section 3.2.

.PARAMETER Root
    Repository root. Defaults to two levels above this script.

.PARAMETER Output
    Report path. Defaults to <Root>/artifacts/license-report.json.

.EXAMPLE
    pwsh ./tools/license-gate/license-gate.ps1
#>
[CmdletBinding()]
param(
    [string]$Root,
    [string]$Output,
    [switch]$AllowMissingAssets
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

if (-not $Root) {
    $Root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
}
$Root = (Resolve-Path $Root).Path

$configPath = Join-Path $PSScriptRoot 'approved-packages.json'
$config = Get-Content -Path $configPath -Raw | ConvertFrom-Json
$allowlist = @($config.allowlist | ForEach-Object { $_.ToLowerInvariant() })
$platformPrefixes = @($config.platformSdkPackagePrefixes | ForEach-Object { $_.ToLowerInvariant() })
$overrides = @{}
if ($config.PSObject.Properties.Name -contains 'licenseOverrides') {
    foreach ($prop in $config.licenseOverrides.PSObject.Properties) {
        $overrides[$prop.Name.ToLowerInvariant()] = [string]$prop.Value
    }
}

function Test-AllowedSpdxExpression {
    param([string]$Expression)

    if ([string]::IsNullOrWhiteSpace($Expression)) { return $false }
    $normalized = $Expression.Trim()
    # Strip optional "+" suffixes and parentheses; evaluate token by token.
    $tokens = [regex]::Split($normalized, '[\s()]+') | Where-Object { $_ -ne '' }
    $sawLicense = $false
    foreach ($token in $tokens) {
        $upper = $token.ToUpperInvariant()
        if ($upper -in @('AND', 'OR', 'WITH')) { continue }
        $sawLicense = $true
        $t = $token.TrimEnd('+').ToLowerInvariant()
        if (-not ($allowlist -contains $t)) {
            return $false
        }
    }
    return $sawLicense
}

function Get-NuspecLicense {
    param([string]$NuspecPath)

    $xml = New-Object System.Xml.XmlDocument
    $xml.Load($NuspecPath)
    $licenseNode = $xml.SelectSingleNode("/*[local-name()='package']/*[local-name()='metadata']/*[local-name()='license']")
    if ($null -ne $licenseNode) {
        $type = $licenseNode.GetAttribute('type')
        if ($type -eq 'expression') {
            return @{ Kind = 'expression'; Value = $licenseNode.InnerText.Trim() }
        }
        if ($type -eq 'file') {
            return @{ Kind = 'file'; Value = $licenseNode.InnerText.Trim() }
        }
    }

    $urlNode = $xml.SelectSingleNode("/*[local-name()='package']/*[local-name()='metadata']/*[local-name()='licenseUrl']")
    if ($null -ne $urlNode -and -not [string]::IsNullOrWhiteSpace($urlNode.InnerText)) {
        return @{ Kind = 'url'; Value = $urlNode.InnerText.Trim() }
    }
    return @{ Kind = 'missing'; Value = '' }
}

function Find-NuspecPath {
    param(
        [string[]]$PackageFolders,
        [string]$PackageId,
        [string]$Version
    )

    $idLower = $PackageId.ToLowerInvariant()
    foreach ($folder in $PackageFolders) {
        if (-not (Test-Path $folder)) { continue }
        $candidate = Join-Path (Join-Path $folder $idLower) (Join-Path $Version ("{0}.nuspec" -f $idLower))
        if (Test-Path $candidate) { return (Resolve-Path $candidate).Path }
    }
    return $null
}

$assetsFiles = Get-ChildItem -Path $Root -Filter 'project.assets.json' -Recurse -File -ErrorAction SilentlyContinue |
    Where-Object {
        $_.FullName -notmatch '[\\/](\.git|spec_agent|artifacts|node_modules)[\\/]' -and
        $_.FullName -match '[\\/]obj[\\/]'
    }

if (-not $assetsFiles -or @($assetsFiles).Count -eq 0) {
    if ($AllowMissingAssets) {
        Write-Warning 'No project.assets.json found; skipping license gate.'
        return
    }
    throw 'No project.assets.json found. Run dotnet restore before the license gate.'
}

$rows = @{}
$violations = New-Object System.Collections.Generic.List[string]
$unknown = New-Object System.Collections.Generic.List[string]

foreach ($assetsFile in $assetsFiles) {
    $assets = Get-Content -Path $assetsFile.FullName -Raw | ConvertFrom-Json
    $packageFolders = @()
    if ($assets.PSObject.Properties.Name -contains 'packageFolders') {
        $packageFolders = @($assets.packageFolders.PSObject.Properties.Name)
    }

    if (-not ($assets.PSObject.Properties.Name -contains 'libraries')) { continue }
    foreach ($libProp in $assets.libraries.PSObject.Properties) {
        $lib = $libProp.Value
        if ($lib.type -ne 'package') { continue }

        $parts = $libProp.Name.Split('/')
        if ($parts.Count -lt 2) { continue }
        $packageId = $parts[0]
        $version = $parts[1]
        $key = ('{0}/{1}' -f $packageId, $version).ToLowerInvariant()
        if ($rows.ContainsKey($key)) { continue }

        $spdx = $null
        $status = 'allowed'
        $detail = ''

        $nuspecPath = Find-NuspecPath -PackageFolders $packageFolders -PackageId $packageId -Version $version
        $license = $null
        if ($null -ne $nuspecPath) {
            $license = Get-NuspecLicense -NuspecPath $nuspecPath
        }

        $idLower = $packageId.ToLowerInvariant()
        $platformMatch = $platformPrefixes | Where-Object { $idLower.StartsWith($_) } | Select-Object -First 1

        if ($overrides.ContainsKey($idLower)) {
            $spdx = $overrides[$idLower]
            $status = 'allowed'
            $detail = 'licenseOverride'
        }
        elseif ($platformMatch) {
            $spdx = 'Platform-SDK-Exception'
            $status = 'allowed'
            $detail = 'platformSdkPrefix'
        }
        elseif ($null -ne $license -and $license.Kind -eq 'expression' -and (Test-AllowedSpdxExpression $license.Value)) {
            $spdx = $license.Value
        }
        elseif ($null -ne $license -and $license.Kind -eq 'expression') {
            $spdx = $license.Value
            $status = 'violation'
            $detail = 'outside allowlist'
        }
        elseif ($null -ne $license -and $license.Kind -eq 'file') {
            $spdx = 'Unknown'
            $status = 'violation'
            $detail = 'file-based license requires explicit override'
        }
        else {
            $spdx = 'Unknown'
            $status = 'violation'
            $detail = 'missing license metadata'
        }

        if ($status -ne 'allowed') {
            $violations.Add(('{0} {1}: {2} ({3})' -f $packageId, $version, $spdx, $detail))
        }
        if ($spdx -eq 'Unknown') {
            $unknown.Add(('{0} {1}' -f $packageId, $version))
        }

        $rows[$key] = [ordered]@{
            id = $packageId
            version = $version
            spdx = $spdx
            status = $status
            detail = $detail
            assetsFile = $assetsFile.FullName.Substring($Root.Length).TrimStart('\', '/')
        }
    }
}

if (-not $Output) {
    $Output = Join-Path $Root 'artifacts\license-report.json'
}
$outputDir = Split-Path -Parent $Output
if ($outputDir -and -not (Test-Path $outputDir)) {
    New-Item -ItemType Directory -Path $outputDir -Force | Out-Null
}

$report = [ordered]@{
    generatedAtUtc = (Get-Date).ToUniversalTime().ToString('o')
    root = $Root
    allowlist = $allowlist
    packageCount = $rows.Count
    violationCount = $violations.Count
    packages = @($rows.Values | Sort-Object { $_.id }, { $_.version })
    violations = @($violations)
}
$report | ConvertTo-Json -Depth 8 | Set-Content -Path $Output -Encoding utf8

Write-Host ("License gate: {0} packages, {1} violations. Report: {2}" -f $rows.Count, $violations.Count, $Output)

if ($violations.Count -gt 0) {
    Write-Host 'Disallowed or unknown licenses:' -ForegroundColor Red
    foreach ($v in $violations) {
        Write-Host (" - {0}" -f $v) -ForegroundColor Red
    }
    throw ('License gate failed with {0} violation(s).' -f $violations.Count)
}

if ($unknown.Count -gt 0) {
    Write-Host ('Warning: {0} package(s) have unknown license metadata.' -f $unknown.Count) -ForegroundColor Yellow
}
