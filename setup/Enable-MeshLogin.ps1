#Requires -RunAsAdministrator
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$alias = 'RemoteInput-EasyTier'
$ip = '10.126.126.1'
$prefix = 'RemoteInput-EasyTier-RDP'
$root = Join-Path $env:ProgramFiles 'RemoteInput\MeshLogin'
New-Item -ItemType Directory -Path $root -Force | Out-Null
$log = Join-Path $root 'install.log'
$created = @()
$enableRequested = $false
$core = $null
$ts = 'HKLM:\SYSTEM\CurrentControlSet\Control\Terminal Server'
function Write-LoginStatus([string]$Text) {
    Write-Host $Text
    Add-Content -LiteralPath $log -Value ("$(Get-Date -Format s) $Text") -Encoding UTF8
}
function Set-LoginState([uint32]$Value) {
    $settings = Get-CimInstance -Namespace root/cimv2/terminalservices -ClassName Win32_TerminalServiceSetting
    $outcome = Invoke-CimMethod -InputObject $settings -MethodName SetAllowTSConnections -Arguments @{
        AllowTSConnections=$Value
        ModifyFirewallException=[uint32]0
    }
    if ($outcome.ReturnValue -ne 0) {throw "Windows refused remote desktop setting $($outcome.ReturnValue)"}
}
function Assert-ProfileSafety {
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
}
try {
    Write-LoginStatus 'Checking Windows remote desktop prerequisites'
    $listener = Get-ItemProperty "$ts\WinStations\RDP-Tcp"
    if ($listener.PortNumber -ne 3389 -or $listener.UserAuthentication -ne 1) {throw 'Need NLA with default port 3389'}
    $policy = Get-ItemProperty 'HKLM:\SOFTWARE\Policies\Microsoft\Windows NT\Terminal Services' -ErrorAction SilentlyContinue
    if ($null -ne $policy.fDenyTSConnections -or $policy.UserAuthentication -eq 0) {throw 'Remote desktop is managed by policy'}
    if ((Get-ItemProperty $ts).fDenyTSConnections -ne 1) {
        if (Test-Path (Join-Path $root 'configured')) {Write-LoginStatus 'Existing setup retained'; exit 0}
        throw 'Remote Desktop was already enabled independently. No changes made.'
    }
    Assert-ProfileSafety
    if (Get-NetFirewallRule -Name "$prefix-*" -ErrorAction SilentlyContinue) {throw 'Previous firewall setup exists'}
    if (Get-NetIPAddress -AddressFamily IPv4 | Where-Object IPAddress -like '10.126.126.*') {throw 'Dedicated subnet in use. Stop EasyTier before setup.'}
    if (Get-NetAdapter -Name $alias -ErrorAction SilentlyContinue) {throw 'Dedicated interface name already in use'}
    $exe = Join-Path $env:ProgramFiles 'EasyTier\easytier-core.exe'
    if ((Get-FileHash $exe).Hash -ne 'DA7EB2D24B5416F3D3407636949E964A0750E3F9DC53A828CB6799A57EAD445D' -or
        (Get-FileHash (Join-Path (Split-Path $exe) 'wintun.dll')).Hash -ne 'E5DA8447DC2C320EDC0FC52FA01885C103DE8C118481F683643CACC3220DAFCE') {
        throw 'Expected the verified local EasyTier 2.6.4 core and Wintun'
    }
    # A short-lived, isolated adapter lets Windows validate the exact interface
    # alias. Do not import user credentials, public peers, or any proxy routes.
    $info = New-Object System.Diagnostics.ProcessStartInfo
    $info.FileName = $exe
    $info.Arguments = "--dev-name $alias --ipv4 $ip/24 --no-listener --disable-upnp true --disable-ipv6 true --network-name ri-$([guid]::NewGuid().ToString('N'))"
    $info.WorkingDirectory = Split-Path $exe
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    foreach ($key in @($info.EnvironmentVariables.Keys)) { if ($key -like 'ET_*') { $info.EnvironmentVariables.Remove($key) } }
    $info.EnvironmentVariables['ET_NETWORK_SECRET'] = [guid]::NewGuid().ToString('N')
    Write-LoginStatus 'Testing a temporary EasyTier adapter with no peers'
    $core = [Diagnostics.Process]::Start($info)
    for ($n=0; $n -lt 20; $n++) {
        if ($core.HasExited) {throw 'The temporary EasyTier adapter exited'}
        $addr = Get-NetIPAddress -AddressFamily IPv4 -IPAddress $ip -ErrorAction SilentlyContinue
        if ($addr -and $addr.AddressState -eq 'Preferred') {break}
        Start-Sleep -Milliseconds 500
    }
    if (!$addr -or $addr.InterfaceAlias -ne $alias -or $addr.PrefixLength -ne 24) {
        throw "Temporary adapter address mismatch: $($addr.InterfaceAlias) /$($addr.PrefixLength)"
    }
    $adapter = Get-NetAdapter -InterfaceIndex $addr.InterfaceIndex
    if ($adapter.HardwareInterface -or $adapter.Status -ne 'Up') {throw 'Not an active virtual adapter'}
    Write-LoginStatus "Verified $alias ($ip/24), installing firewall restrictions"
    # Block every other destination and every UDP RDP packet before enabling
    # the service. Only permit TCP to TermService on the verified virtual NIC.
    $outside = @('0.0.0.0-10.126.126.0','10.126.126.2-255.255.255.255','::/1','8000::/1')
    $common = @{Direction='Inbound';LocalPort=3389;Profile='Any';Enabled='True';PolicyStore='PersistentStore';EdgeTraversalPolicy='Block'}
    $created += New-NetFirewallRule @common -Name "$prefix-Other" -DisplayName "$prefix-Other" -Action Block -Protocol TCP -LocalAddress $outside
    $created += New-NetFirewallRule @common -Name "$prefix-UDP" -DisplayName "$prefix-UDP" -Action Block -Protocol UDP
    $created += New-NetFirewallRule @common -Name "$prefix-Mesh" -DisplayName "$prefix-Mesh" -Action Allow -Protocol TCP -LocalAddress $ip -RemoteAddress '10.126.126.2-10.126.126.254' -InterfaceAlias $alias -Service TermService
    $active = @(Get-NetFirewallRule -PolicyStore ActiveStore -Name "$prefix-*")
    $allow = $active | Where-Object Name -eq "$prefix-Mesh"
    if ($active.Count -ne 3 -or @($active | Where-Object { $_.Enabled -ne 'True' }).Count -or
        ($allow | Get-NetFirewallInterfaceFilter).InterfaceAlias -notcontains $alias -or
        ($allow | Get-NetFirewallAddressFilter).LocalAddress -notcontains $ip -or
        ($allow | Get-NetFirewallServiceFilter).Service -ne 'TermService') {throw 'Firewall scope verification failed'}
    Assert-ProfileSafety
    $enableRequested = $true
    Set-LoginState 1
    Start-Service TermService
    for ($n=0; $n -lt 15; $n++) {
        if (Get-NetTCPConnection -State Listen -LocalPort 3389 -ErrorAction SilentlyContinue) {break}
        Start-Sleep -Seconds 1
    }
    $rdp = Get-CimInstance -Namespace root/cimv2/terminalservices -ClassName Win32_TSGeneralSetting -Filter "TerminalName='RDP-Tcp'"
    if ($n -eq 15 -or $rdp.UserAuthenticationRequired -ne 1 -or (Get-ItemProperty $ts).fDenyTSConnections -ne 0) {
        throw 'Listener or required NLA verification failed'
    }
    Assert-ProfileSafety
    Set-Content -LiteralPath (Join-Path $root 'configured') -Value "$alias $ip" -Encoding ASCII
    Write-LoginStatus 'Verified RDP TCP listener, NLA and scoped firewall. No broad RDP exception was enabled.'
} catch {
    Write-LoginStatus ("Failure at line {0}: {1}" -f $_.InvocationInfo.ScriptLineNumber,$_.Exception.Message)
    if ($enableRequested) {
        try { Set-LoginState 0 } catch { Write-LoginStatus 'Rollback failed. Retaining firewall protection.'; exit 2 }
    }
    foreach ($r in $created) {Remove-NetFirewallRule -Name $r.Name -PolicyStore PersistentStore}
    exit 1
} finally {
    if ($core -and !$core.HasExited) { $core.Kill(); [void]$core.WaitForExit(5000) }
}
exit 0
