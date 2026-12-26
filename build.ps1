[CmdletBinding()]
param(
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'dist'),
    [string]$EasyTierDirectory = (Join-Path $env:ProgramFiles 'EasyTier'),
    [switch]$FetchComponents,
    [string]$MirrorPrefix = '',
    [switch]$LocalEasyTier,
    [switch]$SkipRendezvous,
    [switch]$Clean
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$output = [IO.Path]::GetFullPath($OutputDirectory)
$target = Join-Path $root 'target'
$version = (Get-Content (Join-Path $root 'VERSION') -Raw).Trim()
if ($version -notmatch '^[0-9]+\.[0-9]+\.[0-9]+(-[A-Za-z0-9.]+)?$') { throw 'Invalid VERSION' }
New-Item -ItemType Directory -Force -Path $target | Out-Null
$versionSource = Join-Path $target 'BuildVersion.cs'
Set-Content -LiteralPath $versionSource -Encoding ASCII -Value ('[assembly: System.Reflection.AssemblyInformationalVersion("' + $version + '")]')
New-Item -ItemType Directory -Path $output -Force | Out-Null

if ($Clean) {
    Get-ChildItem -LiteralPath $output -Filter 'remote-input*.exe' -File -ErrorAction SilentlyContinue |
        Remove-Item -Force
}

if ($FetchComponents) {
    $fetchArgs = @('-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $root 'scripts\Fetch-Components.ps1'), '-FFmpeg', '-EasyTier', '-OutputDirectory', $output)
    if ($LocalEasyTier) { $fetchArgs += '-IncludeLocalPacket' }
    if ($MirrorPrefix) { $fetchArgs += @('-MirrorPrefix', $MirrorPrefix) }
    & powershell.exe @fetchArgs
    if ($LASTEXITCODE -ne 0) { throw 'Fetch-Components.ps1 failed' }
    $cachedEasyTier = Join-Path $root '.cache\components\easytier-2.6.4'
    if (-not (Test-Path -LiteralPath (Join-Path $EasyTierDirectory 'easytier-core.exe')) -and
        (Test-Path -LiteralPath (Join-Path $cachedEasyTier 'easytier-core.exe'))) {
        $EasyTierDirectory = $cachedEasyTier
    }
}

if (Test-Path -LiteralPath (Join-Path $EasyTierDirectory 'easytier-core.exe')) {
    $meshOutput = Join-Path $output 'easytier'
    New-Item -ItemType Directory -Path $meshOutput -Force | Out-Null
    $files = @('easytier-core.exe','wintun.dll')
    $packet = Join-Path $EasyTierDirectory 'Packet.dll'
    $coreHash = (Get-FileHash -LiteralPath (Join-Path $EasyTierDirectory 'easytier-core.exe')).Hash
    if ($LocalEasyTier) {
        if ($coreHash -ne 'DA7EB2D24B5416F3D3407636949E964A0750E3F9DC53A828CB6799A57EAD445D' -or
            (Get-FileHash -LiteralPath $packet).Hash -ne 'C7C03A87EAC7243CCBE331554624B18803010B740E311FC8CFDDB573096EACAC' -or
            (Get-AuthenticodeSignature -LiteralPath $packet).Status -ne 'Valid') {
            throw 'Local EasyTier 2.6.4 or signed Packet.dll mismatch.'
        }
        $files += 'Packet.dll'
        Write-Warning 'Local testing only. Do not redistribute Packet.dll without permission.'
    } elseif (Test-Path -LiteralPath (Join-Path $meshOutput 'Packet.dll')) {
        throw 'Local Packet.dll found. Use a separate clean output folder for distribution.'
    } elseif ($coreHash -eq 'DA7EB2D24B5416F3D3407636949E964A0750E3F9DC53A828CB6799A57EAD445D') {
        Write-Warning 'EasyTier 2.6.4 requires Packet.dll. Install the complete official EasyTier package on the destination PC.'
    }
    foreach ($file in $files) {
        Copy-Item -LiteralPath (Join-Path $EasyTierDirectory $file) -Destination $meshOutput -Force
    }
} else {
    if ($LocalEasyTier) { throw 'Local EasyTier installation missing.' }
    Write-Warning 'EasyTier not bundled. Supply -EasyTierDirectory to include the Windows core and Wintun.'
}

Push-Location -LiteralPath $root
try {
    cargo build --locked --release --target-dir $target --bin remote-input-bridge --bin remote-input-capture
    if ($LASTEXITCODE -ne 0) { throw 'Rust input bridge / native capture build failed' }
    Copy-Item -LiteralPath (Join-Path $target 'release\remote-input-bridge.exe') -Destination $output -Force
    Copy-Item -LiteralPath (Join-Path $target 'release\remote-input-capture.exe') -Destination $output -Force
} finally {
    Pop-Location
}

Push-Location -LiteralPath (Join-Path $root 'lan-host')
try {
    go build -mod=readonly -trimpath -o (Join-Path $output 'remote-input-host.exe') -ldflags "-X main.buildVersion=$version" .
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
& $csc /nologo /codepage:65001 /target:winexe /optimize+ /warn:4 /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.ServiceProcess.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll "/resource:$root\brand\twin-stars.png,Stars.png" "/win32icon:$root\brand\twin-stars.ico" "/out:$launcher" @launcherSources $versionSource
if ($LASTEXITCODE -ne 0) { throw 'Windows launcher build failed' }

$service = Join-Path $output 'remote-input-service.exe'
& $csc /nologo /codepage:65001 /target:exe /platform:x64 /optimize+ /warn:4 /r:System.ServiceProcess.dll "/out:$service" $versionSource (Join-Path $root 'service-win\Program.cs')
if ($LASTEXITCODE -ne 0) { throw 'Windows system service build failed' }

$privacy = Join-Path $output 'remote-input-privacy.exe'
& $csc /nologo /codepage:65001 /target:winexe /platform:x64 /optimize+ /r:System.Windows.Forms.dll /r:System.Drawing.dll "/out:$privacy" $versionSource (Join-Path $root 'privacy-win\Program.cs')
if ($LASTEXITCODE -ne 0) { throw 'Windows privacy screen build failed' }

& powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File (Join-Path $root 'setup\Build-Setup.ps1') -Output (Join-Path $output 'remote-input-setup.exe')
if ($LASTEXITCODE -ne 0) { throw 'Windows setup build failed' }
Write-Host "Windows launcher and host components are in $output"
if (-not (Test-Path -LiteralPath (Join-Path $output 'ffmpeg.exe') -PathType Leaf) -and -not (Get-Command 'ffmpeg.exe' -ErrorAction SilentlyContinue)) {
    Write-Warning "ffmpeg.exe was not found in $output or on PATH. Place ffmpeg.exe alongside the binaries or pass --ffmpeg <path> when running."
}
