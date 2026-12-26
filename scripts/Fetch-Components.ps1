<#
.SYNOPSIS
    Fetch and SHA-256-verify external build components (FFmpeg, EasyTier Windows, Android EasyTier JNI).
.DESCRIPTION
    Eliminates manual component hunting for local source builds and CI. Downloads archives into
    .cache/components/, strictly verifies every extracted binary against pinned SHA-256 digests,
    and places verified files into the requested output directories.

    NEVER copies Packet.dll into public release output unless -IncludeLocalPacket is explicitly passed.
.EXAMPLE
    .\scripts\Fetch-Components.ps1 -All
.EXAMPLE
    .\scripts\Fetch-Components.ps1 -FFmpeg -EasyTier -OutputDirectory .\dist -MirrorPrefix https://ghfast.top/
.EXAMPLE
    .\scripts\Fetch-Components.ps1 -CheckOnly
#>
[CmdletBinding()]
param(
    [switch]$All,
    [switch]$FFmpeg,
    [switch]$EasyTier,
    [switch]$AndroidEasyTier,
    [switch]$IncludeLocalPacket,
    [switch]$CheckOnly,
    [string]$OutputDirectory = '',
    [string]$MirrorPrefix = ''
)

$ErrorActionPreference = 'Stop'
$scriptDir = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
$repoRoot = Split-Path -Parent $scriptDir
if (-not $OutputDirectory) {
    $OutputDirectory = Join-Path $repoRoot 'dist'
}
$output = [IO.Path]::GetFullPath($OutputDirectory)
$cacheRoot = Join-Path $repoRoot '.cache\components'

if (-not ($All -or $FFmpeg -or $EasyTier -or $AndroidEasyTier)) {
    $All = $true
}
if ($All) {
    $FFmpeg = $true
    $EasyTier = $true
    $AndroidEasyTier = $true
}

# Pinned upstream component metadata (exact binary SHA-256 digests)
$FFmpegVersion = '9.0.2'
$FFmpegSha256 = '3256173F3F8BFFD7DF12227C68ADF68025EDB1832273A9530688A7BB1ED8EDEC'
$FFmpegUrls = @(
    'https://github.com/GyanD/codexffmpeg/releases/download/9.0.2/ffmpeg-9.0.2-essentials_build.zip',
    'https://www.gyan.dev/ffmpeg/builds/packages/ffmpeg-9.0.2-essentials_build.zip'
)

$EasyTierVersion = '2.6.4'
$EasyTierCoreSha256 = 'DA7EB2D24B5416F3D3407636949E964A0750E3F9DC53A828CB6799A57EAD445D'
$EasyTierWintunSha256 = 'E5DA8447DC2C320EDC0FC52FA01885C103DE8C118481F683643CACC3220DAFCE'
$EasyTierPacketSha256 = 'C7C03A87EAC7243CCBE331554624B18803010B740E311FC8CFDDB573096EACAC'
$EasyTierWinUrl = 'https://github.com/EasyTier/EasyTier/releases/download/v2.6.4/easytier-windows-x86_64-v2.6.4.zip'

$AndroidJniSha256 = 'DF2F314901A1E2343A912C9693460C3BFC0BB545D5A4BB8D8D312971B450CC11'
$AndroidJniDest = Join-Path $repoRoot 'android-client\app\src\main\jniLibs\arm64-v8a\libeasytier_android_jni.so'

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12

function Test-PrivateOrSpecialIPv4([byte]$a, [byte]$b) {
    if ($a -eq 10 -or $a -eq 127 -or $a -eq 0) { return $true }
    if ($a -eq 169 -and $b -eq 254) { return $true }
    if ($a -eq 192 -and $b -eq 168) { return $true }
    if ($a -eq 172 -and $b -ge 16 -and $b -le 31) { return $true }
    if ($a -eq 100 -and $b -ge 64 -and $b -le 127) { return $true }
    return $false
}

function Test-DisallowedDownloadHost([string]$HostName) {
    if ([string]::IsNullOrWhiteSpace($HostName)) { return $true }
    if ($HostName.Equals('localhost', [StringComparison]::OrdinalIgnoreCase)) { return $true }
    $ip = $null
    if ([Net.IPAddress]::TryParse($HostName, [ref]$ip)) {
        if ([Net.IPAddress]::IsLoopback($ip) -or [Net.IPAddress]::Any.Equals($ip) -or [Net.IPAddress]::IPv6Any.Equals($ip)) {
            return $true
        }
        $bytes = $ip.GetAddressBytes()
        if ($ip.AddressFamily -eq [Net.Sockets.AddressFamily]::InterNetwork -and $bytes.Length -eq 4) {
            return (Test-PrivateOrSpecialIPv4 $bytes[0] $bytes[1])
        }
        if ($ip.AddressFamily -eq [Net.Sockets.AddressFamily]::InterNetworkV6 -and $bytes.Length -eq 16) {
            if ($ip.IsIPv6LinkLocal -or $ip.IsIPv6SiteLocal -or (($bytes[0] -band 0xFE) -eq 0xFC)) {
                return $true
            }
            $v4Mapped = $true
            for ($i = 0; $i -lt 10; $i++) { if ($bytes[$i] -ne 0) { $v4Mapped = $false; break } }
            if ($v4Mapped -and $bytes[10] -eq 0xFF -and $bytes[11] -eq 0xFF) {
                return (Test-PrivateOrSpecialIPv4 $bytes[12] $bytes[13])
            }
        }
    }
    return $false
}

function Normalize-MirrorPrefix([string]$Raw) {
    $trimmed = ($Raw -as [string])
    if (-not $trimmed) { return '' }
    $trimmed = $trimmed.Trim()
    if (-not $trimmed) { return '' }
    $uri = $null
    if (-not [Uri]::TryCreate($trimmed, [UriKind]::Absolute, [ref]$uri) -or
        $uri.Scheme -ne 'https' -or
        $uri.UserInfo.Length -ne 0 -or
        (Test-DisallowedDownloadHost $uri.DnsSafeHost)) {
        throw "MirrorPrefix must be a public https:// URL without embedded credentials: $Raw"
    }
    if (-not $trimmed.EndsWith('/')) { $trimmed += '/' }
    return $trimmed
}

function Apply-Mirror([string]$Url, [string]$Prefix) {
    if ($Prefix -and $Url.StartsWith('https://github.com/', [StringComparison]::OrdinalIgnoreCase)) {
        return $Prefix + $Url
    }
    return $Url
}

function Test-PinnedFile([string]$Path, [string]$ExpectedSha256) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { return $false }
    return ((Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash -eq $ExpectedSha256)
}

function Invoke-VerifiedDownload([string[]]$Urls, [string]$DestZip, [string]$Prefix) {
    $maxBytes = 256L * 1024L * 1024L
    $maxRedirects = 8
    $lastErr = $null
    foreach ($u in $Urls) {
        $resolved = Apply-Mirror $u $Prefix
        Write-Host "Downloading: $resolved"
        try {
            if (Test-Path -LiteralPath $DestZip) { Remove-Item -LiteralPath $DestZip -Force }
            $currentUri = $null
            if (-not [Uri]::TryCreate($resolved, [UriKind]::Absolute, [ref]$currentUri) -or
                $currentUri.Scheme -ne 'https' -or
                $currentUri.UserInfo.Length -ne 0 -or
                (Test-DisallowedDownloadHost $currentUri.DnsSafeHost)) {
                throw "Disallowed download URL rejected: $resolved"
            }

            $response = $null
            for ($hop = 0; $hop -le $maxRedirects; $hop++) {
                $req = [Net.HttpWebRequest]::Create($currentUri)
                $req.UserAgent = 'AstraFerry-FetchComponents/1.4'
                $req.Timeout = 20000
                $req.ReadWriteTimeout = 30000
                $req.AllowAutoRedirect = $false
                try {
                    $resp = [Net.HttpWebResponse]$req.GetResponse()
                } catch [Net.WebException] {
                    if ($_.Exception.Response -is [Net.HttpWebResponse]) {
                        $resp = [Net.HttpWebResponse]$_.Exception.Response
                    } else {
                        throw
                    }
                }
                $code = [int]$resp.StatusCode
                if ($code -in @(301, 302, 303, 307, 308)) {
                    $loc = $resp.Headers['Location']
                    $resp.Dispose()
                    if ($hop -eq $maxRedirects -or [string]::IsNullOrWhiteSpace($loc)) {
                        throw 'Too many redirects or missing Location header'
                    }
                    $nextUri = $null
                    if (-not [Uri]::TryCreate($currentUri, $loc, [ref]$nextUri) -or
                        $nextUri.Scheme -ne 'https' -or
                        $nextUri.UserInfo.Length -ne 0 -or
                        (Test-DisallowedDownloadHost $nextUri.DnsSafeHost)) {
                        throw "Insecure or private redirect rejected: $loc"
                    }
                    $currentUri = $nextUri
                    continue
                }
                $response = $resp
                break
            }
            if (-not $response) { throw 'No HTTP response received' }
            try {
                if ([int]$response.StatusCode -ne 200) { throw "HTTP $([int]$response.StatusCode)" }
                if ($response.ContentLength -gt $maxBytes) { throw 'Content-Length exceeds safety limit' }
                $inStream = $response.GetResponseStream()
                $outStream = [IO.File]::Create($DestZip)
                try {
                    $buf = New-Object byte[] 65536
                    [long]$received = 0
                    while (($n = $inStream.Read($buf, 0, $buf.Length)) -gt 0) {
                        $received += $n
                        if ($received -gt $maxBytes) { throw 'Download exceeded safety limit' }
                        $outStream.Write($buf, 0, $n)
                    }
                } finally {
                    $outStream.Dispose()
                    $inStream.Dispose()
                }
            } finally {
                $response.Dispose()
            }
            if ((Test-Path -LiteralPath $DestZip -PathType Leaf) -and (Get-Item -LiteralPath $DestZip).Length -gt 0) {
                return
            }
        } catch {
            $lastErr = $_
            Remove-Item -LiteralPath $DestZip -Force -ErrorAction SilentlyContinue
            Write-Warning "Download attempt failed ($resolved): $($_.Exception.Message)"
        }
    }
    throw "All download sources failed. Last error: $lastErr"
}

function Extract-VerifiedEntries([string]$ArchivePath, [string]$StageDir, [hashtable]$ExpectedByName) {
    if (Test-Path -LiteralPath $StageDir) { Remove-Item -LiteralPath $StageDir -Recurse -Force }
    New-Item -ItemType Directory -Path $StageDir -Force | Out-Null
    $found = @{}
    $zip = [IO.Compression.ZipFile]::OpenRead($ArchivePath)
    try {
        foreach ($entry in $zip.Entries) {
            if (-not $entry.Name) { continue }
            $matchedKey = $null
            foreach ($k in $ExpectedByName.Keys) {
                if ($k -like '*/*') {
                    if ($entry.FullName.Replace('\', '/').Equals($k, [StringComparison]::OrdinalIgnoreCase)) {
                        $matchedKey = $k; break
                    }
                } elseif ($entry.Name.Equals($k, [StringComparison]::OrdinalIgnoreCase)) {
                    $matchedKey = $k; break
                }
            }
            if (-not $matchedKey -or $found.ContainsKey($matchedKey)) { continue }

            $maxEntryBytes = 200L * 1024L * 1024L
            if ($entry.Length -le 0 -or $entry.Length -gt $maxEntryBytes) {
                throw "Archive entry size out of bounds for $matchedKey : $($entry.Length)"
            }
            $outName = [IO.Path]::GetFileName($matchedKey)
            $destFile = Join-Path $StageDir $outName
            $inStream = $entry.Open()
            try {
                $outStream = [IO.File]::Create($destFile)
                try {
                    $buf = New-Object byte[] 65536
                    [long]$copied = 0
                    while (($n = $inStream.Read($buf, 0, $buf.Length)) -gt 0) {
                        $copied += $n
                        if ($copied -gt $maxEntryBytes) {
                            throw "Extracted size exceeded safety limit for $matchedKey"
                        }
                        $outStream.Write($buf, 0, $n)
                    }
                } finally { $outStream.Dispose() }
            } finally {
                $inStream.Dispose()
            }
            $actual = (Get-FileHash -LiteralPath $destFile -Algorithm SHA256).Hash
            if ($actual -ne $ExpectedByName[$matchedKey]) {
                Remove-Item -LiteralPath $destFile -Force -ErrorAction SilentlyContinue
                throw "SHA-256 mismatch for $matchedKey : got $actual, expected $($ExpectedByName[$matchedKey])"
            }
            $found[$matchedKey] = $destFile
        }
    } finally {
        $zip.Dispose()
    }
    foreach ($k in $ExpectedByName.Keys) {
        if (-not $found.ContainsKey($k)) {
            throw "Archive missing required entry: $k"
        }
    }
    return $found
}

function Resolve-EasyTierAndroidApkUrls([string]$Prefix) {
    $urls = New-Object System.Collections.Generic.List[string]
    try {
        $apiUrl = 'https://api.github.com/repos/EasyTier/EasyTier/releases/tags/v' + $EasyTierVersion
        $headers = @{ 'User-Agent' = 'AstraFerry-FetchComponents/1.4'; 'Accept' = 'application/vnd.github+json' }
        $release = Invoke-RestMethod -Uri $apiUrl -Headers $headers -TimeoutSec 20
        foreach ($asset in $release.assets) {
            if ($asset.name -match '\.apk$' -and ($asset.name -match 'arm64|universal|android')) {
                $urls.Add([string]$asset.browser_download_url)
            }
        }
    } catch {
        Write-Warning "GitHub API lookup skipped ($($_.Exception.Message)); falling back to known asset names."
    }
    foreach ($fallback in @(
        "https://github.com/EasyTier/EasyTier/releases/download/v$EasyTierVersion/easytier-gui_${EasyTierVersion}_arm64-v8a.apk",
        "https://github.com/EasyTier/EasyTier/releases/download/v$EasyTierVersion/easytier-android-v${EasyTierVersion}.apk",
        "https://github.com/EasyTier/EasyTier/releases/download/v$EasyTierVersion/app-arm64-v8a-release.apk"
    )) {
        if (-not $urls.Contains($fallback)) { $urls.Add($fallback) }
    }
    return [string[]]$urls.ToArray()
}

$prefix = Normalize-MirrorPrefix $MirrorPrefix

if ($CheckOnly) {
    $allOk = $true
    Write-Host '=== Component Verification Summary ==='
    if ($FFmpeg) {
        $ffTarget = Join-Path $output 'ffmpeg.exe'
        $ffCache = Join-Path $cacheRoot "ffmpeg-$FFmpegVersion\ffmpeg.exe"
        $ok = (Test-PinnedFile $ffTarget $FFmpegSha256) -or (Test-PinnedFile $ffCache $FFmpegSha256)
        Write-Host ("[{0}] FFmpeg {1} (target={2})" -f ($(if ($ok) {'OK'} else {'MISSING'}), $FFmpegVersion, $ffTarget))
        if (-not $ok) { $allOk = $false }
    }
    if ($EasyTier) {
        $etDir = Join-Path $output 'easytier'
        $pfDir = Join-Path $env:ProgramFiles 'EasyTier'
        $etCache = Join-Path $cacheRoot "easytier-$EasyTierVersion"
        $coreOk = (Test-PinnedFile (Join-Path $etDir 'easytier-core.exe') $EasyTierCoreSha256) -or
                  (Test-PinnedFile (Join-Path $etCache 'easytier-core.exe') $EasyTierCoreSha256) -or
                  (Test-PinnedFile (Join-Path $pfDir 'easytier-core.exe') $EasyTierCoreSha256)
        $wintunOk = (Test-PinnedFile (Join-Path $etDir 'wintun.dll') $EasyTierWintunSha256) -or
                    (Test-PinnedFile (Join-Path $etCache 'wintun.dll') $EasyTierWintunSha256) -or
                    (Test-PinnedFile (Join-Path $pfDir 'wintun.dll') $EasyTierWintunSha256)
        $ok = $coreOk -and $wintunOk
        Write-Host ("[{0}] EasyTier {1} Windows (core={2}, wintun={3})" -f ($(if ($ok) {'OK'} else {'MISSING'}), $EasyTierVersion, $coreOk, $wintunOk))
        if (-not $ok) { $allOk = $false }
    }
    if ($AndroidEasyTier) {
        $ok = Test-PinnedFile $AndroidJniDest $AndroidJniSha256
        Write-Host ("[{0}] Android EasyTier JNI arm64-v8a ({1})" -f ($(if ($ok) {'OK'} else {'MISSING'}), $AndroidJniDest))
        if (-not $ok) { $allOk = $false }
    }
    if (-not $allOk) { exit 1 }
    exit 0
}

New-Item -ItemType Directory -Path $cacheRoot -Force | Out-Null
New-Item -ItemType Directory -Path $output -Force | Out-Null

# 1. FFmpeg Windows x64
if ($FFmpeg) {
    $ffDest = Join-Path $output 'ffmpeg.exe'
    $ffCacheDir = Join-Path $cacheRoot "ffmpeg-$FFmpegVersion"
    $ffCacheExe = Join-Path $ffCacheDir 'ffmpeg.exe'
    if (Test-PinnedFile $ffDest $FFmpegSha256) {
        Write-Host "[OK] FFmpeg $FFmpegVersion already verified at $ffDest"
    } elseif (Test-PinnedFile $ffCacheExe $FFmpegSha256) {
        Copy-Item -LiteralPath $ffCacheExe -Destination $ffDest -Force
        Write-Host "[OK] FFmpeg $FFmpegVersion restored from cache -> $ffDest"
    } else {
        $zipPath = Join-Path $cacheRoot "ffmpeg-$FFmpegVersion.zip"
        $stage = Join-Path $cacheRoot "stage-ffmpeg-$([guid]::NewGuid().ToString('N'))"
        try {
            Invoke-VerifiedDownload $FFmpegUrls $zipPath $prefix
            $extracted = Extract-VerifiedEntries $zipPath $stage @{ 'ffmpeg.exe' = $FFmpegSha256 }
            New-Item -ItemType Directory -Path $ffCacheDir -Force | Out-Null
            Copy-Item -LiteralPath $extracted['ffmpeg.exe'] -Destination $ffCacheExe -Force
            Copy-Item -LiteralPath $ffCacheExe -Destination $ffDest -Force
            Write-Host "[OK] FFmpeg $FFmpegVersion downloaded, SHA-256 verified -> $ffDest"
        } finally {
            Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue
            Remove-Item -LiteralPath $zipPath -Force -ErrorAction SilentlyContinue
        }
    }
}

# 2. EasyTier Windows x64
if ($EasyTier) {
    $etCacheDir = Join-Path $cacheRoot "easytier-$EasyTierVersion"
    $etOutDir = Join-Path $output 'easytier'
    $pfDir = Join-Path $env:ProgramFiles 'EasyTier'
    $haveCache = (Test-PinnedFile (Join-Path $etCacheDir 'easytier-core.exe') $EasyTierCoreSha256) -and
                 (Test-PinnedFile (Join-Path $etCacheDir 'wintun.dll') $EasyTierWintunSha256) -and
                 (Test-PinnedFile (Join-Path $etCacheDir 'Packet.dll') $EasyTierPacketSha256)
    if (-not $haveCache -and
        (Test-PinnedFile (Join-Path $pfDir 'easytier-core.exe') $EasyTierCoreSha256) -and
        (Test-PinnedFile (Join-Path $pfDir 'wintun.dll') $EasyTierWintunSha256) -and
        (Test-PinnedFile (Join-Path $pfDir 'Packet.dll') $EasyTierPacketSha256)) {
        New-Item -ItemType Directory -Path $etCacheDir -Force | Out-Null
        foreach ($name in @('easytier-core.exe', 'wintun.dll', 'Packet.dll')) {
            Copy-Item -LiteralPath (Join-Path $pfDir $name) -Destination (Join-Path $etCacheDir $name) -Force
        }
        $haveCache = $true
        Write-Host "[OK] EasyTier $EasyTierVersion seeded into cache from $pfDir"
    }
    if (-not $haveCache) {
        $zipPath = Join-Path $cacheRoot "easytier-$EasyTierVersion.zip"
        $stage = Join-Path $cacheRoot "stage-easytier-$([guid]::NewGuid().ToString('N'))"
        try {
            Invoke-VerifiedDownload @($EasyTierWinUrl) $zipPath $prefix
            $expected = @{
                'easytier-core.exe' = $EasyTierCoreSha256
                'wintun.dll'        = $EasyTierWintunSha256
                'Packet.dll'        = $EasyTierPacketSha256
            }
            $extracted = Extract-VerifiedEntries $zipPath $stage $expected
            New-Item -ItemType Directory -Path $etCacheDir -Force | Out-Null
            foreach ($name in $expected.Keys) {
                Copy-Item -LiteralPath $extracted[$name] -Destination (Join-Path $etCacheDir $name) -Force
            }
            Write-Host "[OK] EasyTier $EasyTierVersion downloaded and SHA-256 verified -> $etCacheDir"
        } finally {
            Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue
            Remove-Item -LiteralPath $zipPath -Force -ErrorAction SilentlyContinue
        }
    }
    New-Item -ItemType Directory -Path $etOutDir -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $etCacheDir 'easytier-core.exe') -Destination (Join-Path $etOutDir 'easytier-core.exe') -Force
    Copy-Item -LiteralPath (Join-Path $etCacheDir 'wintun.dll') -Destination (Join-Path $etOutDir 'wintun.dll') -Force
    if ($IncludeLocalPacket) {
        Copy-Item -LiteralPath (Join-Path $etCacheDir 'Packet.dll') -Destination (Join-Path $etOutDir 'Packet.dll') -Force
        Write-Warning 'Copied Packet.dll for LOCAL TESTING ONLY. Do not redistribute Packet.dll in public releases.'
    } else {
        Write-Host "[OK] EasyTier $EasyTierVersion staged to $etOutDir (without Packet.dll; safe for redistribution)"
    }
}

# 3. Android EasyTier JNI library (arm64-v8a)
if ($AndroidEasyTier) {
    $jniCache = Join-Path $cacheRoot "android-easytier-$EasyTierVersion\libeasytier_android_jni.so"
    if (Test-PinnedFile $AndroidJniDest $AndroidJniSha256) {
        Write-Host "[OK] Android EasyTier JNI already verified at $AndroidJniDest"
    } elseif (Test-PinnedFile $jniCache $AndroidJniSha256) {
        New-Item -ItemType Directory -Path (Split-Path -Parent $AndroidJniDest) -Force | Out-Null
        Copy-Item -LiteralPath $jniCache -Destination $AndroidJniDest -Force
        Write-Host "[OK] Android EasyTier JNI restored from cache -> $AndroidJniDest"
    } else {
        $apkPath = Join-Path $cacheRoot "easytier-android-$EasyTierVersion.apk"
        $stage = Join-Path $cacheRoot "stage-android-jni-$([guid]::NewGuid().ToString('N'))"
        try {
            $urls = Resolve-EasyTierAndroidApkUrls $prefix
            Invoke-VerifiedDownload $urls $apkPath $prefix
            $extracted = Extract-VerifiedEntries $apkPath $stage @{ 'lib/arm64-v8a/libeasytier_android_jni.so' = $AndroidJniSha256 }
            New-Item -ItemType Directory -Path (Split-Path -Parent $jniCache) -Force | Out-Null
            Copy-Item -LiteralPath $extracted['lib/arm64-v8a/libeasytier_android_jni.so'] -Destination $jniCache -Force
            New-Item -ItemType Directory -Path (Split-Path -Parent $AndroidJniDest) -Force | Out-Null
            Copy-Item -LiteralPath $jniCache -Destination $AndroidJniDest -Force
            Write-Host "[OK] Android EasyTier JNI extracted and SHA-256 verified -> $AndroidJniDest"
        } finally {
            Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue
            Remove-Item -LiteralPath $apkPath -Force -ErrorAction SilentlyContinue
        }
    }
}
