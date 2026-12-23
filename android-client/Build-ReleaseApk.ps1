<#
.SYNOPSIS
    Initialize an external Android release keystore or build a publisher-signed release APK.
.DESCRIPTION
    Keeps all signing key material outside the repository (default: %LOCALAPPDATA%\RemoteInput\signing\release.jks)
    with current-user-only NTFS ACLs. Supplies passwords strictly via transient child environment variables
    (cleared in finally) and verifies the resulting APK is NOT signed with Android Debug.
.EXAMPLE
    .\android-client\Build-ReleaseApk.ps1 -InitKeystore
.EXAMPLE
    .\android-client\Build-ReleaseApk.ps1 -ExpectedCertSha256 <64-hex-sha256>
#>
[CmdletBinding()]
param(
    [switch]$InitKeystore,
    [string]$KeystorePath = '',
    [string]$KeyAlias = 'remote-input-release',
    [string]$ExpectedCertSha256 = '',
    [string]$OutputPath = '',
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
$scriptDir = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
if (-not $KeystorePath) {
    $KeystorePath = Join-Path $env:LOCALAPPDATA 'RemoteInput\signing\release.jks'
}
if (-not $OutputPath) {
    $OutputPath = Join-Path (Split-Path -Parent $scriptDir) 'dist\remote-input-android.apk'
}

function Resolve-JavaHome {
    if ($env:JAVA_HOME -and (Test-Path -LiteralPath (Join-Path $env:JAVA_HOME 'bin\keytool.exe'))) {
        return $env:JAVA_HOME
    }
    $localJdk = Join-Path $env:LOCALAPPDATA 'Android\jdk17'
    if (Test-Path -LiteralPath (Join-Path $localJdk 'bin\keytool.exe')) {
        return $localJdk
    }
    $cmd = Get-Command keytool.exe -ErrorAction SilentlyContinue
    if ($cmd) {
        return (Split-Path -Parent (Split-Path -Parent $cmd.Source))
    }
    throw 'JDK 17 (keytool.exe) not found. Set JAVA_HOME or install JDK 17 into %LOCALAPPDATA%\Android\jdk17.'
}

function Resolve-AndroidHome {
    if ($env:ANDROID_HOME -and (Test-Path -LiteralPath $env:ANDROID_HOME)) {
        return $env:ANDROID_HOME
    }
    $localSdk = Join-Path $env:LOCALAPPDATA 'Android\Sdk'
    if (Test-Path -LiteralPath $localSdk) {
        return $localSdk
    }
    throw 'Android SDK not found. Set ANDROID_HOME or install SDK into %LOCALAPPDATA%\Android\Sdk.'
}

function Resolve-ApkSigner([string]$SdkRoot) {
    $bt = Join-Path $SdkRoot 'build-tools'
    if (-not (Test-Path -LiteralPath $bt)) { throw "Android build-tools not found under $bt" }
    $tool = Get-ChildItem -LiteralPath $bt -Directory |
        Sort-Object Name -Descending |
        ForEach-Object { Join-Path $_.FullName 'apksigner.bat' } |
        Where-Object { Test-Path -LiteralPath $_ } |
        Select-Object -First 1
    if (-not $tool) { throw "apksigner.bat not found under $bt" }
    return $tool
}

function Assert-OutsideRepository([string]$PathToCheck) {
    $repoRoot = [IO.Path]::GetFullPath((Split-Path -Parent $scriptDir)).TrimEnd('\') + '\'
    $full = [IO.Path]::GetFullPath($PathToCheck)
    if ($full.StartsWith($repoRoot, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to store release keystore inside the repository: $full"
    }
}

function Set-PrivateOwnerAcl([string]$Path, [bool]$IsDirectory) {
    $acl = if ($IsDirectory) { New-Object System.Security.AccessControl.DirectorySecurity }
           else { New-Object System.Security.AccessControl.FileSecurity }
    $acl.SetAccessRuleProtection($true, $false)
    $inherit = if ($IsDirectory) {
        [System.Security.AccessControl.InheritanceFlags]::ContainerInherit -bor [System.Security.AccessControl.InheritanceFlags]::ObjectInherit
    } else {
        [System.Security.AccessControl.InheritanceFlags]::None
    }
    $none = [System.Security.AccessControl.PropagationFlags]::None
    $allow = [System.Security.AccessControl.AccessControlType]::Allow

    $me = [System.Security.Principal.WindowsIdentity]::GetCurrent().User
    $system = New-Object System.Security.Principal.SecurityIdentifier([System.Security.Principal.WellKnownSidType]::LocalSystemSid, $null)
    $acl.AddAccessRule((New-Object System.Security.AccessControl.FileSystemAccessRule($me, [System.Security.AccessControl.FileSystemRights]::FullControl, $inherit, $none, $allow)))
    $acl.AddAccessRule((New-Object System.Security.AccessControl.FileSystemAccessRule($system, [System.Security.AccessControl.FileSystemRights]::FullControl, $inherit, $none, $allow)))
    Set-Acl -LiteralPath $Path -AclObject $acl
}

function Read-PlainPassword([string]$Prompt, [switch]$Confirm) {
    $sec = Read-Host -Prompt $Prompt -AsSecureString
    $bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($sec)
    try { $plain = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr) }
    finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr) }

    if ($plain.Length -lt 8) {
        throw 'Keystore password must be at least 8 characters.'
    }
    if ($Confirm) {
        $sec2 = Read-Host -Prompt 'Confirm keystore password' -AsSecureString
        $bstr2 = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($sec2)
        try { $plain2 = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr2) }
        finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr2) }
        if ($plain -cne $plain2) {
            throw 'Passwords do not match.'
        }
    }
    return $plain
}

function Normalize-Sha256([string]$Value) {
    $hex = ($Value -replace '[:\s-]', '').ToLowerInvariant()
    if ($hex -notmatch '^[0-9a-f]{64}$') {
        throw "Invalid SHA-256 fingerprint format: $Value"
    }
    return $hex
}

function Get-KeystoreCertSha256([string]$KeytoolExe, [string]$StorePath, [string]$Alias, [string]$Password) {
    $env:REMOTE_INPUT_KEYTOOL_PW = $Password
    try {
        $lines = & $KeytoolExe -list -v -keystore $StorePath -alias $Alias -storepass:env REMOTE_INPUT_KEYTOOL_PW 2>&1
        if ($LASTEXITCODE -ne 0) {
            throw "Failed to inspect keystore certificate:`n$($lines -join "`n")"
        }
        $text = $lines -join "`n"
        if ($text -match 'Owner:\s*[^\r\n]*CN=Android Debug') {
            throw 'Refusing Android Debug certificate inside release keystore.'
        }
        $m = [regex]::Match($text, 'SHA256:\s*([0-9A-Fa-f:]{95})')
        if (-not $m.Success) {
            throw 'Could not extract SHA-256 fingerprint from keystore certificate.'
        }
        return (Normalize-Sha256 $m.Groups[1].Value)
    } finally {
        Remove-Item Env:\REMOTE_INPUT_KEYTOOL_PW -ErrorAction SilentlyContinue
    }
}

$javaHome = Resolve-JavaHome
$keytool = Join-Path $javaHome 'bin\keytool.exe'
$fullKeystore = [IO.Path]::GetFullPath($KeystorePath)
Assert-OutsideRepository $fullKeystore

if ($InitKeystore) {
    if (Test-Path -LiteralPath $fullKeystore) {
        throw "Keystore already exists: $fullKeystore (back it up or remove it manually before re-initializing)."
    }
    $storeDir = Split-Path -Parent $fullKeystore
    if (-not (Test-Path -LiteralPath $storeDir)) {
        New-Item -ItemType Directory -Path $storeDir -Force | Out-Null
    }
    Set-PrivateOwnerAcl -Path $storeDir -IsDirectory $true

    $pw = if ($env:REMOTE_INPUT_ANDROID_STORE_PASSWORD) {
        $env:REMOTE_INPUT_ANDROID_STORE_PASSWORD
    } else {
        Read-PlainPassword 'Enter new release keystore password (min 8 chars)' -Confirm
    }

    $env:REMOTE_INPUT_KEYTOOL_PW = $pw
    try {
        & $keytool -genkeypair -v `
            -storetype PKCS12 `
            -keystore $fullKeystore `
            -alias $KeyAlias `
            -keyalg RSA `
            -keysize 4096 `
            -validity 10000 `
            -dname 'CN=RemoteInput Publisher, O=RemoteInput, L=Local, C=CN' `
            -storepass:env REMOTE_INPUT_KEYTOOL_PW
        if ($LASTEXITCODE -ne 0) { throw "keytool -genkeypair failed with exit code $LASTEXITCODE" }

        Set-PrivateOwnerAcl -Path $fullKeystore -IsDirectory $false

        Write-Host ''
        Write-Host "Release keystore created: $fullKeystore" -ForegroundColor Green
        Write-Host 'Back up this file securely! Losing it prevents in-place APK upgrades.' -ForegroundColor Yellow
        & $keytool -list -v -keystore $fullKeystore -alias $KeyAlias -storepass:env REMOTE_INPUT_KEYTOOL_PW |
            Select-String -Pattern 'Owner:|Valid from:|SHA256:'
    } finally {
        Remove-Item Env:\REMOTE_INPUT_KEYTOOL_PW -ErrorAction SilentlyContinue
    }
    exit 0
}

if (-not (Test-Path -LiteralPath $fullKeystore -PathType Leaf)) {
    throw "Release keystore not found: $fullKeystore`nRun first: .\android-client\Build-ReleaseApk.ps1 -InitKeystore"
}

$pinnedInput = if ($ExpectedCertSha256) { $ExpectedCertSha256 } else { $env:REMOTE_INPUT_ANDROID_CERT_SHA256 }
if ([string]::IsNullOrWhiteSpace($pinnedInput)) {
    throw 'Pinned publisher certificate SHA-256 is required. Pass -ExpectedCertSha256 <64-hex> or set REMOTE_INPUT_ANDROID_CERT_SHA256.'
}
$pinnedSha256 = Normalize-Sha256 $pinnedInput

$androidHome = Resolve-AndroidHome
$apksigner = Resolve-ApkSigner $androidHome

$hadStorePw = Test-Path Env:\REMOTE_INPUT_ANDROID_STORE_PASSWORD
$prevStorePw = $env:REMOTE_INPUT_ANDROID_STORE_PASSWORD
$prevKeystore = $env:REMOTE_INPUT_ANDROID_KEYSTORE
$prevAlias = $env:REMOTE_INPUT_ANDROID_KEY_ALIAS
$prevJava = $env:JAVA_HOME
$prevAndroid = $env:ANDROID_HOME

$storePw = if ($hadStorePw -and $prevStorePw) {
    $prevStorePw
} else {
    Read-PlainPassword 'Enter release keystore password'
}

$keystoreCertSha256 = Get-KeystoreCertSha256 -KeytoolExe $keytool -StorePath $fullKeystore -Alias $KeyAlias -Password $storePw
if ($keystoreCertSha256 -ne $pinnedSha256) {
    throw "Keystore certificate SHA-256 ($keystoreCertSha256) does not match pinned ExpectedCertSha256 ($pinnedSha256)."
}

try {
    $env:JAVA_HOME = $javaHome
    $env:ANDROID_HOME = $androidHome
    $env:REMOTE_INPUT_ANDROID_KEYSTORE = $fullKeystore
    $env:REMOTE_INPUT_ANDROID_STORE_PASSWORD = $storePw
    $env:REMOTE_INPUT_ANDROID_KEY_ALIAS = $KeyAlias

    $tasks = if ($SkipTests) { @('assembleRelease', '--no-daemon') } else { @('testDebugUnitTest', 'assembleRelease', '--no-daemon') }
    Push-Location -LiteralPath $scriptDir
    try {
        & (Join-Path $scriptDir 'gradlew.bat') @tasks
        if ($LASTEXITCODE -ne 0) { throw "Gradle build failed with exit code $LASTEXITCODE" }
    } finally {
        Pop-Location
    }

    $candidates = @(
        (Join-Path $env:TEMP 'remote-input-android-build\app\outputs\apk\release\app-release.apk'),
        (Join-Path $scriptDir 'app\build\outputs\apk\release\app-release.apk')
    )
    $builtApk = $candidates | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } |
        Sort-Object { (Get-Item -LiteralPath $_).LastWriteTimeUtc } -Descending |
        Select-Object -First 1
    if (-not $builtApk) {
        throw 'Signed app-release.apk not found (verify Gradle release signing succeeded).'
    }

    $verifyOut = & $apksigner verify --verbose --print-certs $builtApk 2>&1
    if ($LASTEXITCODE -ne 0) {
        throw "apksigner verification failed:`n$($verifyOut -join "`n")"
    }
    $verifyText = $verifyOut -join "`n"
    if ($verifyText -match 'CN=Android Debug') {
        throw 'Refusing release APK signed with Android Debug certificate.'
    }
    if ($verifyText -notmatch 'Number of signers:\s*1\b') {
        throw "Expected exactly 1 APK signer.`n$verifyText"
    }
    if ($verifyText -notmatch 'APK Signature Scheme v2\):\s*true\b') {
        throw "Expected APK Signature Scheme v2 to be enabled.`n$verifyText"
    }
    $digestMatch = [regex]::Match($verifyText, 'Signer #1 certificate SHA-256 digest:\s*([0-9a-fA-F]{64})')
    if (-not $digestMatch.Success) {
        throw "Could not parse Signer #1 certificate SHA-256 digest from apksigner output.`n$verifyText"
    }
    $apkSignerSha256 = Normalize-Sha256 $digestMatch.Groups[1].Value
    if ($apkSignerSha256 -ne $pinnedSha256 -or $apkSignerSha256 -ne $keystoreCertSha256) {
        throw "APK signer certificate SHA-256 ($apkSignerSha256) does not match pinned certificate ($pinnedSha256)."
    }

    $outDir = Split-Path -Parent ([IO.Path]::GetFullPath($OutputPath))
    New-Item -ItemType Directory -Path $outDir -Force | Out-Null
    Copy-Item -LiteralPath $builtApk -Destination $OutputPath -Force

    $sha = (Get-FileHash -LiteralPath $OutputPath -Algorithm SHA256).Hash
    Write-Host ''
    Write-Host "Signed release APK ready: $OutputPath" -ForegroundColor Green
    Write-Host "APK SHA-256: $sha"
    $verifyOut | Select-String -Pattern 'Signer #1 certificate DN:|Signer #1 certificate SHA-256 digest:|APK Signature Scheme v[23]\):'
} finally {
    if ($hadStorePw) { $env:REMOTE_INPUT_ANDROID_STORE_PASSWORD = $prevStorePw } else { Remove-Item Env:\REMOTE_INPUT_ANDROID_STORE_PASSWORD -ErrorAction SilentlyContinue }
    if ($null -ne $prevKeystore) { $env:REMOTE_INPUT_ANDROID_KEYSTORE = $prevKeystore } else { Remove-Item Env:\REMOTE_INPUT_ANDROID_KEYSTORE -ErrorAction SilentlyContinue }
    if ($null -ne $prevAlias) { $env:REMOTE_INPUT_ANDROID_KEY_ALIAS = $prevAlias } else { Remove-Item Env:\REMOTE_INPUT_ANDROID_KEY_ALIAS -ErrorAction SilentlyContinue }
    if ($null -ne $prevJava) { $env:JAVA_HOME = $prevJava } else { Remove-Item Env:\JAVA_HOME -ErrorAction SilentlyContinue }
    if ($null -ne $prevAndroid) { $env:ANDROID_HOME = $prevAndroid } else { Remove-Item Env:\ANDROID_HOME -ErrorAction SilentlyContinue }
}
