[CmdletBinding()]
param(
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'dist'),
    [string]$EasyTierDirectory = (Join-Path $env:ProgramFiles 'EasyTier'),
    [switch]$SkipRendezvous,
    [switch]$Clean
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$output = [IO.Path]::GetFullPath($OutputDirectory)
$target = Join-Path $root 'target'
New-Item -ItemType Directory -Path $output -Force | Out-Null

if ($Clean) {
    Get-ChildItem -LiteralPath $output -Filter 'remote-input*.exe' -File -ErrorAction SilentlyContinue |
        Remove-Item -Force
}

if (Test-Path -LiteralPath (Join-Path $EasyTierDirectory 'easytier-core.exe')) {
    $meshOutput = Join-Path $output 'easytier'
    New-Item -ItemType Directory -Path $meshOutput -Force | Out-Null
    foreach ($file in 'easytier-core.exe','wintun.dll') {
        Copy-Item -LiteralPath (Join-Path $EasyTierDirectory $file) -Destination $meshOutput -Force
    }
} else {
    Write-Warning 'EasyTier not bundled. Supply -EasyTierDirectory to include the Windows core and Wintun.'
}

Push-Location -LiteralPath $root
try {
    cargo build --locked --release --target-dir $target --bin remote-input-bridge
    if ($LASTEXITCODE -ne 0) { throw 'Rust input bridge build failed' }
    Copy-Item -LiteralPath (Join-Path $target 'release\remote-input-bridge.exe') -Destination $output -Force
} finally {
    Pop-Location
}

Push-Location -LiteralPath (Join-Path $root 'lan-host')
try {
    go build -mod=readonly -trimpath -o (Join-Path $output 'remote-input-host.exe') .
    if ($LASTEXITCODE -ne 0) { throw 'Go host build failed' }
    if (-not $SkipRendezvous) {
        go build -mod=readonly -trimpath -o (Join-Path $output 'remote-input-rendezvous.exe') ./cmd/rendezvous
        if ($LASTEXITCODE -ne 0) { throw 'Rendezvous build failed' }
    }
} finally {
    Pop-Location
}

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $csc -PathType Leaf)) {
    $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
if (-not (Test-Path -LiteralPath $csc -PathType Leaf)) {
    throw '.NET Framework 4.x C# compiler not found'
}
$launcher = Join-Path $output 'remote-input.exe'
$launcherSources = @(Get-ChildItem -LiteralPath (Join-Path $root 'launcher') -Filter '*.cs' -File | Sort-Object Name | ForEach-Object { $_.FullName })
& $csc /nologo /codepage:65001 /target:winexe /optimize+ /warn:4 /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.ServiceProcess.dll "/resource:$root\brand\twin-stars.png,Stars.png" "/win32icon:$root\brand\twin-stars.ico" "/out:$launcher" @launcherSources
if ($LASTEXITCODE -ne 0) { throw 'Windows launcher build failed' }

$service = Join-Path $output 'remote-input-service.exe'
& $csc /nologo /codepage:65001 /target:exe /platform:x64 /optimize+ /warn:4 /r:System.ServiceProcess.dll "/out:$service" (Join-Path $root 'service-win\Program.cs')
if ($LASTEXITCODE -ne 0) { throw 'Windows system service build failed' }

$privacy = Join-Path $output 'remote-input-privacy.exe'
& $csc /nologo /codepage:65001 /target:winexe /optimize+ /r:System.Windows.Forms.dll /r:System.Drawing.dll "/out:$privacy" (Join-Path $root 'privacy-win\Program.cs')
if ($LASTEXITCODE -ne 0) { throw 'Windows privacy screen build failed' }

& powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File (Join-Path $root 'setup\Build-Setup.ps1') -Output (Join-Path $output 'remote-input-setup.exe')
if ($LASTEXITCODE -ne 0) { throw 'Windows setup build failed' }
Write-Host "Windows launcher and host components are in $output"
if (-not (Test-Path -LiteralPath (Join-Path $output 'ffmpeg.exe') -PathType Leaf) -and -not (Get-Command 'ffmpeg.exe' -ErrorAction SilentlyContinue)) {
    Write-Warning "ffmpeg.exe was not found in $output or on PATH. Place ffmpeg.exe alongside the binaries or pass --ffmpeg <path> when running."
}
