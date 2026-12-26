#requires -Version 7.2
[CmdletBinding()]
param(
    [ValidateSet('Runtime','Setup','Package','Rehearse')][string]$Stage = 'Rehearse',
    [string]$WorkDirectory = 'target/signpath',
    [string]$FFmpegPath
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'SigningChecks.ps1')
Assert-SigningConfiguration 'runtime' $runtimeNames
Assert-SigningConfiguration 'setup' @($setupName)
$work = [IO.Path]::GetFullPath($WorkDirectory)
$runtime = Join-Path $work 'runtime'
$setup = Join-Path $work 'setup'
$payload = Join-Path $work 'payload'
$rehearse = $Stage -eq 'Rehearse'
if ($rehearse -or $Stage -eq 'Runtime') {
    if (Test-Path -LiteralPath $work) { throw "Use a fresh work directory: $work" }
    New-Item -ItemType Directory -Path $work | Out-Null
    & "$root/build.ps1" -OutputDirectory $runtime -SkipSetup -EasyTierDirectory "$work/no-easytier"
    Assert-ProgramSet $runtime $runtimeNames
    Write-Host "PASS $releaseVersion - seven unsigned AstraFerry programs, no external binaries"
    if (!$rehearse) { return }
}
if (!$rehearse) {
    $runtime = Join-Path $work 'signed-runtime'
    Assert-ProgramSet $runtime $runtimeNames -Signed
}
if ($rehearse -or $Stage -eq 'Setup') {
    foreach ($dir in $payload,$setup) { New-Item -ItemType Directory -Path $dir | Out-Null }
    foreach ($name in $runtimeNames) { Copy-Item -LiteralPath "$runtime/$name" -Destination $payload }
    if ($FFmpegPath) {
        Copy-Item -LiteralPath $FFmpegPath -Destination "$payload/ffmpeg.exe"
    } else {
        & powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "$PSScriptRoot/Fetch-Components.ps1" -FFmpeg -OutputDirectory $payload
        if ($LASTEXITCODE) { throw 'FFmpeg download or verification failed' }
    }
    if ((Get-FileHash -LiteralPath "$payload/ffmpeg.exe").Hash -ne $ffmpegDigest) { throw 'Unexpected FFmpeg' }
    & "$root/setup/Build-Setup.ps1" -Output "$payload/$setupName"
    Assert-SetupManifest $payload
    Copy-Item -LiteralPath "$payload/$setupName" -Destination $setup
    Assert-ProgramSet $setup @($setupName)
    Write-Host 'PASS installer metadata, embedded driver and six service hashes'
    if (!$rehearse) { return }
}

if (!$rehearse) {
    $setup = Join-Path $work 'signed-setup'
    Assert-ProgramSet $setup @($setupName) -Signed
}
$label = "AstraFerry-$releaseVersion-Windows-x64"
if ($rehearse) { $label += '-UNSIGNED-REHEARSAL' }
$package = Join-Path $work $label
New-Item -ItemType Directory -Path $package | Out-Null
foreach ($name in $runtimeNames) { Copy-Item -LiteralPath "$runtime/$name" -Destination $package }
Copy-Item -LiteralPath "$setup/$setupName","$payload/ffmpeg.exe" -Destination $package
Assert-SetupManifest $package
foreach ($name in 'LICENSE','VERSION','QuickStart.md','CODE_SIGNING.md','PRIVACY.md','THIRD_PARTY_NOTICES.md') {
    Copy-Item -LiteralPath "$root/$name" -Destination $package
}
New-Item -ItemType Directory -Path "$package/licenses" | Out-Null
foreach ($name in 'GPL-3.0.txt','Virtual-Display-Driver.txt') {
    Copy-Item -LiteralPath "$root/licenses/$name" -Destination "$package/licenses"
}
# Include notices for the actual Go modules compiled into this release.
$goRoot = go env GOROOT
if ($LASTEXITCODE) { throw 'Cannot locate Go SDK' }
$modules = go -C "$root/lan-host" list -mod=readonly -deps -f '{{if and .Module (not .Module.Main)}}{{.Module.Path}}|{{.Module.Version}}|{{.Module.Dir}}{{end}}' . ./cmd/rendezvous
if ($LASTEXITCODE -or !$modules) { throw 'Cannot inventory Go dependencies' }
$notices = @('Go standard library', (Get-Content -LiteralPath "$goRoot/LICENSE" -Raw))
foreach ($module in ($modules | Where-Object { $_ } | Sort-Object -Unique)) {
    $id, $moduleVersion, $dir = $module.Split('|')
    $notices += @("$id $moduleVersion", (Get-Content -LiteralPath "$dir/LICENSE" -Raw))
}
$notices | Set-Content -LiteralPath "$package/licenses/Go-dependencies.txt" -Encoding utf8
$files = Get-ChildItem -LiteralPath $package -Recurse -File | Sort-Object FullName
$sums = foreach ($file in $files) {
    $relative = [IO.Path]::GetRelativePath($package,$file.FullName).Replace('\','/')
    (Get-FileHash -LiteralPath $file.FullName).Hash.ToLowerInvariant() + '  ' + $relative
}
$sums | Set-Content -LiteralPath "$package/SHA256SUMS.txt" -Encoding ASCII
$out = Join-Path $work 'output'
New-Item -ItemType Directory -Path $out | Out-Null
$archive = Join-Path $out "$label.zip"
[IO.Compression.ZipFile]::CreateFromDirectory($package, $archive, 'Optimal', $true)
$zip = [IO.Compression.ZipFile]::OpenRead($archive)
try {
    if ($zip.Entries.Count -ne $files.Count + 1) { throw 'Unexpected package entry count' }
    foreach ($file in (Get-ChildItem -LiteralPath $package -Recurse -File)) {
        $relative = [IO.Path]::GetRelativePath($work,$file.FullName).Replace('\','/')
        $stream = $zip.GetEntry($relative).Open()
        try {
            if ((Get-FileHash -InputStream $stream).Hash -ne (Get-FileHash -LiteralPath $file.FullName).Hash) {
                throw "ZIP verification failed: $relative"
            }
        } finally { $stream.Dispose() }
    }
} finally { $zip.Dispose() }
((Get-FileHash -LiteralPath $archive).Hash.ToLowerInvariant() + "  $label.zip") |
    Set-Content -LiteralPath "$out/SHA256SUMS-Windows.txt" -Encoding ASCII
Write-Host "PASS verified ZIP $archive"
