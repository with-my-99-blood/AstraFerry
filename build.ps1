$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$output = Join-Path $root 'dist'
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
} finally {
    Pop-Location
}

Write-Host "Host and input bridge are in $output"
