#Requires -RunAsAdministrator
$ErrorActionPreference='Stop'
$marker = Join-Path $env:ProgramFiles 'RemoteInput\MeshLogin\configured'
if (!(Test-Path -LiteralPath $marker)) {throw 'No managed login setting found'}
$settings=Get-CimInstance -Namespace root/cimv2/terminalservices -ClassName Win32_TerminalServiceSetting
$result=Invoke-CimMethod -InputObject $settings -MethodName SetAllowTSConnections -Arguments @{AllowTSConnections=[uint32]0;ModifyFirewallException=[uint32]0}
if ($result.ReturnValue -ne 0 -or (Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\Terminal Server').fDenyTSConnections -ne 1) {throw 'Windows did not turn off remote desktop. Retaining firewall restrictions.'}
foreach($suffix in 'Mesh','UDP','Other'){
    Remove-NetFirewallRule -Name "RemoteInput-EasyTier-RDP-$suffix" -PolicyStore PersistentStore
}
Remove-Item -LiteralPath $marker
