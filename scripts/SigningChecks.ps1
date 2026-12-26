# Shared checks for the GitHub Actions pipeline and local release rehearsals.
. (Join-Path $PSScriptRoot 'WindowsVersion.ps1')
. (Join-Path $PSScriptRoot '../setup/ServicePayload.ps1')
$runtimeNames = @('remote-input.exe','remote-input-host.exe','remote-input-bridge.exe',
    'remote-input-capture.exe','remote-input-privacy.exe','remote-input-service.exe','remote-input-rendezvous.exe')
$setupName = 'remote-input-setup.exe'
$ffmpegDigest = '3256173F3F8BFFD7DF12227C68ADF68025EDB1832273A9530688A7BB1ED8EDEC'

function Assert-SigningConfiguration([string]$Stage, [string[]]$Names) {
    [xml]$xml = Get-Content -LiteralPath (Join-Path $PSScriptRoot "../signpath/$Stage.xml") -Raw
    $rootNode = $xml.DocumentElement
    $zip = $rootNode.'zip-file'
    if ($rootNode.NamespaceURI -ne 'http://signpath.io/artifact-configuration/v1' -or
        $rootNode.parameters.parameter.name -cne 'version' -or $rootNode.parameters.parameter.required -cne 'true' -or
        $zip.ChildNodes.Count -ne $Names.Count) { throw "Invalid $Stage configuration" }
    foreach ($name in $Names) {
        $matchesByName = @($zip.ChildNodes | Where-Object { $_.path -ceq $name })
        $pe = $matchesByName[0]
        if ($matchesByName.Count -ne 1 -or $pe.LocalName -ne 'pe-file' -or
            $pe.'original-filename' -cne $name -or $pe.'product-name' -cne 'AstraFerry' -or
            $pe.'product-version' -cne '${version}' -or $pe.ChildNodes.Count -ne 1 -or
            $pe.FirstChild.LocalName -ne 'authenticode-sign') { throw "Invalid signing rule for $name" }
    }
}

function Assert-ProgramSet([string]$Directory, [string[]]$Names, [switch]$Signed) {
    Assert-PlainServicePath $Directory
    $entries = @(Get-ChildItem -LiteralPath $Directory -Force)
    if ($entries.Count -ne $Names.Count -or (Compare-Object $Names $entries.Name -CaseSensitive)) {
        throw "Unexpected signing contents in $Directory"
    }
    if ($Signed -and $env:SIGNPATH_CERT_SHA256 -notmatch '^[a-fA-F0-9]{64}$') {
        throw 'Missing approved SignPath certificate SHA-256'
    }
    foreach ($entry in $entries) {
        Assert-PlainServicePath $entry.FullName
        if ($entry.PSIsContainer) { throw "Not an executable: $entry" }
        $info = $entry.VersionInfo
        if ($info.ProductName -cne 'AstraFerry' -or $info.ProductVersion -cne $releaseVersion -or
            $info.OriginalFilename -cne $entry.Name -or $info.FileVersion -cne $numericVersion) {
            throw "PE metadata mismatch: $entry"
        }
        $sig = Get-AuthenticodeSignature -LiteralPath $entry.FullName
        if ($Signed) {
            if ($sig.Status -ne 'Valid' -or $sig.SignatureType -ne 'Authenticode' -or !$sig.TimeStamperCertificate -or
                $sig.SignerCertificate.GetCertHashString([Security.Cryptography.HashAlgorithmName]::SHA256) -ne $env:SIGNPATH_CERT_SHA256) {
                throw "Untrusted, untimestamped or unexpected publisher: $entry"
            }
        } elseif ($sig.Status -ne 'NotSigned') {
            throw "Expected unsigned input: $entry"
        }
    }
}

function Assert-SetupManifest([string]$Directory) {
    $ff = Join-Path $Directory 'ffmpeg.exe'
    if ((Get-FileHash -LiteralPath $ff).Hash -ne $ffmpegDigest) { throw 'Unexpected FFmpeg' }
    $exe = Join-Path $Directory $setupName
    $assembly = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($exe))
    $reader = [IO.StreamReader]::new($assembly.GetManifestResourceStream('service.sha256'))
    try { $lines = $reader.ReadToEnd().TrimEnd() -split '\r?\n' } finally { $reader.Dispose() }
    $hashes = @(Get-ServicePayloadHashes $Directory)
    if ($lines.Count -ne 6 -or ($lines -join ',') -cne ($hashes -join ',')) {
        throw 'Embedded service.sha256 does not match final payload'
    }
    $stream = $assembly.GetManifestResourceStream('vdd-x64-26.12.3.zip')
    try {
        if ((Get-FileHash -InputStream $stream).Hash -ne '9238068C6288E05445381E7BFB111D71E1A554D44F5F9293D5156D181C83C066') {
            throw 'Unexpected virtual display driver resource'
        }
    } finally { $stream.Dispose() }
}
