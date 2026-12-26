using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Windows.Forms;

namespace RemoteInput
{
    internal sealed partial class Launcher
    {
        private void HandleAddressSelectionChanged()
        {
            if (updatingAddresses)
                return;
            if (!remoteMode.Checked)
                UpdateLanTip();
            if (IsHostRunning && !stopping && runningAllInterfaces && pageUrl.TextLength != 0)
            {
                var selected = addresses.SelectedItem as AddressChoice;
                if (selected != null && selected.IP != null)
                {
                    pageUrl.Text = "http://" + FormatHostPort(selected.IP, runningPort) + "/";
                    note.Text = Ui("已切换显示地址（无需重启主机），请用手机打开新地址。", "Switched address without restarting.");
                }
            }
            UpdateButtons();
            UpdateQrCode();
        }

        private void UpdateLanTip()
        {
            var selected = addresses.SelectedItem as AddressChoice;
            if (meshMode.Checked)
            {
                if (selected == null || selected.IP == null)
                {
                    modeTip.Text = Ui("未检测到异地组网网卡。不同网络直连推荐：① 电脑与手机安装 EasyTier（国内直连/校园网友好）或 Tailscale 并加入同一网络；② 点上方「刷新」自动识别组网 IP；③ 启动后用手机打开地址即可。点下方「组网教程」查看步骤。", "Join the same mesh VPN on both devices, then click Refresh and start the host.");
                    modeTip.ForeColor = Amber;
                }
                else if (!String.IsNullOrEmpty(activeProxyTun))
                {
                    modeTip.Text = Ui("已识别组网地址（", "VPN adapter: ") + selected.Name + Ui("）。检测到代理 TUN（", ". Proxy tunnel: ") + activeProxyTun + Ui("）正在运行：若手机无法访问，请在代理中放行组网网段或关闭 TUN。", ". Check that the VPN subnet is routed correctly if the phone cannot connect.");
                    modeTip.ForeColor = Amber;
                }
                else if (!firewallReady)
                {
                    modeTip.Text = Ui("已识别组网地址。请先点下方「放行防火墙」（允许所有网络配置），避免虚拟组网网卡被 Windows 防火墙拦截。", "Check Windows Firewall. The Allow firewall option applies to all network profiles.");
                    modeTip.ForeColor = Amber;
                }
                else
                {
                    modeTip.Text = Ui("异地组网已就绪：双方无需在同一局域网，只要电脑和手机连入同一组网（EasyTier / Tailscale / ZeroTier），启动后手机打开地址即可低延迟远程控制。", "Mesh ready. Join the same network on your phone and open the host address.");
                    modeTip.ForeColor = Green;
                }
                return;
            }

            if (selected == null || selected.IP == null || IPAddress.IsLoopback(selected.IP))
            {
                modeTip.Text = Ui("仅本机地址，适合先在当前电脑浏览器查看效果。手机连接请选择 Wi-Fi、热点、IPv6 或切换「异地组网」。", "This address works on the PC only. Choose Wi-Fi, a hotspot or a mesh VPN for your phone.");
                modeTip.ForeColor = Muted;
            }
            else if (selected.Hotspot)
            {
                modeTip.Text = Ui("已选热点地址（可绕过校园网客户端隔离）。手机连上此热点后即可打开控制页面。", "Connect the phone to the PC hotspot before opening the host address.");
                modeTip.ForeColor = Green;
            }
            else if (selected.IP.AddressFamily == AddressFamily.InterNetworkV6)
            {
                modeTip.Text = Ui("已选 IPv6 地址。若校园网隔离了 IPv4，可尝试用手机直接打开此 IPv6 地址。", "IPv6 selected. For isolated Wi-Fi, try a hotspot or mesh VPN.");
                modeTip.ForeColor = Muted;
            }
            else if (!String.IsNullOrEmpty(activeProxyTun))
            {
                modeTip.Text = Ui("检测到代理 TUN 模式（", "Proxy tunnel (") + activeProxyTun + Ui("）正在接管默认路由，可能拦截校园网跨网段访问。建议关闭代理 TUN；若校园网开启了 AP 客户端隔离，请优先试列表中的 IPv6 地址，或点「开启热点」/ 切换「异地组网」。", ") manages the default route. Check VPN routing if the phone cannot connect.");
                modeTip.ForeColor = Amber;
            }
            else if (!firewallReady)
            {
                modeTip.Text = Ui("校园网/公用 Wi-Fi 可能被防火墙拦截：请先点「放行防火墙」。若仍超时，通常是校园网开启了 AP 客户端隔离，建议优先试 IPv6 地址、点「开启热点」（共享校园网直连），或切换「异地组网」。", "On isolated Wi-Fi, try IPv6, a PC hotspot or a mesh VPN. Check Windows Firewall.");
                modeTip.ForeColor = Amber;
            }
            else
            {
                modeTip.Text = Ui("校园网常开启 AP 客户端隔离（学校网络层直接阻断电脑与手机的 IPv4 直连）。若打开超时，请优先试 IPv6 地址、点「开启热点」（电脑热点仍共享校园网，低延迟直连），或切换「异地组网」。", "On isolated Wi-Fi, try IPv6, a PC hotspot or a mesh VPN. Check Windows Firewall.");
                modeTip.ForeColor = Muted;
            }
        }

        private void RefreshAddresses()
        {
            var selected = addresses.SelectedItem as AddressChoice;
            IPAddress previousIP = selected == null ? null : selected.IP;
            lanChoices.Clear();
            meshChoices.Clear();
            var seenLan = new HashSet<IPAddress>();
            var seenMesh = new HashSet<IPAddress>();
            activeProxyTun = null;
            try
            {
                foreach (var network in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (network.OperationalStatus != OperationalStatus.Up ||
                        network.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                        continue;
                    var properties = network.GetIPProperties();
                    bool hasV4Gateway = properties.GatewayAddresses.Any(gateway =>
                        gateway.Address.AddressFamily == AddressFamily.InterNetwork &&
                        !gateway.Address.Equals(IPAddress.Any));
                    bool hasV6Gateway = properties.GatewayAddresses.Any(gateway =>
                        gateway.Address.AddressFamily == AddressFamily.InterNetworkV6 &&
                        !gateway.Address.Equals(IPAddress.IPv6Any));
                    if (activeProxyTun == null && hasV4Gateway && IsProxyTunAdapter(network, properties))
                        activeProxyTun = network.Name;
                    bool isWifi = network.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;
                    bool isEthernet = network.NetworkInterfaceType == NetworkInterfaceType.Ethernet ||
                        network.NetworkInterfaceType == NetworkInterfaceType.GigabitEthernet ||
                        network.NetworkInterfaceType == NetworkInterfaceType.FastEthernetT;
                    bool excluded = IsExcludedAdapter(network);

                    UnicastIPAddressInformation bestLanV6 = null;
                    UnicastIPAddressInformation bestMeshV6 = null;
                    int bestMeshV6Rank = 99;
                    string bestMeshV6Provider = null;

                    foreach (var entry in properties.UnicastAddresses)
                    {
                        IPAddress ip = entry.Address;
                        if (ip.AddressFamily == AddressFamily.InterNetwork)
                        {
                            bool hotspot = IsHotspotAddress(network.Name, ip);
                            if (!hotspot && excluded)
                                continue;
                            if (IsLinkLocalOrFakeV4(ip))
                                continue;
                            int meshRank = 99;
                            string meshProvider = null;
                            bool isMesh = !hotspot && DetectMeshProvider(network.Name, network.Description, ip, isWifi || isEthernet, out meshRank, out meshProvider);
                            if (isMesh)
                            {
                                if ((IsPrivateV4(ip) || IsCgnatV4(ip)) && seenMesh.Add(ip))
                                {
                                    meshChoices.Add(new AddressChoice(ip, network.Name, meshRank,
                                        "  （" + meshProvider + "）", false, true, meshProvider));
                                }
                                continue;
                            }
                            if (!hotspot && network.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
                                continue;
                            bool usable = hotspot || IsPrivateV4(ip) || IsCgnatV4(ip) ||
                                (hasV4Gateway && (isWifi || isEthernet) && !IPAddress.IsLoopback(ip));
                            if (usable && seenLan.Add(ip))
                            {
                                int rank = hotspot ? 0 : hasV4Gateway ? 1 : 4;
                                string tag = hotspot ? Ui("  （热点 · 推荐）", "  (hotspot)") :
                                    isWifi ? "  （Wi-Fi）" :
                                    isEthernet ? Ui("  （有线）", "  (Ethernet)") : "";
                                lanChoices.Add(new AddressChoice(ip, network.Name, rank, tag, hotspot, false));
                            }
                        }
                        else if (ip.AddressFamily == AddressFamily.InterNetworkV6 && !excluded && IsUsableLanV6(entry))
                        {
                            int meshRank;
                            string meshProvider;
                            bool isMesh = DetectMeshProvider(network.Name, network.Description, ip, isWifi || isEthernet, out meshRank, out meshProvider);
                            if (isMesh)
                            {
                                if (bestMeshV6 == null ||
                                    (bestMeshV6.SuffixOrigin == SuffixOrigin.Random && entry.SuffixOrigin != SuffixOrigin.Random))
                                {
                                    bestMeshV6 = entry;
                                    bestMeshV6Rank = meshRank;
                                    bestMeshV6Provider = meshProvider;
                                }
                            }
                            else if (network.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                            {
                                if (bestLanV6 == null ||
                                    (bestLanV6.SuffixOrigin == SuffixOrigin.Random && entry.SuffixOrigin != SuffixOrigin.Random))
                                    bestLanV6 = entry;
                            }
                        }
                    }

                    if (bestMeshV6 != null && seenMesh.Add(bestMeshV6.Address))
                    {
                        meshChoices.Add(new AddressChoice(bestMeshV6.Address, network.Name, 10 + bestMeshV6Rank,
                            "  （" + bestMeshV6Provider + " IPv6）", false, true, bestMeshV6Provider));
                    }
                    if (bestLanV6 != null && (hasV6Gateway || isWifi || isEthernet) && seenLan.Add(bestLanV6.Address))
                    {
                        lanChoices.Add(new AddressChoice(bestLanV6.Address, network.Name, 2,
                            Ui("  （IPv6 · 校园网备选）", "  (IPv6)"), false, false));
                    }
                }
            }
            catch (NetworkInformationException)
            {
                // The localhost entry remains usable if adapters are changing.
            }
            PopulateAddressList(previousIP);
            if (!remoteMode.Checked)
            {
                if (meshMode.Checked)
                    UpdateMeshStatus();
                UpdateLanTip();
            }
            UpdateButtons();
        }

        private void PopulateAddressList(IPAddress preferredIP)
        {
            updatingAddresses = true;
            try
            {
                addresses.Items.Clear();
                if (meshMode.Checked)
                {
                    if (MeshLoginConfigured() && easyTierProcess == null && !meshChoices.Any(DedicatedAddress))
                        addresses.Items.Add(new AddressChoice(null, Ui("启动内置 EasyTier（支持 Windows 登录）", "Start built-in EasyTier (Windows sign-in)"), 0, "", false, true));
                    foreach (var choice in meshChoices
                        .OrderByDescending(DedicatedAddress)
                        .ThenBy(item => item.Rank)
                        .ThenBy(item => item.Name))
                        addresses.Items.Add(choice);
                    if (addresses.Items.Count == 0)
                        addresses.Items.Add(new AddressChoice(null, Ui("未检测到组网网卡（请先启动 EasyTier / Tailscale 后点刷新）", "No VPN adapter. Start EasyTier or Tailscale and refresh."), 99, "", false, true));
                }
                else
                {
                    foreach (var choice in lanChoices
                        .OrderBy(item => item.Rank)
                        .ThenBy(item => item.Name))
                        addresses.Items.Add(choice);
                    addresses.Items.Add(new AddressChoice(IPAddress.Loopback, Ui("仅本机", "Local only"), 5, "", false, false));
                }
                addresses.SelectedIndex = 0;
                if (preferredIP != null)
                {
                    for (int i = 0; i < addresses.Items.Count; i++)
                    {
                        var item = (AddressChoice)addresses.Items[i];
                        if (item.IP != null && item.IP.Equals(preferredIP))
                        {
                            addresses.SelectedIndex = i;
                            break;
                        }
                    }
                }
            }
            finally
            {
                updatingAddresses = false;
            }
        }

        private void DrawAddress(object sender, DrawItemEventArgs e)
        {
            bool selected = (e.State & DrawItemState.Selected) != 0;
            using (var fill = new SolidBrush(selected ? Line : Field))
                e.Graphics.FillRectangle(fill, e.Bounds);
            if (e.Index < 0)
                return;
            TextRenderer.DrawText(e.Graphics, addresses.Items[e.Index].ToString(), e.Font, e.Bounds,
                addresses.Enabled ? Ink : Muted,
                TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            e.DrawFocusRectangle();
        }

        private static string FormatHostPort(IPAddress ip, int portNumber)
        {
            string portText = portNumber.ToString(CultureInfo.InvariantCulture);
            if (ip.AddressFamily == AddressFamily.InterNetworkV6)
                return "[" + ip + "]:" + portText;
            return ip + ":" + portText;
        }

        private static bool IsPrivateV4(IPAddress ip)
        {
            if (ip.AddressFamily != AddressFamily.InterNetwork)
                return false;
            byte[] b = ip.GetAddressBytes();
            return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) ||
                (b[0] == 192 && b[1] == 168);
        }

        private static bool IsCgnatV4(IPAddress ip)
        {
            if (ip.AddressFamily != AddressFamily.InterNetwork)
                return false;
            byte[] b = ip.GetAddressBytes();
            return b[0] == 100 && b[1] >= 64 && b[1] <= 127;
        }

        private static bool IsLinkLocalOrFakeV4(IPAddress ip)
        {
            if (ip.AddressFamily != AddressFamily.InterNetwork)
                return false;
            byte[] b = ip.GetAddressBytes();
            // 169.254.0.0/16 APIPA link-local; 198.18.0.0/15 Clash/proxy fake-IP; 0.0.0.0/8.
            return (b[0] == 169 && b[1] == 254) ||
                (b[0] == 198 && (b[1] == 18 || b[1] == 19)) ||
                b[0] == 0 || b[0] >= 224;
        }

        private static bool IsUsableLanV6(UnicastIPAddressInformation entry)
        {
            IPAddress ip = entry.Address;
            if (ip.AddressFamily != AddressFamily.InterNetworkV6)
                return false;
            if (entry.DuplicateAddressDetectionState != DuplicateAddressDetectionState.Preferred)
                return false;
            return IsAllowedLanV6(ip);
        }

        private static bool IsAllowedLanV6(IPAddress ip)
        {
            if (ip.AddressFamily != AddressFamily.InterNetworkV6)
                return false;
            if (IPAddress.IsLoopback(ip) || ip.IsIPv6LinkLocal || ip.IsIPv6Multicast ||
                ip.IsIPv6SiteLocal || ip.IsIPv6Teredo || ip.Equals(IPAddress.IPv6Any))
                return false;
            byte[] b = ip.GetAddressBytes();
            bool globalUnicast = (b[0] & 0xE0) == 0x20; // 2000::/3
            bool uniqueLocal = (b[0] & 0xFE) == 0xFC;   // fc00::/7
            return globalUnicast || uniqueLocal;
        }

        private static bool IsAllowedLanHttpIP(IPAddress ip)
        {
            if (ip == null)
                return false;
            if (IPAddress.IsLoopback(ip))
                return true;
            if (ip.AddressFamily == AddressFamily.InterNetwork)
                return !IsLinkLocalOrFakeV4(ip);
            if (ip.AddressFamily == AddressFamily.InterNetworkV6)
                return IsAllowedLanV6(ip);
            return false;
        }

        // Windows 移动热点走 Internet 连接共享，网段固定为 192.168.137.0/24，
        // 电脑侧地址是 192.168.137.1，适配器名通常是 "本地连接* N" 或
        // "Local Area Connection* N"。校园网、酒店和公司 Wi-Fi 常启用客户端
        // 隔离，同一网络内的手机连不上电脑，此时热点是唯一可用的局域网路径，
        // 所以把它排在列表最前并标注，避免每次手动切换。
        private static bool IsHotspotAddress(string name, IPAddress ip)
        {
            if (ip.AddressFamily != AddressFamily.InterNetwork)
                return false;
            byte[] b = ip.GetAddressBytes();
            if (b[0] == 192 && b[1] == 168 && b[2] == 137 && b[3] == 1)
                return true;
            if (String.IsNullOrEmpty(name))
                return false;
            return name.StartsWith("本地连接*", StringComparison.Ordinal) ||
                name.StartsWith("Local Area Connection*", StringComparison.OrdinalIgnoreCase);
        }

        private static readonly string[] ExcludedAdapterKeywords =
        {
            "vmware", "vmnet", "virtualbox", "vbox", "hyper-v", "vethernet", "wsl",
            "docker", "bluetooth", "蓝牙", "npcap", "clash", "mihomo", "sing-box",
            "flclash", "nekobox", "v2ray", "shadowrocket", "meta", "teredo", "isatap",
            "6to4", "km-test", "loopback",
        };

        private static bool IsExcludedAdapter(NetworkInterface network)
        {
            string combined = ((network.Name ?? "") + " " + (network.Description ?? "")).ToLowerInvariant();
            for (int i = 0; i < ExcludedAdapterKeywords.Length; i++)
            {
                if (combined.IndexOf(ExcludedAdapterKeywords[i], StringComparison.Ordinal) >= 0)
                    return true;
            }
            return false;
        }

        // 异地组网（Tailscale、EasyTier、ZeroTier、WireGuard 等）把不同网络中的设备
        // 放进同一个加密虚拟局域网，可在校园网隔离或完全不同网络下直接屏幕共享与控制。
        private static readonly string[] OtherMeshAdapterKeywords =
        {
            "wireguard", "wg0", "wg-", "openvpn", "softether", "tap-", "wintun", "vgate", "vpn",
        };

        private static bool IsTailscaleV6(IPAddress ip)
        {
            if (ip.AddressFamily != AddressFamily.InterNetworkV6)
                return false;
            byte[] b = ip.GetAddressBytes();
            return b[0] == 0xfd && b[1] == 0x7a && b[2] == 0x11 && b[3] == 0x5c && b[4] == 0xa1 && b[5] == 0xe0;
        }

        private static bool IsEasyTierDefaultV4(IPAddress ip)
        {
            if (ip.AddressFamily != AddressFamily.InterNetwork)
                return false;
            byte[] b = ip.GetAddressBytes();
            return b[0] == 10 && b[1] == 126 && b[2] == 126;
        }

        private static bool DetectMeshProvider(
            string name, string description, IPAddress ip, bool isPhysicalLan,
            out int providerRank, out string providerName)
        {
            string combined = ((name ?? "") + " " + (description ?? "")).ToLowerInvariant();
            if (combined.IndexOf("easytier", StringComparison.Ordinal) >= 0 ||
                combined.IndexOf("et0", StringComparison.Ordinal) >= 0 ||
                combined.IndexOf("et_", StringComparison.Ordinal) >= 0 ||
                (!isPhysicalLan && IsEasyTierDefaultV4(ip)))
            {
                providerRank = 0;
                providerName = "EasyTier";
                return true;
            }
            if (combined.IndexOf("tailscale", StringComparison.Ordinal) >= 0 ||
                IsTailscaleV6(ip) ||
                (!isPhysicalLan && IsCgnatV4(ip)))
            {
                providerRank = 1;
                providerName = "Tailscale";
                return true;
            }
            if (combined.IndexOf("zerotier", StringComparison.Ordinal) >= 0)
            {
                providerRank = 2;
                providerName = "ZeroTier";
                return true;
            }
            for (int i = 0; i < OtherMeshAdapterKeywords.Length; i++)
            {
                if (combined.IndexOf(OtherMeshAdapterKeywords[i], StringComparison.Ordinal) >= 0)
                {
                    providerRank = 3;
                    providerName = "组网";
                    return true;
                }
            }
            providerRank = 99;
            providerName = null;
            return false;
        }

        private void RefreshFirewallStatus()
        {
            string executable = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "remote-input-host.exe");
            firewallReady = HasPublicFirewallRule(executable);
        }

        private static bool HasPublicFirewallRule(string hostExecutable)
        {
            try
            {
                var info = new ProcessStartInfo("netsh", "advfirewall firewall show rule name=\"" + FirewallRuleName + "\" verbose")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                };
                using (var proc = Process.Start(info))
                {
                    if (proc == null)
                        return false;
                    string output = proc.StandardOutput.ReadToEnd();
                    if (!proc.WaitForExit(3000))
                    {
                        try { proc.Kill(); } catch { }
                        return false;
                    }
                    if (proc.ExitCode != 0 || String.IsNullOrEmpty(output))
                        return false;
                    bool matchesProgram = output.IndexOf("remote-input-host.exe", StringComparison.OrdinalIgnoreCase) >= 0;
                    bool hasPublic = output.IndexOf("Public", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        output.IndexOf("公用", StringComparison.Ordinal) >= 0 ||
                        output.IndexOf("Any", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        output.IndexOf("任何", StringComparison.Ordinal) >= 0;
                    bool isAllow = output.IndexOf("Allow", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        output.IndexOf("允许", StringComparison.Ordinal) >= 0;
                    return matchesProgram && hasPublic && isAllow;
                }
            }
            catch
            {
                return false;
            }
        }

        private static bool EnsureFirewallRule(string hostExecutable, bool elevateWithUac)
        {
            if (String.IsNullOrEmpty(hostExecutable) || !File.Exists(hostExecutable))
                return false;
            if (hostExecutable.IndexOfAny(new[] { '"', '&', '|', '>', '<', '^', '%', '!', '\r', '\n' }) >= 0)
                return false;
            try
            {
                string deleteCmd = "netsh advfirewall firewall delete rule name=\"" + FirewallRuleName + "\" >nul 2>&1";
                string addCmd = "netsh advfirewall firewall add rule name=\"" + FirewallRuleName +
                    "\" dir=in action=allow program=\"" + hostExecutable + "\" enable=yes profile=any";
                var info = new ProcessStartInfo("cmd.exe", "/c " + deleteCmd + " & " + addCmd)
                {
                    UseShellExecute = elevateWithUac,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden,
                };
                if (elevateWithUac)
                    info.Verb = "runas";
                using (var proc = Process.Start(info))
                {
                    if (proc == null)
                        return false;
                    if (!proc.WaitForExit(10000))
                        return false;
                    return proc.ExitCode == 0;
                }
            }
            catch (System.ComponentModel.Win32Exception)
            {
                return false;
            }
        }

        private bool ConfirmFirewallRule()
        {
            return MessageBox.Show(this,
                Ui("是否添加或替换“Remote Input Host”入站规则？这会允许所有网络配置（包括公用网络）访问本目录的主机程序。仅在可信网络使用。\r\n\r\n", "Add or replace the Remote Input Host inbound rule? This allows connections to this host program on all network profiles, including public networks. Use only on trusted networks.\r\n\r\n") +
                Ui("选择“否”会保留现有规则。之后可通过 Windows 高级防火墙删除此规则。", "Choose No to keep existing rules. You can remove the rule later in Windows Firewall."),
                Ui("星渡 · 防火墙设置", "AstraFerry · Firewall"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        private void ConfigureFirewallInteractive()
        {
            string executable = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "remote-input-host.exe");
            if (!File.Exists(executable))
            {
                ShowError(Ui("未找到 remote-input-host.exe，无法配置防火墙规则。", "Cannot find remote-input-host.exe. No firewall rule added."));
                return;
            }
            if (!ConfirmFirewallRule()) return;
            if (EnsureFirewallRule(executable, !administrator))
            {
                RefreshFirewallStatus();
                if (!firewallReady)
                    firewallReady = true;
                note.Text = Ui("已添加 Windows 防火墙放行规则（专用/公用网络）。请重新在手机上打开页面。", "Firewall rule added for private and public networks. Open the URL again.");
                UpdateLanTip();
                UpdateButtons();
            }
            else
            {
                note.Text = Ui("未能添加防火墙规则（可能已取消权限确认）。也可以在 Windows 防火墙中手动允许 remote-input-host.exe 访问公用和专用网络。", "Could not add a firewall rule. Check administrator approval and firewall settings.");
            }
        }

        private static readonly string[] ProxyTunKeywords =
        {
            "clash", "mihomo", "sing-box", "flclash", "nekobox", "v2ray", "shadowrocket", "meta",
        };

        private static bool IsProxyTunAdapter(NetworkInterface network, IPInterfaceProperties properties)
        {
            string combined = ((network.Name ?? "") + " " + (network.Description ?? "")).ToLowerInvariant();
            for (int i = 0; i < ProxyTunKeywords.Length; i++)
            {
                if (combined.IndexOf(ProxyTunKeywords[i], StringComparison.Ordinal) >= 0)
                    return true;
            }
            foreach (var entry in properties.UnicastAddresses)
            {
                if (entry.Address.AddressFamily == AddressFamily.InterNetwork)
                {
                    byte[] b = entry.Address.GetAddressBytes();
                    if (b[0] == 198 && (b[1] == 18 || b[1] == 19))
                        return true;
                }
            }
            return false;
        }

        private bool HasHotspotCandidate()
        {
            for (int i = 0; i < addresses.Items.Count; i++)
            {
                var item = addresses.Items[i] as AddressChoice;
                if (item != null && item.Hotspot)
                    return true;
            }
            return false;
        }

        private void OpenHotspotSettings()
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "ms-settings:network-mobilehotspot",
                    UseShellExecute = true,
                });
                note.Text = Ui("已打开 Windows 移动热点设置。开启热点并让手机连上后，点击地址栏旁的“刷新”即可切换。", "Turn on Windows Mobile Hotspot, join from your phone and click Refresh.");
            }
            catch (System.ComponentModel.Win32Exception)
            {
                note.Text = Ui("无法打开热点设置。请在 Windows 设置 -> 网络和 Internet -> 移动热点 中手动开启。", "Cannot open hotspot settings. Open Mobile Hotspot in Windows Settings.");
            }
        }

        private void OpenMeshGuide()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string[] candidates =
            {
                Path.Combine(baseDir, "docs", "mesh-vpn.md"),
                Path.GetFullPath(Path.Combine(baseDir, "..", "docs", "mesh-vpn.md")),
            };
            for (int i = 0; i < candidates.Length; i++)
            {
                if (File.Exists(candidates[i]))
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo
                        {
                            FileName = candidates[i],
                            UseShellExecute = true,
                        });
                        note.Text = Ui("已打开异地组网教程（docs\\mesh-vpn.md）。", "Opened docs\\mesh-vpn.md.");
                        return;
                    }
                    catch (System.ComponentModel.Win32Exception)
                    {
                        break;
                    }
                }
            }
            MessageBox.Show(this,
                Ui("异地组网快速上手（无需公网服务器）：\r\n\r\n", "Connect across networks without a public server\r\n\r\n") +
                Ui("推荐方案 A · EasyTier（国内直连 / 校园网友好）：\r\n", "EasyTier\r\n") +
                Ui("1. 电脑和手机分别安装 EasyTier（easytier.cn）\r\n", "1. Install EasyTier on both devices (easytier.cn).\r\n") +
                Ui("2. 两端输入相同的网络名称和密钥并启动\r\n", "2. Enter the same network name and secret on both devices and connect.\r\n") +
                Ui("3. 回到本启动器选「异地组网」点「刷新」，启动后手机打开地址即可\r\n\r\n", "3. Choose Mesh VPN, refresh and start the host. Open the address on your phone.\r\n\r\n") +
                Ui("推荐方案 B · Tailscale（省心稳定）：\r\n", "Tailscale\r\n") +
                Ui("1. 电脑和手机安装 Tailscale（tailscale.com）并登录同一账号\r\n", "1. Install Tailscale on both devices and sign in to the same account.\r\n") +
                Ui("2. 回到本启动器选「异地组网」点「刷新」即可自动识别 100.x.y.z 地址", "2. Choose Mesh VPN and refresh to find the 100.x.y.z address."),
                Ui("异地组网教程", "Mesh VPN guide"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }

        private sealed class AddressChoice
        {
            internal readonly IPAddress IP;
            internal readonly string Name;
            internal readonly int Rank;
            internal readonly string Tag;
            internal readonly bool Hotspot;
            internal readonly bool Virtual;
            internal readonly string Provider;

            internal AddressChoice(
                IPAddress ip, string name, int rank, string tag,
                bool hotspot, bool virtualNetwork, string provider = null)
            {
                IP = ip;
                Name = name;
                Rank = rank;
                Tag = tag ?? "";
                Hotspot = hotspot;
                Virtual = virtualNetwork;
                Provider = provider ?? "";
            }

            public override string ToString()
            {
                if (IP == null)
                    return Name;
                return Name + "  ·  " + IP + Tag;
            }
        }
    }
}
