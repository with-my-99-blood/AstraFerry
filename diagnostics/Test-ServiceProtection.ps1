$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
. "$root\setup\ServicePayload.ps1"
$work = Join-Path $root ("target\diagnostics\" + [guid]::NewGuid().ToString('N'))
try {
$src = Join-Path $work 'source'
$stage = Join-Path $work 'snapshot'
New-Item -ItemType Directory -Path $src | Out-Null
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /codepage:65001 /target:exe /platform:x64 /main:VerifyServicePayload /r:System.ServiceProcess.dll "/out:$work\Check.exe" "$root\service-win\Program.cs" "$PSScriptRoot\VerifyServicePayload.cs"
if ($LASTEXITCODE) { throw 'Verifier compile failed' }
function Check-Snapshot($expectedCode, $label) {
    & "$work\Check.exe" $stage
    if ($LASTEXITCODE -ne $expectedCode) { throw "Unexpected verifier outcome for $label" }
    Write-Output "PASS $label"
}
function Check-Rejection([scriptblock]$action, $label) {
    try { & $action } catch {
        if ($_.Exception.Message -notlike "*$label*") { throw }
        Write-Output "PASS $label"
        return
    }
    throw "Expected rejection for $label"
}
foreach ($name in $serviceFiles) { [IO.File]::WriteAllText("$src\$name", "fixture-$name") }
$hashes = @(Get-ServicePayloadHashes $src)
Copy-VerifiedServicePayload $src $stage $hashes
$manifest = Join-Path $stage 'service.sha256'
Check-Snapshot 2 'missing manifest'
[IO.File]::WriteAllLines($manifest,[string[]]$hashes)
Check-Snapshot 0 'valid snapshot'
[IO.File]::WriteAllText("$src\$($serviceFiles[0])", 'changed')
Check-Snapshot 0 'isolated from source edits'
Check-Rejection { Copy-VerifiedServicePayload $src $stage $hashes } 'already exists'
$bad = Join-Path $work ("stage-" + [guid]::NewGuid().ToString('N'))
Check-Rejection { Copy-VerifiedServicePayload $src $bad $hashes } 'Unexpected component digest'
if (Test-Path -LiteralPath $bad) { throw 'Failed copy left files behind' }
Write-Output 'PASS rejected copy cleaned'
Check-Rejection { Copy-VerifiedServicePayload $src $bad @('invalid') } 'incomplete build manifest'
Check-Rejection { Remove-ServiceStage $work $stage } 'Unexpected staging path'
Check-Rejection { Remove-ServiceStage $src $bad } 'Unexpected staging path'
[IO.File]::WriteAllText("$src\$($serviceFiles[0])", "fixture-$($serviceFiles[0])")
Copy-VerifiedServicePayload $src $bad $hashes
[IO.File]::WriteAllLines("$bad\service.sha256",[string[]]$hashes)
[IO.File]::WriteAllText("$bad\unrelated.txt",'preserve')
Check-Rejection { Remove-ServiceStage $work $bad } 'Unexpected staging entry'
if ([IO.Directory]::GetFiles($bad).Length -ne ($serviceFiles.Count + 2)) { throw 'Partial deletion' }
[IO.File]::Move("$bad\unrelated.txt","$work\preserved.txt")
Remove-ServiceStage $work $bad
if (Test-Path -LiteralPath $bad) { throw 'Staging rollback failed' }
Write-Output 'PASS rollback of verified stage'
Check-Snapshot 0 'previous snapshot unchanged'
foreach ($name in $serviceFiles) {
    [IO.File]::WriteAllText("$stage\$name", 'modified')
    Check-Snapshot 2 "modified $name"
    [IO.File]::WriteAllText("$stage\$name", "fixture-$name")
}
[IO.File]::WriteAllText($manifest, $hashes[0])
Check-Snapshot 2 'truncated manifest'
[IO.File]::WriteAllLines($manifest,[string[]]$hashes)
[IO.File]::Move("$stage\ffmpeg.exe","$work\removed.bin")
Check-Snapshot 2 'missing component'
[IO.File]::Move("$work\removed.bin","$stage\ffmpeg.exe")
[IO.File]::WriteAllText("$stage\extra.dll",'inert')
Check-Snapshot 2 'extra library'
Check-Rejection { Get-ServiceRemovalFiles $stage } 'Unexpected service file'
$legacy = Join-Path $work 'legacy'
New-Item -ItemType Directory -Path $legacy | Out-Null
[IO.File]::WriteAllText("$legacy\host-dir.txt",'fixture')
if (@(Get-ServiceRemovalFiles $legacy -ServiceRoot).Count -ne 1) { throw 'Legacy file not recognized' }
Write-Output 'PASS legacy cleanup list'
Check-Rejection { Get-ServiceRemovalFiles $legacy } 'Unexpected service file'
[IO.File]::WriteAllText("$legacy\notes.txt",'preserve')
Check-Rejection { Get-ServiceRemovalFiles $legacy -ServiceRoot } 'Unexpected service file'
if ([IO.Directory]::GetFiles($legacy).Length -ne 2) { throw 'Removal preflight changed files' }
Write-Output 'PASS unrelated files preserved'

$tree = Join-Path $work 'Service'
New-Item -ItemType Directory -Path $tree | Out-Null
[IO.File]::WriteAllText("$tree\configured",'fixture')
$runtime = Join-Path $tree 'Runtime'
Copy-VerifiedServicePayload $src $runtime $hashes
$plan = Get-ServiceRemovalPlan $tree
if ($plan.Files.Count -ne ($serviceFiles.Count + 1) -or $plan.Directories.Count -ne 2) { throw 'Incorrect removal plan' }
Write-Output 'PASS complete removal inventory'
[IO.File]::WriteAllText("$runtime\notes.txt",'keep')
Check-Rejection { Get-ServiceRemovalPlan $tree } 'Unexpected service file'
if (-not [IO.File]::Exists("$tree\configured") -or [IO.Directory]::GetFiles($runtime).Count -ne ($serviceFiles.Count + 1)) { throw 'Preflight changed installation' }
Write-Output 'PASS rejected removal preserves installation'
New-Item -ItemType Directory -Path "$runtime\nested" | Out-Null
Check-Rejection { Get-ServiceRemovalPlan $tree } 'Unexpected service subdirectory'
$partial = Join-Path $work ("stage-" + [guid]::NewGuid().ToString('N'))
$held = [IO.File]::Open("$src\ffmpeg.exe",'Open','Read','None')
try {
    $failed = $false
    try { Copy-VerifiedServicePayload $src $partial $hashes }
    catch {
        $cause = $_.Exception.GetBaseException()
        if ($cause -isnot [IO.IOException] -or ($cause.HResult -band 65535) -ne 32) { throw }
        $failed = $true
    }
    if (!$failed -or (Test-Path -LiteralPath $partial)) { throw 'Incomplete rollback after locked source' }
    Write-Output 'PASS locked final component rolls back prior copies'
} finally { $held.Dispose() }
if (@(Get-ServicePayloadHashes $src) -join ',' -ne ($hashes -join ',')) { throw 'Source changed during rollback' }
Write-Output 'PASS source intact after rollback'
$global:LASTEXITCODE = 0
} finally {
    if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue }
    $diagParent = Split-Path -Parent $work
    if ((Test-Path -LiteralPath $diagParent) -and @(Get-ChildItem -LiteralPath $diagParent -Force).Count -eq 0) {
        Remove-Item -LiteralPath $diagParent -Force -ErrorAction SilentlyContinue
    }
}
