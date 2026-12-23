#Requires -RunAsAdministrator
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$package = Join-Path $PSScriptRoot 'vdd-x64-26.12.3.zip'
$sha = '9238068c6288e05445381e7bfb111d71e1a554d44f5f9293d5156d181c83c066'
$root = Join-Path $env:ProgramFiles 'RemoteInput\Display-26.12.3'
$log = Join-Path $root 'install.log'
New-Item -ItemType Directory -Path $root -Force | Out-Null
function Write-InstallStatus([string]$Text) {
    Write-Host $Text
    Add-Content -LiteralPath $log -Value ("$(Get-Date -Format s) $Text") -Encoding UTF8
}
try {
    Write-InstallStatus 'Checking the signed x64 display package'
    $previous=Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" | Where-Object {
        $_.ProcessId -ne $PID -and $_.CommandLine -like '*Install-Display.ps1*'
    }
    if ($previous) {
        # Do not interrupt another install.
        throw 'Another install process is still running.'
    }
    if (-not [Environment]::Is64BitProcess -or $env:PROCESSOR_ARCHITECTURE -ne 'AMD64') { throw 'Requires Windows x64' }
    if (Get-PnpDevice -Class Display -PresentOnly | Where-Object { $_.FriendlyName -like '*Virtual Display*' }) {
        Write-InstallStatus 'Existing virtual display found. No change.'
        exit 0
    }
    $copy = Join-Path $root 'driver.zip'
    Copy-Item -LiteralPath $package -Destination $copy -Force
    if ((Get-FileHash -LiteralPath $copy -Algorithm SHA256).Hash -ne $sha) {throw 'Archive digest mismatch'}
    Expand-Archive -LiteralPath $copy -DestinationPath $root -Force
    foreach ($file in 'MttVDD.cat','MttVDD.dll') {
        $sig = Get-AuthenticodeSignature -LiteralPath (Join-Path $root $file)
        if ($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Subject -notlike 'CN=SignPath Foundation,*') {
            throw "Invalid publisher or signature on $file"
        }
    }
    $inf = Join-Path $root 'MttVDD.inf'
    if ((Get-FileHash -LiteralPath $inf).Hash -ne '2CB2BBF71A3174BC37E5E12BE245EB8B767B6B3AAC0AB2B36DA55CCC61F943B9') {throw 'Unexpected INF'}
    Add-Type -TypeDefinition @"
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
public static class DisplaySetup {
    [StructLayout(LayoutKind.Sequential)]
    struct DeviceInfo {public int size; public Guid cls; public uint instance; public IntPtr reserved;}
    [DllImport("setupapi.dll",SetLastError=true)] static extern IntPtr SetupDiCreateDeviceInfoList(ref Guid cls, IntPtr parent);
    [DllImport("setupapi.dll",SetLastError=true,CharSet=CharSet.Unicode)] static extern bool SetupDiCreateDeviceInfoW(IntPtr list, string name, ref Guid cls,string desc,IntPtr parent,uint flags,ref DeviceInfo dev);
    [DllImport("setupapi.dll",SetLastError=true,CharSet=CharSet.Unicode)] static extern bool SetupDiSetDeviceRegistryPropertyW(IntPtr list,ref DeviceInfo dev,uint property,byte[] data,int size);
    [DllImport("setupapi.dll",SetLastError=true)] static extern bool SetupDiCallClassInstaller(uint action,IntPtr list,ref DeviceInfo dev);
    [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr list);
    [DllImport("newdev.dll",SetLastError=true,CharSet=CharSet.Unicode)] static extern bool UpdateDriverForPlugAndPlayDevicesW(IntPtr parent,string id,string inf,uint flags,out bool reboot);
    static void Check(bool ok) { if(!ok)throw new Win32Exception(Marshal.GetLastWin32Error()); }
    public static bool Install(string inf) {
        Guid cls=new Guid("4D36E968-E325-11CE-BFC1-08002BE10318");
        var list=SetupDiCreateDeviceInfoList(ref cls,IntPtr.Zero);
        Check(list!=new IntPtr(-1));
        DeviceInfo dev=new DeviceInfo();
        dev.size=Marshal.SizeOf(typeof(DeviceInfo));
        bool created=false;
        try {
            const string id=@"Root\MttVDD";
            Check(SetupDiCreateDeviceInfoW(list,"Display",ref cls,"Virtual Display Driver",IntPtr.Zero,1,ref dev));
            byte[] bytes=Encoding.Unicode.GetBytes(id+"\0\0");
            Check(SetupDiSetDeviceRegistryPropertyW(list,ref dev,1,bytes,bytes.Length));
            Check(SetupDiCallClassInstaller(0x19,list,ref dev)); // DIF_REGISTERDEVICE
            created=true;
            bool reboot;
            Check(UpdateDriverForPlugAndPlayDevicesW(IntPtr.Zero,id,inf,0,out reboot));
            return reboot;
        } catch {
            if(created) SetupDiCallClassInstaller(5,list,ref dev); // DIF_REMOVE only our newly registered device
            throw;
        } finally { SetupDiDestroyDeviceInfoList(list); }
    }
}
"@
    Write-InstallStatus 'Registering Root\MttVDD with Windows SetupAPI'
    $reboot = [DisplaySetup]::Install($inf)
    Write-InstallStatus "Driver installed. Restart requested by Windows: $reboot"
    if ($reboot) { exit 3010 }
    Start-Sleep -Seconds 3
    $driver = Get-CimInstance Win32_PnPSignedDriver -Filter "DeviceClass='DISPLAY'" |
        Where-Object { $_.DeviceName -eq 'Virtual Display Driver' -and $_.DriverVersion -eq '26.12.3.103' }
    if (-not $driver) {throw 'Driver registration completed. Verify device status before use.'}
    Write-InstallStatus "Verified $($driver.DeviceID) $($driver.DriverVersion) $($driver.InfName)"
    exit 0
} catch {
    Write-InstallStatus $_.Exception.Message
    exit 1
}
