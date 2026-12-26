#requires -Version 7.2
param([Parameter(Mandatory)][string]$WorkDirectory)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../scripts/SigningChecks.ps1')
$work = (Resolve-Path -LiteralPath $WorkDirectory).Path
$runtime = Join-Path $work 'runtime'
$setup = Join-Path $work 'setup'
Assert-SigningConfiguration runtime $runtimeNames
Assert-SigningConfiguration setup @($setupName)
Assert-ProgramSet $runtime $runtimeNames
Assert-ProgramSet $setup @($setupName)
Assert-SetupManifest "$work/payload"

function Expect-Rejection([string]$Message, [scriptblock]$Action) {
    try { & $Action } catch {
        if (!$_.Exception.Message.StartsWith($Message)) { throw }
        Write-Host "PASS rejected: $Message"
        return
    }
    throw "Unexpected success: $Message"
}
$oldPin = $env:SIGNPATH_CERT_SHA256
try {
    $env:SIGNPATH_CERT_SHA256 = '0' * 64
    Expect-Rejection 'Untrusted, untimestamped or unexpected publisher' { Assert-ProgramSet $runtime $runtimeNames -Signed }
    Expect-Rejection 'Untrusted, untimestamped or unexpected publisher' { Assert-ProgramSet $setup @($setupName) -Signed }
} finally { $env:SIGNPATH_CERT_SHA256 = $oldPin }

$test = Join-Path $work ('negative-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $test | Out-Null
try {
    Copy-Item -LiteralPath "$setup/$setupName" -Destination "$test/remote-input-host.exe"
    Expect-Rejection 'PE metadata mismatch' { Assert-ProgramSet $test @('remote-input-host.exe') }
    Copy-Item -LiteralPath "$work/payload/ffmpeg.exe" -Destination $test
    Expect-Rejection 'Unexpected signing contents' { Assert-ProgramSet $test @('remote-input-host.exe') }
    foreach ($name in ($serviceFiles + $setupName)) {
        if ($name -notin @('remote-input-host.exe','ffmpeg.exe')) {
            Copy-Item -LiteralPath "$work/payload/$name" -Destination $test
        }
    }
    Expect-Rejection 'Embedded service.sha256 does not match' { Assert-SetupManifest $test }
    [IO.File]::WriteAllText("$test/ffmpeg.exe",'not the pinned binary')
    Expect-Rejection 'Unexpected FFmpeg' { Assert-SetupManifest $test }
} finally {
    Remove-Item -LiteralPath $test -Recurse -Force
}
foreach ($name in 'remote-input-host.exe','remote-input-rendezvous.exe') {
    & "$runtime/$name" --help 2>&1 | Out-Null
    if ($LASTEXITCODE) { throw "Go executable failed: $name" }
}
Write-Host 'PASS Go startup, no host or service started'
