param([Parameter(Mandatory=$true)][string]$Output)
$ErrorActionPreference='Stop'
$zip=Join-Path $PSScriptRoot 'vdd-x64-26.12.3.zip'
if ((Get-FileHash -LiteralPath $zip).Hash -ne '9238068c6288e05445381e7bfb111d71e1a554d44f5f9293d5156d181c83c066') {throw 'Invalid VDD package'}
. (Join-Path $PSScriptRoot 'ServicePayload.ps1')
$payload = Split-Path -Parent ([IO.Path]::GetFullPath($Output))
if (Test-Path -LiteralPath (Join-Path $payload 'ffmpeg.exe')) {
    $hashes = @(Get-ServicePayloadHashes $payload)
} else {
    Write-Warning 'No bundled ffmpeg.exe. This setup will reject system service installation.'
    $hashes = @('unavailable')
}
. (Join-Path $PSScriptRoot '../scripts/WindowsVersion.ps1')
$versionSource = Join-Path ([IO.Path]::GetTempPath()) ("AstraFerry-" + [guid]::NewGuid() + ".cs")
$manifest = [IO.Path]::GetTempFileName()
try {
    Write-AssemblyVersionSource $versionSource
    [IO.File]::WriteAllLines($manifest, [string[]]$hashes, [Text.Encoding]::ASCII)
    $resources=foreach ($name in 'Install-Display.ps1','Enable-MeshLogin.ps1','Disable-MeshLogin.ps1','Refresh-MeshLogin.ps1','Install-SystemService.ps1','ServicePayload.ps1','Uninstall-SystemService.ps1','vdd-x64-26.12.3.zip'){
        "/resource:$(Join-Path $PSScriptRoot $name),$name"
    }
    $resources += "/resource:$manifest,service.sha256"
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /target:winexe /platform:x64 /optimize+ /warn:4 "/win32icon:$PSScriptRoot\..\brand\twin-stars.ico" "/out:$Output" @resources $versionSource (Join-Path $PSScriptRoot 'Setup.cs')
    if ($LASTEXITCODE -ne 0){throw 'Setup compile failed'}

} finally {
    [IO.File]::Delete($manifest)
    [IO.File]::Delete($versionSource)
}
