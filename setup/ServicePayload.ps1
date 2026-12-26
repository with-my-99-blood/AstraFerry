# Shared by the build and elevated installer. Never enumerate a source directory.
$serviceFiles = @('remote-input-service.exe','remote-input-host.exe','remote-input-bridge.exe','remote-input-privacy.exe','remote-input-capture.exe','ffmpeg.exe')

function Assert-PlainServicePath([string]$Path) {
    $item = Get-Item -LiteralPath $Path -Force -ErrorAction Stop
    if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Linked path rejected: $Path" }
}

function Get-ServicePayloadHashes([string]$Directory) {
    Assert-PlainServicePath $Directory
    foreach ($name in $serviceFiles) {
        $file = Join-Path $Directory $name
        Assert-PlainServicePath $file
        (Get-FileHash -LiteralPath $file -Algorithm SHA256 -ErrorAction Stop).Hash
    }
}

function Copy-VerifiedServicePayload([string]$Source, [string]$Stage, [string[]]$Expected) {
    if ($Expected.Count -ne $serviceFiles.Count) { throw 'Missing or incomplete build manifest' }
    Assert-PlainServicePath $Source
    Assert-PlainServicePath (Split-Path -Parent $Stage)
    if (Test-Path -LiteralPath $Stage) { throw 'Staging directory already exists' }
    New-Item -ItemType Directory -Path $Stage -ErrorAction Stop | Out-Null
    try {
        for ($i=0; $i -lt $serviceFiles.Count; $i++) {
            $name = $serviceFiles[$i]
            $src = Join-Path $Source $name
            $dst = Join-Path $Stage $name
            Assert-PlainServicePath $src
            [IO.File]::Copy($src,$dst,$false)
            Assert-PlainServicePath $dst
            if ($Expected[$i] -notmatch '^[A-F0-9]{64}$' -or
                (Get-FileHash -LiteralPath $dst -Algorithm SHA256).Hash -ne $Expected[$i]) {
                throw "Unexpected component digest: $name"
            }
        }
    } catch {
        $failure = $_
        try { Remove-ServiceStage (Split-Path -Parent $Stage) $Stage }
        catch { Write-Warning "Staging cleanup refused or failed: $_" }
        throw $failure
    }
}

function Remove-ServiceStage([string]$Root, [string]$Stage) {
    $parent = [IO.Path]::GetFullPath($Root)
    $path = [IO.Path]::GetFullPath($Stage)
    if ([IO.Path]::GetDirectoryName($path) -ne $parent -or
        [IO.Path]::GetFileName($path) -notmatch '^stage-[a-f0-9]{32}$') {
        throw 'Unexpected staging path'
    }
    Assert-PlainServicePath $parent
    Assert-PlainServicePath $path
    $files = [IO.Directory]::GetFileSystemEntries($path)
    foreach ($file in $files) {
        Assert-PlainServicePath $file
        if ([IO.Directory]::Exists($file) -or
            [IO.Path]::GetFileName($file) -notin ($serviceFiles + 'service.sha256')) {
            throw 'Unexpected staging entry'
        }
    }
    foreach ($file in $files) { [IO.File]::Delete($file) }
    [IO.Directory]::Delete($path, $false)
}

function Get-ServiceRemovalFiles([string]$Directory, [switch]$ServiceRoot) {
    Assert-PlainServicePath $Directory
    $allowed = $serviceFiles + 'service.sha256'
    if ($ServiceRoot) {
        $allowed = @('configured','host-dir.txt','remote-input-service.exe','service.log','install.log')
    }
    $files = [IO.Directory]::GetFiles($Directory)
    foreach ($file in $files) {
        Assert-PlainServicePath $file
        if ([IO.Path]::GetFileName($file) -notin $allowed) {
            throw "Unexpected service file, preserving directory: $file"
        }
    }
    return $files
}

function Get-ServiceRemovalPlan([string]$ServiceRoot) {
    $parent = Split-Path -Parent $ServiceRoot
    foreach ($path in @($parent,$serviceRoot)) {
        if ([IO.File]::GetAttributes($path) -band [IO.FileAttributes]::ReparsePoint) { throw 'Linked service directory' }
    }
    $dirs = @($serviceRoot)
    foreach ($entry in [IO.Directory]::GetDirectories($serviceRoot)) {
        if ([IO.File]::GetAttributes($entry) -band [IO.FileAttributes]::ReparsePoint) { throw 'Linked component directory' }
        if ([IO.Path]::GetFileName($entry) -notmatch '^(Runtime|stage-[a-f0-9]{32})$' -or
            [IO.Directory]::GetDirectories($entry).Length) { throw 'Unexpected service subdirectory' }
        $dirs += $entry
    }
    # Validate every directory before deleting any files. Never re-enumerate for deletion.
    $files = @(foreach ($dir in $dirs) {
        Get-ServiceRemovalFiles $dir -ServiceRoot:($dir -eq $serviceRoot)
    })
    return [pscustomobject]@{ Files = $files; Directories = $dirs }
}
