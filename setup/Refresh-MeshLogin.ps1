#Requires -RunAsAdministrator
$ErrorActionPreference='Stop'
$flag=Join-Path $env:ProgramFiles 'RemoteInput\MeshLogin\configured'
if (!(Test-Path -LiteralPath $flag)) {throw 'Login not configured'}
$alias='RemoteInput-EasyTier'
$ip='10.126.126.1'
$prefix='RemoteInput-EasyTier-RDP'
$profiles = @(Get-NetFirewallProfile -PolicyStore ActiveStore)
if ($profiles.Count -ne 3) {throw 'Missing firewall profiles'}
foreach ($profile in $profiles) {
    if ($profile.Enabled -ne 'True' -or $profile.DefaultInboundAction -ne 'Block' -or $profile.AllowLocalFirewallRules -eq 'False') {
        throw 'All firewall profiles must be enabled and default to blocking inbound traffic'
    }
}
if (Get-NetFirewallRule -PolicyStore ActiveStore -Name 'RemoteDesktop*' -ErrorAction SilentlyContinue |
    Where-Object { $_.Enabled -eq 'True' -and $_.Direction -eq 'Inbound' -and $_.Action -eq 'Allow' }) {
    throw 'An existing Remote Desktop firewall exception is active'
}
$adapter=Get-NetAdapter -Name $alias
if ($adapter.HardwareInterface -or $adapter.Status -ne 'Up' -or $adapter.InterfaceDescription -notmatch 'Wintun|EasyTier') {
    throw "Unexpected adapter type $($adapter.InterfaceDescription)"
}
$addr=Get-NetIPAddress -InterfaceIndex $adapter.ifIndex -AddressFamily IPv4 -IPAddress $ip
if ($addr.PrefixLength -ne 24 -or $addr.AddressState -ne 'Preferred') {throw 'Unexpected EasyTier address'}
$rules=@(Get-NetFirewallRule -PolicyStore ActiveStore -Name "$prefix-*")
$blocks=@($rules | Where-Object { $_.Action -eq 'Block' -and $_.Enabled -eq 'True' -and $_.PrimaryStatus -eq 'OK' })
if ($rules.Count -ne 3 -or $blocks.Count -ne 2) {throw 'Missing blocks'}
foreach ($block in $blocks) {
    $filter=$block|Get-NetFirewallPortFilter
    $expected=if ($block.Name -eq "$prefix-Other") {'TCP'} elseif ($block.Name -eq "$prefix-UDP") {'UDP'} else {throw 'Unexpected block rule'}
    $addresses=$block|Get-NetFirewallAddressFilter
    $outside=if ($expected -eq 'UDP') { @('Any') } else { @('0.0.0.0-10.126.126.0','10.126.126.2-255.255.255.255','::/1','8000::/1') }
    if ((Compare-Object -ReferenceObject @($outside) -DifferenceObject @($addresses.LocalAddress)) -or
        ($addresses.RemoteAddress -join ',') -ne 'Any') {throw 'Unexpected RDP block addresses'}
    if ($block.Direction -ne 'Inbound' -or $block.Profile -ne 'Any' -or $filter.Protocol -ne $expected -or
        ($filter.LocalPort -join ',') -ne '3389') {throw 'Unexpected RDP block scope'}
}
$rule=$rules | Where-Object Name -eq "$prefix-Mesh"
$scope=$rule|Get-NetFirewallAddressFilter
$port=$rule|Get-NetFirewallPortFilter
if ($rule.Profile -ne 'Any' -or $rule.Action -ne 'Allow' -or $rule.Enabled -ne 'True' -or $rule.Direction -ne 'Inbound' -or
    ($scope.LocalAddress -join ',') -ne $ip -or ($scope.RemoteAddress -join ',') -ne '10.126.126.2-10.126.126.254' -or
    $port.Protocol -ne 'TCP' -or ($port.LocalPort -join ',') -ne '3389' -or
    ($rule | Get-NetFirewallServiceFilter).Service -ne 'TermService') {throw 'Refusing to rebind an altered firewall rule'}
if ($rule.PrimaryStatus -ne 'OK' -or (($rule | Get-NetFirewallInterfaceFilter).InterfaceAlias -join ',') -ne $alias) {
    Set-NetFirewallRule -PolicyStore PersistentStore -Name "$prefix-Mesh" -InterfaceAlias $alias
}
$active=Get-NetFirewallRule -PolicyStore ActiveStore -Name "$prefix-Mesh"
if ($active.PrimaryStatus -ne 'OK' -or (($active | Get-NetFirewallInterfaceFilter).InterfaceAlias -join ',') -ne $alias) {
    throw 'Login rule is not active on the expected interface'
}
$listener=Get-CimInstance -Namespace root/cimv2/terminalservices -ClassName Win32_TSGeneralSetting -Filter "TerminalName='RDP-Tcp'"
if ($listener.UserAuthenticationRequired -ne 1 -or !(Get-NetTCPConnection -LocalPort 3389 -State Listen -ErrorAction SilentlyContinue)) {
    throw 'NLA or RDP listener not ready'
}
Write-Output "Ready on $alias $ip/24 with NLA, TCP port 3389 only"
