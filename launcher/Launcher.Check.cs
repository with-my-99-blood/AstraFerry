using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Windows.Forms;

namespace RemoteInput
{
    internal sealed partial class Launcher
    {
        private readonly Label nextStep = Caption("");
        private enum Stage { Waiting, Connected, Paused }
        private Stage controlStage;

        private void UpdateNextStep()
        {
            nextStep.Text = stopping ? Ui("正在停止，请稍候。", "Stopping. Please wait.")
                : !IsHostRunning ? (meshMode.Checked
                    ? Ui("1  异地先让两端加入同一组网，再启动主机。已有组网可在高级设置刷新网卡。", "1  Join the same VPN on both devices. Refresh adapters in Advanced, then start the host.")
                    : remoteMode.Checked
                    ? Ui("1  在高级设置填写自建服务地址和登记密钥，然后启动主机。", "1  Enter your pairing URL and enrollment key in Advanced, then start the host.")
                    : Ui("1  手机和电脑连同一路由器，点「启动主机」。普通控屏无需安装系统服务。", "1  Use the same router and click Start host. Standard control needs no system service."))
                : controlStage == Stage.Paused
                ? Ui("3  输入暂停。请在电脑上处理 Windows 提示或切回普通窗口。", "3  Input paused. Handle Windows prompts locally or return to a standard window.")
                : controlStage == Stage.Connected
                ? Ui("3  已连接。结束时可在手机断开，或在这里停止主机。", "3  Connected. Disconnect on the phone or stop the host here.")
                : addPhone.Enabled
                ? Ui("2  点「添加手机」，用星渡扫码导入。浏览器请用「临时连接」。", "2  Choose Add phone and scan in AstraFerry. For browsers use Temporary connection.")
                : pairCode.TextLength > 0
                ? Ui("2  点「临时连接」，在浏览器打开地址并输入配对码。", "2  Open Temporary connection. Visit the URL in a browser and enter the code.")
                : Ui("2  等待主机准备配对。如长时间没有配对码，请点「连接自检」。", "2  Waiting for pairing. If no code appears, choose Check connection.");
        }

        // Only fixed codes and translated instructions may enter the copyable report.
        private string ConnectionReport()
        {
            string mode = meshMode.Checked ? "Mesh" : remoteMode.Checked ? "Relay" : "LAN";
            string report = "AstraFerry " + Application.ProductVersion + " / Windows / " + mode
                + (demo.Checked ? " / Simulation" : UseSystemServiceMode() ? " / Service" : administrator ? " / Admin" : " / Standard");
            Action<string,string,string> line = (code, zh, en) => report += "\r\n\r\n" + code + "  " + Ui(zh, en);
            if (stopping) return report + Ui("\r\n正在停止，请稍后复查。", "\r\nStopping. Check again shortly.");
            string root = AppDomain.CurrentDomain.BaseDirectory;
            if (!IsHostRunning)
            {
                if (!File.Exists(Path.Combine(root, "remote-input-host.exe")) || !File.Exists(Path.Combine(root, "remote-input-bridge.exe")))
                    line("H01", "主机或输入组件缺失，请将 ZIP 完整解压到新目录。", "Host or input bridge missing. Extract the entire ZIP into a new folder.");
                if (UseSystemServiceMode() && PayloadMismatch(root, ServiceRuntime()) != null)
                    line("H02", "系统服务组件不匹配或不可读。普通控屏请取消锁屏与 UAC 选项。", "Service files differ or cannot be read. Uncheck PIN and UAC for standard control.");
                string source;
                if (!UseSystemServiceMode() && !demo.Checked &&
                    (audio.Checked || CurrentVideoSettings().Encoder == "vp8" || !File.Exists(Path.Combine(root, "remote-input-capture.exe"))) &&
                    String.IsNullOrEmpty(FindFFmpegExecutable(customFFmpegPath, out source)))
                    line("H03", "当前配置需要 FFmpeg。打开高级设置 → 组件管理，选择或获取组件。", "These settings require FFmpeg. Select or download it in Advanced → Components.");
            }
            if (remoteMode.Checked)
            {
                string origin;
                if (!IsHostRunning && (!TryOrigin(relay.Text.Trim(), demo.Checked, out origin) || enrollment.Text.Trim().Length == 0))
                    line("N01", "检查 HTTPS 配对服务地址和登记密钥是否完整。", "Check the HTTPS pairing URL and enrollment key.");
            }
            else
            {
                var selected = addresses.SelectedItem as AddressChoice;
                var ip = selected == null ? null : selected.IP;
                try
                {
                    if (ip == null || IPAddress.IsLoopback(ip))
                    {
                        if (meshMode.Checked)
                            line("N02", "未选中组网地址。两端加入同一网络，在高级设置刷新；也可配置内置 EasyTier。", "No VPN address selected. Join the same VPN, refresh in Advanced or configure EasyTier.");
                        else
                            line("N03", "仅本机可用。连接路由器或开启电脑热点，在高级设置刷新并选择实际网卡。", "Local only. Connect to a router or enable a PC hotspot. Refresh and select the adapter in Advanced.");
                    }
                    else if (!NetworkInterface.GetAllNetworkInterfaces().Any(n => n.OperationalStatus == OperationalStatus.Up &&
                        n.GetIPProperties().UnicastAddresses.Any(a => ip.Equals(a.Address))))
                        line("N04", "所选地址已失效。刷新地址并重新扫码。", "Selected address is no longer active. Refresh and scan again.");
                    else
                        line("N00", "本机网卡有此地址。手机能否访问仍需从手机验证。", "Address present on this PC. Verify reachability from the phone.");
                    var listeners = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners();
                    int p = IsHostRunning ? runningPort : (int)port.Value;
                    if (!demo.Checked && p == 65535)
                        line("N08", "添加手机需要下一个端口。请改用小于 65535 的主端口。", "Add phone requires the next port. Choose a host port below 65535.");
                    if (!IsHostRunning && listeners.Any(ep => ep.Port == p || (!demo.Checked && ep.Port == p + 1)))
                        line("N05", "主端口或相邻手机端口已有监听，可能冲突。检查旧主机或换端口。", "A listener uses the host or adjacent phone port. Check for another host or change the port.");
                    if (IsHostRunning && !listeners.Any(ep => ep.Port == p))
                        line("N06", "尚未发现主端口监听。等启动完成后复查，仍无监听请重启主机。", "No host listener yet. Check again after startup, then restart if needed.");
                }
                catch (NetworkInformationException) { line("N09", "系统网络信息不可用，请手动检查网卡和端口。", "Cannot inspect adapters or ports. Verify them manually."); }
                if (!String.IsNullOrEmpty(activeProxyTun))
                    line("N07", "发现代理隧道。超时请检查目标网段路由。", "Proxy tunnel detected. If connections time out, check subnet routing.");
            }
            if (!IsHostRunning)
                line("P00", "主机未运行。处理上方提示后点「启动主机」。", "Host stopped. Review the checks above, then click Start host.");
            else if (controlStage == Stage.Paused)
                line("P03", "输入暂停。请在电脑处理 Windows 确认或切回普通窗口。", "Input paused. Handle Windows prompts locally or switch to a standard window.");
            else if (controlStage == Stage.Connected)
                line("P04", "控制已连接。若画面卡顿，请在电脑调低画质并重连。", "Control connected. For stutter, reduce quality on the PC and reconnect.");
            else if (addPhone.Enabled)
                line("P02", "可添加手机。打开新的邀请二维码，用星渡扫码并及时连接。超时请检查两端网络、访客隔离和防火墙。", "Ready to add a phone. Scan a fresh invitation and connect promptly. For timeouts check both networks, guest isolation and firewall rules.");
            else if (pairCode.TextLength != 0)
                line("P01", "临时连接可用。浏览器打开当前地址并输入配对码。添加手机不可用时请检查演练模式、网卡和相邻端口。", "Temporary access ready. Open the current URL and enter the code. For Add phone check simulation, adapter and adjacent port.");
            else
                line("P05", "暂未取得可用配对码。请稍后复查，或停止后重新启动主机。", "No current code. Check again shortly or restart the host.");
            return report;
        }

        private void ShowConnectionCheck()
        {
            using (var dialog = new Form { Text = Ui("连接自检 · 仅本机", "Connection check · local only"),
                StartPosition = FormStartPosition.CenterParent, Font = Font, BackColor = Background,
                ClientSize = new Size(540, 385), MinimumSize = new Size(360, 285), AutoScaleMode = AutoScaleMode.Font, Padding = new Padding(14) })
            {
                var result = TextField();
                result.Multiline = result.ReadOnly = true;
                result.ScrollBars = ScrollBars.Vertical;
                result.AccessibleName = dialog.Text;
                var again = ActionButton(Ui("重新检查", "Check again"), false);
                var copy = ActionButton(Ui("复制脱敏结果", "Copy safe report"), true);
                var close = ActionButton(Ui("关闭", "Close"), false);
                close.DialogResult = DialogResult.Cancel;
                dialog.CancelButton = close;
                var buttons = WrappingRow(again, copy, close);
                buttons.Dock = DockStyle.Bottom;
                dialog.Controls.Add(result);
                dialog.Controls.Add(buttons);
                Action run = delegate { result.Text = ConnectionReport(); result.Select(0, 0); copy.Text = Ui("复制脱敏结果", "Copy safe report"); };
                again.Click += delegate { run(); };
                copy.Click += delegate {
                    try { Clipboard.SetText(result.Text); copy.Text = Ui("已复制", "Copied"); }
                    catch (System.Runtime.InteropServices.ExternalException) { result.SelectAll(); result.Focus(); copy.Text = Ui("请手动复制", "Copy manually"); }
                };
                run();
                dialog.ShowDialog(this);
            }
        }
    }
}
