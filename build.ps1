[CmdletBinding()]
param(
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'dist'),
    [switch]$SkipRendezvous
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$output = [IO.Path]::GetFullPath($OutputDirectory)
$target = Join-Path $root 'target'
New-Item -ItemType Directory -Path $output -Force | Out-Null

Push-Location -LiteralPath $root
try {
    cargo build --locked --release --target-dir $target --bin remote-input-bridge
    if ($LASTEXITCODE -ne 0) { throw 'Rust input bridge build failed' }
    Copy-Item -LiteralPath (Join-Path $target 'release\remote-input-bridge.exe') -Destination $output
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
& $csc /nologo /codepage:65001 /target:winexe /optimize+ /r:System.Windows.Forms.dll /r:System.Drawing.dll "/out:$launcher" (Join-Path $root 'launcher\Program.cs')
if ($LASTEXITCODE -ne 0) { throw 'Windows launcher build failed' }

$privacy = Join-Path $output 'remote-input-privacy.exe'
& $csc /nologo /codepage:65001 /target:winexe /optimize+ /r:System.Windows.Forms.dll /r:System.Drawing.dll "/out:$privacy" (Join-Path $root 'privacy-win\Program.cs')
if ($LASTEXITCODE -ne 0) { throw 'Windows privacy screen build failed' }

Write-Host "Windows launcher and host components are in $output"
