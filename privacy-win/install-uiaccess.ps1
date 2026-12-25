[CmdletBinding()]
param(
    [switch]$NoPause
)

$ErrorActionPreference = 'Stop'

# Self-elevate via UAC if not already running as Administrator.
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    $argList = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSCommandPath`"")
    if ($NoPause) { $argList += '-NoPause' }
    $proc = Start-Process -FilePath 'powershell.exe' -Verb RunAs -ArgumentList $argList -Wait -PassThru
    exit $proc.ExitCode
}

$scriptDir = $PSScriptRoot
$sourcePath = Join-Path $scriptDir 'Program.cs'
$manifestPath = Join-Path $scriptDir 'uiaccess.manifest'
if (-not (Test-Path -LiteralPath $sourcePath -PathType Leaf)) {
    throw "Source file not found: $sourcePath"
}
if (-not (Test-Path -LiteralPath $manifestPath -PathType Leaf)) {
    throw "Manifest file not found: $manifestPath"
}

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $csc -PathType Leaf)) {
    $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
if (-not (Test-Path -LiteralPath $csc -PathType Leaf)) {
    throw '.NET Framework 4.x C# compiler (csc.exe) not found.'
}

$installDir = Join-Path $env:ProgramFiles 'RemoteInput'
$installExe = Join-Path $installDir 'remote-input-privacy.exe'
New-Item -ItemType Directory -Path $installDir -Force | Out-Null

# Stop any running privacy helper before overwriting.
Get-Process -Name 'remote-input-privacy' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue

Write-Host "1/4 Compiling UIAccess privacy helper to $installExe ..."
& $csc /nologo /codepage:65001 /target:winexe /platform:x64 /optimize+ `
    /r:System.Windows.Forms.dll /r:System.Drawing.dll `
    "/win32manifest:$manifestPath" `
    "/out:$installExe" `
    $sourcePath
if ($LASTEXITCODE -ne 0) {
    throw "Compilation failed with exit code $LASTEXITCODE."
}

Write-Host '2/4 Ensuring local code-signing certificate (CN=RemoteInput Privacy UIAccess) ...'
$subject = 'CN=RemoteInput Privacy UIAccess'
$now = Get-Date
$cert = Get-ChildItem -Path 'Cert:\LocalMachine\My' |
    Where-Object { $_.Subject -eq $subject -and $_.HasPrivateKey -and $_.NotAfter -gt $now.AddDays(30) } |
    Sort-Object NotAfter -Descending |
    Select-Object -First 1

if (-not $cert) {
    $cert = New-SelfSignedCertificate `
        -Type CodeSigningCert `
        -Subject $subject `
        -FriendlyName 'RemoteInput Privacy UIAccess' `
        -CertStoreLocation 'Cert:\LocalMachine\My' `
        -KeyAlgorithm RSA `
        -KeyLength 2048 `
        -HashAlgorithm SHA256 `
        -NotAfter $now.AddYears(10)
}

$tempCer = Join-Path ([IO.Path]::GetTempPath()) ("remote-input-uiaccess-" + [Guid]::NewGuid().ToString('N') + '.cer')
try {
    Export-Certificate -Cert $cert -FilePath $tempCer -Force | Out-Null
    foreach ($storeName in @('Root', 'TrustedPublisher')) {
        $existing = Get-ChildItem -Path "Cert:\LocalMachine\$storeName" |
            Where-Object { $_.Thumbprint -eq $cert.Thumbprint } |
            Select-Object -First 1
        if (-not $existing) {
            Import-Certificate -FilePath $tempCer -CertStoreLocation "Cert:\LocalMachine\$storeName" | Out-Null
        }
    }
} finally {
    Remove-Item -LiteralPath $tempCer -Force -ErrorAction SilentlyContinue
}

Write-Host '3/4 Signing installed privacy helper ...'
$sig = Set-AuthenticodeSignature -FilePath $installExe -Certificate $cert -HashAlgorithm SHA256
if ($sig.Status -ne 'Valid') {
    throw "Code signing verification failed: $($sig.Status) ($($sig.StatusMessage))"
}

Write-Host '4/4 Probing ZBID_UIACCESS + WDA_EXCLUDEFROMCAPTURE via ShellExecute ...'
$probeFile = Join-Path ([IO.Path]::GetTempPath()) ("remote-input-privacy-probe-" + [Guid]::NewGuid().ToString('N') + '.txt')
try {
    # UseShellExecute = $true (default for Start-Process) so Windows AppInfo
    # grants the UIAccess token from the signed manifest in Program Files.
    $probeProc = Start-Process -FilePath $installExe -ArgumentList '--probe-file', $probeFile -Wait -PassThru
    $probeText = if (Test-Path -LiteralPath $probeFile) { (Get-Content -LiteralPath $probeFile -Raw).Trim() } else { '' }
    if ($probeProc.ExitCode -ne 0) {
        throw "Probe failed (exit $($probeProc.ExitCode)): $probeText"
    }
    Write-Host "Probe result: $probeText"
    if ($probeText -ne 'compatible uiaccess') {
        Write-Warning "Installed binary ran, but did not report ZBID_UIACCESS ($probeText). Ensure UAC is enabled and the executable is under Program Files."
    } else {
        Write-Host 'SUCCESS: UIAccess privacy screen installed and verified (ZBID_UIACCESS active).'
    }
} finally {
    Remove-Item -LiteralPath $probeFile -Force -ErrorAction SilentlyContinue
}

if (-not $NoPause) {
    Write-Host ''
    Read-Host 'Press Enter to close' | Out-Null
}
