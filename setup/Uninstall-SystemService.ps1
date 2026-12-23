#Requires -RunAsAdministrator
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$serviceName = 'RemoteInputHostService'
$serviceRoot = Join-Path ([Environment]::GetFolderPath('ProgramFiles')) 'RemoteInput\Service'

. (Join-Path $PSScriptRoot 'ServicePayload.ps1')

try {
    # Reject unexpected content before changing the service registration.
    if (Test-Path -LiteralPath $serviceRoot) {
        $null = Get-ServiceRemovalPlan $serviceRoot
    }
    $existing = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
    if ($existing) {
        Write-Host "Stopping service $serviceName"
        if ($existing.Status -ne 'Stopped') {
            & sc.exe stop $serviceName 2>&1 | Out-Null
            for ($i = 0; $i -lt 25; $i++) {
                $svc = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
                if (-not $svc -or $svc.Status -eq 'Stopped') { break }
                Start-Sleep -Milliseconds 400
            }
        }
        $existing.Refresh()
        if ($existing.Status -ne 'Stopped') { throw 'Service did not stop. Registration preserved.' }
        Write-Host "Deleting service $serviceName"
        & sc.exe delete $serviceName 2>&1 | Out-Null
        for ($i = 0; $i -lt 20; $i++) {
            if (-not (Get-Service -Name $serviceName -ErrorAction SilentlyContinue)) { break }
            Start-Sleep -Milliseconds 300
        }
        if (Get-Service -Name $serviceName -ErrorAction SilentlyContinue) {
            throw "Service $serviceName could not be deleted. Close Services MMC and retry."
        }
    } else {
        Write-Host "Service $serviceName is not registered."
    }

    if (Test-Path -LiteralPath $serviceRoot -PathType Container) {
        Write-Host "Removing $serviceRoot"
        for ($attempt = 0; $attempt -lt 10; $attempt++) {
            try {
                $parent = Split-Path -Parent $serviceRoot
                if ($parent -ne (Join-Path ([Environment]::GetFolderPath('ProgramFiles')) 'RemoteInput') -or
                    (Split-Path -Leaf $serviceRoot) -ne 'Service') { throw 'Unexpected service path' }
                $plan = Get-ServiceRemovalPlan $serviceRoot
                $files = $plan.Files
                $dirs = $plan.Directories
                foreach ($file in $files) { [IO.File]::Delete($file) }
                foreach ($dir in $dirs) {
                    if ($dir -ne $serviceRoot) { [IO.Directory]::Delete($dir, $false) }
                }
                [IO.Directory]::Delete($serviceRoot, $false)
                break
            } catch {
                if ($attempt -eq 9) { throw }
                Start-Sleep -Milliseconds 300
            }
        }
    }

    Write-Host "Uninstalled $serviceName and cleaned up $serviceRoot"
    exit 0
} catch {
    Write-Error ("Uninstall failed at line {0}: {1}" -f $_.InvocationInfo.ScriptLineNumber, $_.Exception.Message)
    exit 1
}
