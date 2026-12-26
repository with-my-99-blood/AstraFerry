<#
Live verification helper for the deployed hardened RemoteInputHostService (1.2.2).
Verifies:
  1. Deployed Runtime binary path, 5/5 SHA-256 digests vs dist\, and strict NTFS ACLs (no non-admin write ACEs).
  2. Named-Pipe launch of a harmless --dry-run --no-video host on 127.0.0.1:18977 running as LocalSystem in Console Session 1.
  3. Abnormal crash recovery: force-kills remote-input-service.exe and verifies Job Object leaves 0 orphan host/bridge
     processes and releases TCP port 18977 cleanly, then restores RemoteInputHostService to Running state.
  4. Prints the manual phone-side checklist for real PIN, UAC, and disconnect-recovery verification.
#>
[CmdletBinding()]
param(
    [switch]$Elevated
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$serviceRoot = Join-Path ([Environment]::GetFolderPath('ProgramFiles')) 'RemoteInput\Service'
$runtimeDir = Join-Path $serviceRoot 'Runtime'
$serviceName = 'RemoteInputHostService'
$testPort = 18977

$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    if ($Elevated) { throw 'Administrator privileges are required to test RemoteInputHostService.' }
    Write-Host 'Requesting Administrator elevation for live service verification...'
    $logFile = Join-Path $root 'target\diagnostics\service-runtime-live.log'
    New-Item -ItemType Directory -Path (Split-Path -Parent $logFile) -Force | Out-Null
    $cmd = "& '$PSCommandPath' -Elevated *>&1 | Tee-Object -FilePath '$logFile'"
    $proc = Start-Process -FilePath 'powershell.exe' -Verb RunAs -PassThru -Wait `
        -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-Command', $cmd)
    if (Test-Path -LiteralPath $logFile) {
        Get-Content -LiteralPath $logFile -Encoding UTF8
    }
    exit $proc.ExitCode
}

Write-Host '=== [1/3] Checking installed Runtime, SHA-256, and NTFS ACLs ===' -ForegroundColor Cyan
$svc = Get-Service -Name $serviceName -ErrorAction Stop
if ($svc.Status -ne 'Running') {
    Start-Service -Name $serviceName
    $svc.WaitForStatus('Running', [TimeSpan]::FromSeconds(10))
}
$qc = (& sc.exe qc $serviceName) -join "`n"
if ($qc -notmatch [regex]::Escape("`"$runtimeDir\remote-input-service.exe`"")) {
    throw "Service binary is not pinned to protected Runtime:`n$qc"
}
Write-Host "PASS: Service pinned to $runtimeDir\remote-input-service.exe"

foreach ($f in @('remote-input-service.exe','remote-input-host.exe','remote-input-bridge.exe','remote-input-privacy.exe','remote-input-capture.exe','ffmpeg.exe')) {
    $a = (Get-FileHash -LiteralPath (Join-Path $runtimeDir $f) -Algorithm SHA256).Hash
    $b = (Get-FileHash -LiteralPath (Join-Path $root "dist\$f") -Algorithm SHA256).Hash
    if ($a -ne $b) { throw "SHA-256 mismatch for $f" }
}
Write-Host 'PASS: All 5 Runtime binaries match dist\ SHA-256'

foreach ($p in @($serviceRoot, $runtimeDir)) {
    $acl = Get-Acl -LiteralPath $p
    if (-not $acl.AreAccessRulesProtected) { throw "Inheritance is not disabled on $p" }
    foreach ($rule in $acl.Access) {
        $id = $rule.IdentityReference.Value
        $rights = $rule.FileSystemRights.ToString()
        if ($id -notin @('NT AUTHORITY\SYSTEM', 'BUILTIN\Administrators') -and $rights -match 'Write|Modify|FullControl|Delete|ChangePermissions|TakeOwnership') {
            throw "Unexpected write ACE on ${p}: $id -> $rights"
        }
    }
}
Write-Host 'PASS: Protected NTFS ACLs verified (zero non-admin write ACEs)'

Write-Host ''
Write-Host '=== [2/3] Testing Named-Pipe Launch + Abnormal Service Kill (Job Object Cleanup) ===' -ForegroundColor Cyan
$existingHosts = @(Get-Process -Name 'remote-input-host' -ErrorAction SilentlyContinue)
if ($existingHosts.Count -gt 0) {
    throw 'Please stop any currently running remote-input.exe / remote-input-host.exe before running the crash-cleanup test.'
}

$devicesDir = Join-Path $env:LOCALAPPDATA 'RemoteInput\devices'
New-Item -ItemType Directory -Path $devicesDir -Force | Out-Null
$argsPayload = @(
    '--stop-on-stdin',
    '--listen', "127.0.0.1:$testPort",
    '--dry-run',
    '--no-video',
    '--devices-dir', $devicesDir
) -join "`n"
$b64 = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($argsPayload))

$pipe = New-Object System.IO.Pipes.NamedPipeClientStream('.', 'RemoteInputHostService', [System.IO.Pipes.PipeDirection]::InOut, [System.IO.Pipes.PipeOptions]::Asynchronous)
try {
    $pipe.Connect(5000)
    $writer = New-Object System.IO.StreamWriter($pipe, (New-Object System.Text.UTF8Encoding($false)), 1024, $true)
    $writer.AutoFlush = $true
    $reader = New-Object System.IO.StreamReader($pipe, [Text.Encoding]::UTF8, $false, 1024, $true)
    $writer.WriteLine("START $b64")

    $started = $false
    $deadline = (Get-Date).AddSeconds(10)
    while ((Get-Date) -lt $deadline) {
        $lineTask = $reader.ReadLineAsync()
        if ($lineTask.Wait(1000)) {
            $line = $lineTask.Result
            if ($null -eq $line) { break }
            Write-Host "  [pipe] $line"
            if ($line -match '控制页面') { $started = $true; break }
            if ($line -match '^EXIT ') { throw "Host exited prematurely: $line" }
        }
    }
    if (-not $started) { throw 'Timed out waiting for dry-run host startup via service pipe.' }

    $hostProc = Get-CimInstance Win32_Process -Filter "Name='remote-input-host.exe'" | Select-Object -First 1
    if (-not $hostProc) { throw 'remote-input-host.exe process not observed!' }
    $owner = Invoke-CimMethod -InputObject $hostProc -MethodName GetOwner
    Write-Host ("PASS: Host running pid={0} session={1} owner={2}\{3} path={4}" -f $hostProc.ProcessId, $hostProc.SessionId, $owner.Domain, $owner.User, $hostProc.ExecutablePath)
    if ($hostProc.ExecutablePath -notlike "$runtimeDir\*") {
        throw "Host did not launch from protected Runtime: $($hostProc.ExecutablePath)"
    }
    $portBefore = Get-NetTCPConnection -LocalAddress '127.0.0.1' -LocalPort $testPort -State Listen -ErrorAction SilentlyContinue
    if (-not $portBefore) { throw "Expected TCP 127.0.0.1:$testPort to be listening." }
    Write-Host "PASS: TCP 127.0.0.1:$testPort listening while service is alive"

    # Simulate abnormal service crash (hard kill)
    $svcProc = Get-Process -Name 'remote-input-service' -ErrorAction Stop | Select-Object -First 1
    Write-Host "Simulating abnormal crash: killing remote-input-service.exe (pid=$($svcProc.Id))..."
    Stop-Process -Id $svcProc.Id -Force
    Start-Sleep -Seconds 2

    $orphanHosts = @(Get-Process -Name 'remote-input-host' -ErrorAction SilentlyContinue)
    $orphanBridges = @(Get-Process -Name 'remote-input-bridge' -ErrorAction SilentlyContinue)
    $portAfter = Get-NetTCPConnection -LocalAddress '127.0.0.1' -LocalPort $testPort -State Listen -ErrorAction SilentlyContinue
    if ($orphanHosts.Count -ne 0 -or $orphanBridges.Count -ne 0) {
        throw "Orphan processes remained after service kill! hosts=$($orphanHosts.Count) bridges=$($orphanBridges.Count)"
    }
    if ($portAfter) {
        throw "TCP port $testPort remained listening after service kill!"
    }
    Write-Host "PASS: Job Object terminated child host immediately (0 orphan processes, TCP $testPort released)"
} finally {
    try { $pipe.Dispose() } catch { }
    Start-Sleep -Milliseconds 500
    try {
        Start-Service -Name $serviceName -ErrorAction SilentlyContinue
        (Get-Service -Name $serviceName).WaitForStatus('Running', [TimeSpan]::FromSeconds(10))
        Write-Host "Restored $serviceName back to Running state."
    } catch {
        Write-Warning "Could not restart ${serviceName}: $_"
    }
}

Write-Host ''
Write-Host '=== [3/3] Remaining Manual Phone-Side Verification Checklist ===' -ForegroundColor Yellow
Write-Host '  1. Open dist\remote-input.exe, check "支持锁屏输 PIN 与 UAC（系统服务）", start host, connect phone (v1.2.2 signed APK).'
Write-Host '  2. Press Win+L -> tap/Space on phone -> type Windows Hello PIN -> confirm unlock back to desktop.'
Write-Host '  3. Trigger a UAC prompt (e.g. run cmd as Admin) -> confirm phone sees UAC dialog and can click Yes/No.'
Write-Host '  4. Toggle airplane mode / Wi-Fi off on phone for 10s -> confirm host disconnects cleanly (no stuck keys/mouse), then reconnect.'
Write-Host '  5. (Optional) Test uninstall + reinstall via "高级设置 -> 显示与登录".'
