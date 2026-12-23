#Requires -RunAsAdministrator
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$HostDirectory
)

$ErrorActionPreference = 'Stop'
$serviceName = 'RemoteInputHostService'
$serviceRoot = Join-Path ([Environment]::GetFolderPath('ProgramFiles')) 'RemoteInput\Service'
$log = Join-Path $serviceRoot 'install.log'
$serviceCreated = $false
$replacing = $false
$stageOwned = $false
. (Join-Path $PSScriptRoot 'ServicePayload.ps1')
Assert-PlainServicePath (Split-Path -Parent $serviceRoot)
if (Test-Path -LiteralPath $serviceRoot) {
    Assert-PlainServicePath $serviceRoot
    foreach ($entry in [IO.Directory]::GetFileSystemEntries($serviceRoot)) { Assert-PlainServicePath $entry }
}

function Write-ServiceStatus([string]$Text) {
    Write-Host $Text
    if (Test-Path -LiteralPath $serviceRoot -PathType Container) {
        Add-Content -LiteralPath $log -Value ("$(Get-Date -Format s) $Text") -Encoding UTF8
    }
}

function Set-StrictServiceAcl([string]$Path) {
    $acl = New-Object System.Security.AccessControl.DirectorySecurity
    $acl.SetAccessRuleProtection($true, $false)
    $inherit = [System.Security.AccessControl.InheritanceFlags]::ContainerInherit -bor [System.Security.AccessControl.InheritanceFlags]::ObjectInherit
    $none = [System.Security.AccessControl.PropagationFlags]::None
    $allow = [System.Security.AccessControl.AccessControlType]::Allow

    $systemSid = New-Object System.Security.Principal.SecurityIdentifier([System.Security.Principal.WellKnownSidType]::LocalSystemSid, $null)
    $adminsSid = New-Object System.Security.Principal.SecurityIdentifier([System.Security.Principal.WellKnownSidType]::BuiltinAdministratorsSid, $null)
    $usersSid = New-Object System.Security.Principal.SecurityIdentifier([System.Security.Principal.WellKnownSidType]::BuiltinUsersSid, $null)

    $acl.AddAccessRule((New-Object System.Security.AccessControl.FileSystemAccessRule($systemSid, [System.Security.AccessControl.FileSystemRights]::FullControl, $inherit, $none, $allow)))
    $acl.AddAccessRule((New-Object System.Security.AccessControl.FileSystemAccessRule($adminsSid, [System.Security.AccessControl.FileSystemRights]::FullControl, $inherit, $none, $allow)))
    $acl.AddAccessRule((New-Object System.Security.AccessControl.FileSystemAccessRule($usersSid, [System.Security.AccessControl.FileSystemRights]::ReadAndExecute, $inherit, $none, $allow)))
    Set-Acl -LiteralPath $Path -AclObject $acl
}

function Remove-ExistingService([string]$Name) {
    $existing = Get-Service -Name $Name -ErrorAction SilentlyContinue
    if (-not $existing) {
        return
    }
    Write-ServiceStatus "Stopping existing service $Name"
    if ($existing.Status -ne 'Stopped') {
        & sc.exe stop $Name 2>&1 | Out-Null
        for ($i = 0; $i -lt 25; $i++) {
            $svc = Get-Service -Name $Name -ErrorAction SilentlyContinue
            if (-not $svc -or $svc.Status -eq 'Stopped') { break }
            Start-Sleep -Milliseconds 400
        }
    }
    Write-ServiceStatus "Removing existing service $Name"
    & sc.exe delete $Name 2>&1 | Out-Null
    for ($i = 0; $i -lt 20; $i++) {
        if (-not (Get-Service -Name $Name -ErrorAction SilentlyContinue)) { break }
        Start-Sleep -Milliseconds 300
    }
    if (Get-Service -Name $Name -ErrorAction SilentlyContinue) {
        throw "Existing service $Name could not be removed. Close any tools inspecting Services and retry."
    }
}

try {
    if (-not [Environment]::Is64BitProcess -or $env:PROCESSOR_ARCHITECTURE -ne 'AMD64') {
        throw 'Requires Windows x64'
    }

    $rawDir = ($HostDirectory -as [string]).Trim().Trim('"')
    if ([string]::IsNullOrWhiteSpace($rawDir)) {
        throw 'HostDirectory is required'
    }
    if ($rawDir -notmatch '^[A-Za-z]:\\') {
        throw "HostDirectory must be a local drive path: $rawDir"
    }
    if ($rawDir.Contains('..')) {
        throw "HostDirectory must not contain '..': $rawDir"
    }
    $resolvedDir = [IO.Path]::GetFullPath($rawDir).TrimEnd('\')
    if (-not (Test-Path -LiteralPath $resolvedDir -PathType Container)) {
        throw "HostDirectory does not exist: $resolvedDir"
    }

    New-Item -ItemType Directory -Path $serviceRoot -Force | Out-Null
    Set-StrictServiceAcl -Path $serviceRoot
    $runtime = Join-Path $serviceRoot 'Runtime'
    if (Test-Path -LiteralPath $runtime) { throw 'Uninstall the previous protected service before reinstalling.' }
    $stage = Join-Path $serviceRoot ("stage-" + [guid]::NewGuid().ToString('N'))
    $expected = [IO.File]::ReadAllLines((Join-Path $PSScriptRoot 'service.sha256'))
    Copy-VerifiedServicePayload $resolvedDir $stage $expected
    $stageOwned = $true
    Set-StrictServiceAcl -Path $stage
    [IO.File]::WriteAllLines((Join-Path $stage 'service.sha256'),$expected,[Text.Encoding]::ASCII)
    $replacing = $true
    Remove-ExistingService -Name $serviceName
    [IO.Directory]::Move($stage,$runtime)
    $stageOwned = $false
    $destServiceExe = Join-Path $runtime 'remote-input-service.exe'
    $configuredFile = Join-Path $serviceRoot 'configured'
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    if (Test-Path -LiteralPath $configuredFile) {Remove-Item -LiteralPath $configuredFile -Force}

    Write-ServiceStatus "Registering Windows Service $serviceName (LocalSystem, Manual)"
    $binPath = "`"$destServiceExe`" --service"
    New-Service -Name $serviceName `
        -BinaryPathName $binPath `
        -DisplayName 'Remote Input Host Service' `
        -Description 'Runs Remote Input host in the active console session for Windows lock screen PIN and UAC support.' `
        -StartupType Manual | Out-Null
    $serviceCreated = $true

    Write-ServiceStatus "Starting $serviceName to verify service health"
    Start-Service -Name $serviceName
    $svc = Get-Service -Name $serviceName
    $svc.WaitForStatus('Running', [TimeSpan]::FromSeconds(10))
    if ($svc.Status -ne 'Running') {
        throw "Service $serviceName did not reach Running state (status=$($svc.Status))"
    }

    [IO.File]::WriteAllText($configuredFile, "protected-v1`r`n", $utf8NoBom)
    $markerAcl = New-Object System.Security.AccessControl.FileSecurity
    $markerAcl.SetAccessRuleProtection($false, $false)
    Set-Acl -LiteralPath $configuredFile -AclObject $markerAcl

    Write-ServiceStatus "Verified $serviceName is Running and pinned to $runtime"
    exit 0
} catch {
    Write-ServiceStatus ("Failure at line {0}: {1}" -f $_.InvocationInfo.ScriptLineNumber, $_.Exception.Message)
    if ($stageOwned) {
        try { Remove-ServiceStage $serviceRoot $stage }
        catch { Write-Warning "Staging cleanup failed: $_" }
    }
    if ($serviceCreated) {
        try {
            & sc.exe stop $serviceName 2>&1 | Out-Null
            Start-Sleep -Milliseconds 400
            & sc.exe delete $serviceName 2>&1 | Out-Null
        } catch {
            Write-ServiceStatus 'Rollback cleanup encountered an error.'
        }
    }
    $marker = Join-Path $serviceRoot 'configured'
    if ($replacing -and (Test-Path -LiteralPath $marker -PathType Leaf)) {
        Remove-Item -LiteralPath $marker -Force -ErrorAction SilentlyContinue
    }
    exit 1
}
