param([string]$Directory = (Join-Path $PSScriptRoot '..\dist'))
$ErrorActionPreference = 'Stop'
$base = (Resolve-Path $Directory).Path
$asm = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Join-Path $base 'remote-input.exe')))
$check = $asm.GetType('RemoteInput.Launcher').GetMethod('PayloadMismatch', [Reflection.BindingFlags]'NonPublic,Static')
. "$PSScriptRoot\..\setup\ServicePayload.ps1"
$test = Join-Path $PSScriptRoot ("..\target\compat-" + [guid]::NewGuid().ToString('N'))
try {
    $a = (New-Item -ItemType Directory -Path "$test\a" -Force).FullName
    $b = (New-Item -ItemType Directory -Path "$test\b" -Force).FullName
    foreach ($file in $serviceFiles) {
        foreach ($dir in $a,$b) { [IO.File]::WriteAllText((Join-Path $dir $file),'A') }
    }
    if ($null -ne $check.Invoke($null,@($a,$b))) { throw 'Matching files rejected' }
    foreach ($file in $serviceFiles) {
        $path = Join-Path $b $file
        [IO.File]::WriteAllText($path,'B')
        if ($check.Invoke($null,@($a,$b)) -ne $file) { throw "Mismatch missed: $file" }
        [IO.File]::WriteAllText($path,'A')
    }
    $runtime = Join-Path $env:ProgramFiles 'RemoteInput\Service\Runtime'
    if (Test-Path -LiteralPath $runtime) {
        $mismatch = $check.Invoke($null,@($base.ToString(),$runtime.ToString()))
        if ($mismatch) { Write-Host "Installed service differs: $mismatch" }
    }
    Write-Host "PASS matching payload and $($serviceFiles.Count) independent same-length mismatches"
} finally {
    if (Test-Path -LiteralPath $test) { Remove-Item -LiteralPath $test -Recurse -Force -ErrorAction SilentlyContinue }
}
