#Requires -Version 7.0
<#
Read-only capability check. Compile the probe separately from the product.
It never opens a verification prompt, locks the session or reads credentials.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
$sdk = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\UnionMetadata'
$metadata = Get-ChildItem -Path "$sdk\10.*\Windows.winmd" -File |
    Sort-Object { [version]$_.Directory.Name } -Descending | Select-Object -First 1
if (!$metadata) { throw 'Windows SDK metadata not found.' }
$dir = Join-Path $PSScriptRoot '..\..\target\diagnostics'
New-Item -ItemType Directory -Path $dir -Force | Out-Null
$exe = Join-Path $dir 'LocalVerification.exe'
& "$framework\csc.exe" /nologo /platform:x64 /target:exe "/out:$exe" `
    "/r:$framework\System.Runtime.dll" "/r:$framework\System.Runtime.WindowsRuntime.dll" "/r:$($metadata.FullName)" `
    (Join-Path $PSScriptRoot 'LocalVerification.cs')
if ($LASTEXITCODE -ne 0) { throw 'Probe build failed.' }

function Get-DeviceJoinFlags {
    # Keep account, tenant, and device identifiers out of all output.
    $flags = @{ AzureAdJoined = 'Unknown'; DomainJoined = 'Unknown' }
    & "$env:SystemRoot\System32\dsregcmd.exe" /status 2>$null | ForEach-Object {
        if ($_ -match '^\s*(AzureAdJoined|DomainJoined)\s*:\s*(YES|NO)\s*$') {
            $flags[$Matches[1]] = $Matches[2]
        }
    }
    if ($LASTEXITCODE -ne 0) { throw 'Device join status unavailable' }
    return $flags
}

$version = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion'
try { $join = Get-DeviceJoinFlags }
catch { $join = @{ AzureAdJoined = 'Unknown'; DomainJoined = 'Unknown' } }
$local = & $exe | ConvertFrom-Json
if ($LASTEXITCODE -ne 0 -or !$local) { throw 'Probe did not return a result.' }

# Presence of WinRT metadata does not imply a supported Windows unlock API.
[pscustomobject]@{
    Edition = $version.EditionID
    Release = $version.DisplayVersion
    Build = $version.CurrentBuildNumber
    EntraJoined = $join.AzureAdJoined
    DomainJoined = $join.DomainJoined
    LocalAppVerification = $local.LocalAppVerification
    DeprecatedCompanionTypePresent = $local.DeprecatedCompanionTypePresent
} | ConvertTo-Json
