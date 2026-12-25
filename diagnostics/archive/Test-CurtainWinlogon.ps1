<#
Live LocalSystem probe for AstraFerry's zero-topology-change privacy curtain:
  Phase 1 (WinSta0\Default):
    - Verifies LocalSystem + TokenUIAccess=1 yields ZBID_UIACCESS without self-signed certificates.
    - Verifies MagShowSystemCursor(FALSE) hides the physical cursor while FFmpeg gdigrab -draw_mouse 1 still draws it.
    - Displays a 6-second full-screen black curtain (Esc exits immediately; Win key is NOT swallowed so you can verify
      whether the Windows 11 Start Menu stays hidden behind ZBID_UIACCESS).
  Phase 2 (WinSta0\Winlogon):
    - Waits for you to trigger a UAC prompt or press Win+L (then Space on Win11 lock screen).
    - Spawns a 4-second ZBID_UIACCESS + WDA_EXCLUDEFROMCAPTURE + MagShowSystemCursor(FALSE) curtain on WinSta0\Winlogon.
    - Verifies FFmpeg gdigrab on Winlogon captures real UAC/LogonUI pixels right through the black curtain.
    - Automatically lifts after 4 seconds (or immediately on Esc) and ALWAYS removes the temporary service on exit.
#>
[CmdletBinding()]
param(
    [switch]$Elevated
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$diagDir = Join-Path $root 'target\diagnostics'
New-Item -ItemType Directory -Path $diagDir -Force | Out-Null

$exe = Join-Path $diagDir 'CurtainWinlogonProbe.exe'
$log = Join-Path $diagDir 'curtain-winlogon-probe.log'
$ffmpeg = Join-Path $root 'dist\ffmpeg.exe'

$framework = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
& "$framework\csc.exe" /nologo /platform:x64 /warn:4 /target:exe "/out:$exe" `
    "/r:$framework\System.ServiceProcess.dll" `
    "/r:$framework\System.Windows.Forms.dll" `
    "/r:$framework\System.Drawing.dll" `
    (Join-Path $PSScriptRoot 'CurtainWinlogonProbe.cs')
if ($LASTEXITCODE -ne 0) { throw 'CurtainWinlogonProbe compile failed.' }

$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    if ($Elevated) { throw 'Administrator privileges are required to register the temporary LocalSystem probe service.' }
    Write-Host 'Requesting Administrator elevation for temporary LocalSystem curtain probe...'
    $proc = Start-Process -FilePath 'powershell.exe' -Verb RunAs -PassThru -Wait `
        -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $PSCommandPath, '-Elevated')
    if (Test-Path -LiteralPath $log) {
        Write-Host '=== Probe Log ==='
        Get-Content -LiteralPath $log -Encoding UTF8
    }
    exit $proc.ExitCode
}

$svcName = 'RemoteInputCurtainProbe'
if (Test-Path -LiteralPath $log) { Remove-Item -LiteralPath $log -Force }
New-Item -ItemType File -Path $log -Force | Out-Null

& sc.exe stop $svcName 2>$null | Out-Null
& sc.exe delete $svcName 2>$null | Out-Null
Start-Sleep -Milliseconds 400

try {
    Write-Host ''
    Write-Host '======================================================================' -ForegroundColor Cyan
    Write-Host '  星渡 遮罩模式三项核心能力实机探针（临时 LocalSystem 服务）' -ForegroundColor Green
    Write-Host '  阶段 1（马上开始，6 秒自动恢复，按 Esc 随时退出）：' -ForegroundColor Yellow
    Write-Host '    - 屏幕全黑后，晃动鼠标看物理屏是否彻底无鼠标；' -ForegroundColor Yellow
    Write-Host '    - 按一下 Win 键，看开始菜单/任务栏是否被完全盖在黑幕后。' -ForegroundColor Yellow
    Write-Host '  阶段 2（等阶段 1 恢复后，60 秒内操作）：' -ForegroundColor Yellow
    Write-Host '    - 触发一次 UAC（或按 Win+L 再按空格到输 PIN 界面）；' -ForegroundColor Yellow
    Write-Host '    - 观察 Winlogon 安全桌面是否黑屏 4 秒后自动恢复（按 Esc 可立刻退）。' -ForegroundColor Yellow
    Write-Host '======================================================================' -ForegroundColor Cyan
    Write-Host ''
    Start-Sleep -Seconds 2

    $binPath = "`"$exe`" --service `"$log`" `"$ffmpeg`""
    New-Service -Name $svcName -BinaryPathName $binPath -StartupType Manual | Out-Null
    Start-Service -Name $svcName

    $printed = 0
    $deadline = (Get-Date).AddSeconds(110)
    $done = $false
    while ((Get-Date) -lt $deadline -and -not $done) {
        Start-Sleep -Milliseconds 250
        if (Test-Path -LiteralPath $log) {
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
    Write-Host 'Cleaning up temporary service RemoteInputCurtainProbe...'
    & sc.exe stop $svcName 2>$null | Out-Null
    Start-Sleep -Milliseconds 400
    & sc.exe delete $svcName 2>$null | Out-Null
    Write-Host 'Cleanup complete.'
}
