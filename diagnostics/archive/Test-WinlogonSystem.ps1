<#
Temporary LocalSystem probe for Windows 11 WinSta0\Winlogon capture & SendInput verification.
Creates a temporary manual LocalSystem service, waits for one manual Win+L lock/unlock cycle,
records pixel stats (never saves screenshots) and SendInput results, and ALWAYS deletes the service on exit.
#>
[CmdletBinding()]
param(
    [switch]$Elevated
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$diagDir = Join-Path $root 'target\diagnostics'
New-Item -ItemType Directory -Path $diagDir -Force | Out-Null

$exe = Join-Path $diagDir 'WinlogonProbe.exe'
$log = Join-Path $diagDir 'winlogon-probe.log'
$ffmpeg = Join-Path $root 'dist\ffmpeg.exe'

$framework = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
& "$framework\csc.exe" /nologo /platform:x64 /warn:4 /target:exe "/out:$exe" `
    "/r:$framework\System.ServiceProcess.dll" `
    (Join-Path $PSScriptRoot 'WinlogonProbe.cs')
if ($LASTEXITCODE -ne 0) { throw 'WinlogonProbe compile failed.' }

$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    if ($Elevated) { throw 'Administrator privileges are required to register the temporary LocalSystem probe service.' }
    Write-Host 'Requesting Administrator elevation for temporary LocalSystem probe...'
    $proc = Start-Process -FilePath 'powershell.exe' -Verb RunAs -PassThru -Wait `
        -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $PSCommandPath, '-Elevated')
    if (Test-Path $log) {
        Write-Host '=== Probe Log ==='
        Get-Content -LiteralPath $log -Encoding UTF8
    }
    exit $proc.ExitCode
}

$svcName = 'RemoteInputWinlogonProbe'
if (Test-Path $log) { Remove-Item -LiteralPath $log -Force }
New-Item -ItemType File -Path $log -Force | Out-Null

# Clean any leftover service from a previous interrupted run
& sc.exe stop $svcName 2>$null | Out-Null
& sc.exe delete $svcName 2>$null | Out-Null
Start-Sleep -Milliseconds 400

try {
    $binPath = "`"$exe`" --service `"$log`" `"$ffmpeg`""
    New-Service -Name $svcName -BinaryPathName $binPath -StartupType Manual | Out-Null

    Start-Service -Name $svcName

    Write-Host ''
    Write-Host '============================================================' -ForegroundColor Cyan
    Write-Host '  临时 LocalSystem 探针已启动！' -ForegroundColor Green
    Write-Host '  请现在按 Win + L 锁屏，等 4 秒（观察是否自动抬起锁屏并' -ForegroundColor Yellow
    Write-Host '  在 PIN 框闪一下圆点后自动清除），再输入你的 PIN 解锁。' -ForegroundColor Yellow
    Write-Host '============================================================' -ForegroundColor Cyan
    Write-Host ''

    $printed = 0
    $deadline = (Get-Date).AddSeconds(105)
    $done = $false
    while ((Get-Date) -lt $deadline -and -not $done) {
        Start-Sleep -Milliseconds 300
        if (Test-Path $log) {
            $lines = @(Get-Content -LiteralPath $log -Encoding UTF8 -ErrorAction SilentlyContinue)
            for ($i = $printed; $i -lt $lines.Count; $i++) {
                Write-Host $lines[$i]
                if ($lines[$i] -match 'SERVICE_DONE|RETURNED_TO_DEFAULT') {
                    $done = $true
                }
            }
            $printed = $lines.Count
        }
    }
} finally {
    Write-Host ''
    Write-Host 'Cleaning up temporary service RemoteInputWinlogonProbe...'
    & sc.exe stop $svcName 2>$null | Out-Null
    Start-Sleep -Milliseconds 400
    & sc.exe delete $svcName 2>$null | Out-Null
    Write-Host 'Cleanup complete.'
}
