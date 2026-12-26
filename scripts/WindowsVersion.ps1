# Product metadata for the distribution build. Works in Windows PowerShell 5.1 and pwsh.
$releaseVersion = (Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\VERSION') -Raw).Trim()
if ($releaseVersion -notmatch '^(\d+)\.(\d+)\.(\d+)(-[A-Za-z0-9.][A-Za-z0-9.-]*)?$') { throw 'Invalid VERSION' }
$numericVersion = "$($Matches[1]).$($Matches[2]).$($Matches[3]).0"
foreach ($part in $numericVersion.Split('.')) {
    if ([int]$part -gt 65534) { throw 'VERSION field exceeds the Windows compiler range' }
}

function Write-AssemblyVersionSource([string]$Path) {
    @"
using System.Reflection;
[assembly: AssemblyProduct("AstraFerry")]
[assembly: AssemblyCompany("AstraFerry contributors")]
[assembly: AssemblyFileVersion("$numericVersion")]
[assembly: AssemblyInformationalVersion("$releaseVersion")]
"@ | Set-Content -LiteralPath $Path -Encoding ASCII
}

function New-NativeVersionResource([string]$Name, [string]$Directory) {
    $kits = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Windows Kits\10\bin'
    $rc = Get-ChildItem -Path "$kits\*\x64\rc.exe" -File |
        Sort-Object { [version]$_.Directory.Parent.Name } -Descending | Select-Object -First 1
    if (!$rc) { throw 'Install the Windows 10/11 SDK x64 resource compiler.' }
    $fields = $numericVersion.Replace('.', ',')
    $source = Join-Path $Directory "$Name.rc"
    @"
1 VERSIONINFO
FILEVERSION $fields
PRODUCTVERSION $fields
FILEOS 0x40004
FILETYPE 1
BEGIN
  BLOCK "StringFileInfo"
  BEGIN
    BLOCK "040904B0"
    BEGIN
      VALUE "CompanyName", "AstraFerry contributors\0"
      VALUE "FileDescription", "AstraFerry $Name\0"
      VALUE "FileVersion", "$numericVersion\0"
      VALUE "InternalName", "$Name\0"
      VALUE "OriginalFilename", "$Name.exe\0"
      VALUE "ProductName", "AstraFerry\0"
      VALUE "ProductVersion", "$releaseVersion\0"
    END
  END
  BLOCK "VarFileInfo"
  BEGIN
    VALUE "Translation", 0x0409, 1200
  END
END
"@ | Set-Content -LiteralPath $source -Encoding ASCII
    # Cargo tracks the link argument, not the contents of a standalone .res.
    $id = (Get-FileHash -LiteralPath $source).Hash.Substring(0,16)
    $res = Join-Path $Directory "$Name-$id.res"
    Push-Location -LiteralPath $Directory
    try {
        & $rc.FullName /nologo /fo "$Name-$id.res" "$Name.rc" | Out-Host
        if ($LASTEXITCODE) { throw "Resource compilation failed for $Name" }
    } finally { Pop-Location }
    return $res
}

function Build-GoWindowsProgram([string]$Name, [string]$Package, [string]$Destination, [string]$Directory) {
    $object = Join-Path $Directory "$Name.syso"
    $tools = Join-Path $PSScriptRoot 'winres'
    go -C $tools run -mod=readonly . $Name $releaseVersion $numericVersion $object
    if ($LASTEXITCODE) { throw "COFF resource generation failed for $Name" }
    # The Go linker reads COFF resources directly, outside the Go overlay.
    $localObject = Join-Path (Resolve-Path -LiteralPath $Package).Path 'astraferry_windows_amd64.syso'
    [IO.File]::Copy($object, $localObject, $false)
    try {
        go build -mod=readonly -trimpath -o (Join-Path $Destination "$Name.exe") -ldflags "-X main.buildVersion=$releaseVersion" $Package
        if ($LASTEXITCODE) { throw "Go build failed for $Name" }
    } finally {
        [IO.File]::Delete($localObject)
    }
}
