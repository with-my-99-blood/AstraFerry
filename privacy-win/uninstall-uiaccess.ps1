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

$installDir = Join-Path $env:ProgramFiles 'RemoteInput'
$installExe = Join-Path $installDir 'remote-input-privacy.exe'

Get-Process -Name 'remote-input-privacy' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue

if (Test-Path -LiteralPath $installExe) {
    Remove-Item -LiteralPath $installExe -Force
    Write-Host "Removed $installExe"
}
if ((Test-Path -LiteralPath $installDir) -and ((Get-ChildItem -LiteralPath $installDir -Force | Measure-Object).Count -eq 0)) {
    Remove-Item -LiteralPath $installDir -Force
    Write-Host "Removed empty directory $installDir"
}

$subject = 'CN=RemoteInput Privacy UIAccess'
foreach ($storeName in @('My', 'TrustedPublisher', 'Root')) {
    $certs = Get-ChildItem -Path "Cert:\LocalMachine\$storeName" | Where-Object { $_.Subject -eq $subject }
    foreach ($c in $certs) {
        Remove-Item -LiteralPath $c.PSPath -Force
        Write-Host "Removed certificate $($c.Thumbprint) from Cert:\LocalMachine\$storeName"
    }
}

Write-Host 'UIAccess privacy helper and local certificate removed.'

if (-not $NoPause) {
    Write-Host ''
    Read-Host 'Press Enter to close' | Out-Null
}
