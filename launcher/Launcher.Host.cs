using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RemoteInput
{
    internal sealed partial class Launcher
    {
        private static bool MeshLoginConfigured()
        {
            return File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "RemoteInput", "MeshLogin", "configured"));
        }

        private static bool SystemServiceConfigured()
        {
            try {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "RemoteInput", "Service");
                return File.ReadAllText(Path.Combine(dir, "configured")).Trim() == "protected-v1" &&
                    File.Exists(Path.Combine(dir, "Runtime", "service.sha256"));
            } catch (IOException) { return false; }
              catch (UnauthorizedAccessException) { return false; }
        }

        // Compare the installed payload with this exact build, including rebuilds
        // carrying the same version string. This is a compatibility check only.
        internal static string PayloadMismatch(string portable, string runtime)
        {
            string[] names = { "remote-input-host.exe", "remote-input-bridge.exe",
                "remote-input-privacy.exe", "remote-input-capture.exe", "remote-input-service.exe", "ffmpeg.exe" };
            foreach (string name in names)
            {
                try {
                    using (var a = File.OpenRead(Path.Combine(portable, name)))
                    using (var b = File.OpenRead(Path.Combine(runtime, name)))
                    using (var sha = System.Security.Cryptography.SHA256.Create())
                        if (a.Length != b.Length || !System.Linq.Enumerable.SequenceEqual(sha.ComputeHash(a), sha.ComputeHash(b)))
                            return name;
                } catch (IOException) { return name; }
                  catch (UnauthorizedAccessException) { return name; }
            }
            return null;
        }

        private static string ServiceRuntime()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "RemoteInput", "Service", "Runtime");
        }

        private static string ServiceStatusText()
        {
            try
            {
                using (var service = new System.ServiceProcess.ServiceController(SystemServiceName))
                {
                    string exe = Path.Combine(ServiceRuntime(), "remote-input-service.exe");
                    string version = File.Exists(exe) ? FileVersionInfo.GetVersionInfo(exe).ProductVersion : null;
                    string suffix = String.IsNullOrEmpty(version) ? Ui(" · 旧版或未知版本", " · old or unknown version") : " · " + version;
                    switch (service.Status)
                    {
                        case System.ServiceProcess.ServiceControllerStatus.Running: return Ui("后台服务运行中", "Service running") + suffix;
                        case System.ServiceProcess.ServiceControllerStatus.Stopped: return Ui("后台服务已停止", "Service stopped") + suffix;
                        case System.ServiceProcess.ServiceControllerStatus.Paused: return Ui("后台服务已暂停", "Service paused");
                        default: return Ui("后台服务状态切换中", "Service changing state");
                    }
                }
            }
            catch (InvalidOperationException) { return Ui("无法确认后台服务状态", "Cannot determine service status"); }
            catch (System.ComponentModel.Win32Exception) { return Ui("无法确认后台服务状态", "Cannot determine service status"); }
        }

        private static bool HasServiceInstallation()
        {
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "RemoteInput", "Service");
            return File.Exists(Path.Combine(root, "configured")) || Directory.Exists(Path.Combine(root, "Runtime"));
        }

        private bool UseSystemServiceMode()
        {
            return systemDesktopMode.Checked && SystemServiceConfigured() && !demo.Checked;
        }

        private void UpdatePermissionLabel()
        {
            if (serviceHost != null || (UseSystemServiceMode() && administrator))
            {
                permissions.Text = Ui("系统服务模式 · 支持锁屏输 PIN / UAC", "Service · lock screen PIN and UAC");
                permissions.ForeColor = Green;
            }
            else if (UseSystemServiceMode())
            {
                permissions.Text = Ui("系统服务模式（启动时需管理员确认）", "Service · admin approval required");
                permissions.ForeColor = Amber;
            }
            else if (administrator)
            {
                permissions.Text = Ui("管理员模式", "Administrator");
                permissions.ForeColor = Amber;
            }
            else
            {
                permissions.Text = Ui("普通模式 · 桌面控制", "Standard desktop");
                permissions.ForeColor = Muted;
            }
        }

        private static bool IsAdministrator()
        {
            using (var identity = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }

        private static bool HasHostInThisSession()
        {
            using (var current = Process.GetCurrentProcess())
            {
                int sessionId = current.SessionId;
                bool found = false;
                foreach (var candidate in Process.GetProcessesByName("remote-input-host"))
                {
                    using (candidate)
                    {
                        try
                        {
                            if (candidate.SessionId == sessionId)
                                found = true;
                        }
                        catch (InvalidOperationException)
                        {
                            // The candidate can exit during enumeration.
                        }
                    }
                }
                return found;
            }
        }

        private string RestoreArguments(bool autoStartEasyTier, bool autoStartHost = false)
        {
            var address = addresses.SelectedItem as AddressChoice;
            string origin;
            if (!TryOrigin(relay.Text.Trim(), demo.Checked, out origin))
                origin = "";
            // A fixed, validated payload avoids quoting user text in the
            // elevation command. Never add the enrollment key.
            var video = CurrentVideoSettings();
            string modeValue = remoteMode.Checked ? "1" : meshMode.Checked ? "2" : "0";
            string payload = String.Join("\n", new[]
            {
                "6", modeValue,
                (address == null || address.IP == null) ? "" : address.IP.ToString(),
                port.Value.ToString(CultureInfo.InvariantCulture), origin,
                demo.Checked ? "1" : "0", audio.Checked ? "1" : "0",
                privacy.Checked ? "1" : "0", speakerMute.Checked ? "1" : "0",
                video.Width.ToString(CultureInfo.InvariantCulture),
                video.Fps.ToString(CultureInfo.InvariantCulture),
                video.BitrateKbps.ToString(CultureInfo.InvariantCulture),
                video.Encoder,
                autoStartEasyTier ? (quickMesh ? "2" : "1") : "0",
                virtualScreen.Checked ? "1" : "0",
                systemDesktopMode.Checked ? "1" : "0",
                autoStartHost ? "1" : "0",
            });
            return RestorePrefix + Convert.ToBase64String(Encoding.UTF8.GetBytes(payload));
        }

        private bool RestoreSettings(string[] args)
        {
            if (args.Length != 1 || !args[0].StartsWith(RestorePrefix, StringComparison.Ordinal))
                return false;
            string encoded = args[0].Substring(RestorePrefix.Length);
            if (encoded.Length > 2048 || !Regex.IsMatch(encoded, @"\A[A-Za-z0-9+/=]+\z"))
                return false;
            string[] values;
            try
            {
                values = new UTF8Encoding(false, true).GetString(Convert.FromBase64String(encoded)).Split('\n');
            }
            catch (FormatException) { return false; }
            catch (DecoderFallbackException) { return false; }
            bool version1 = values.Length == 9 && values[0] == "1";
            bool version2 = values.Length == 11 && values[0] == "2";
            bool version6 = values.Length == 17 && values[0] == "6";
            bool version5 = values.Length == 15 && values[0] == "5";
            bool version4 = version5 || (values.Length == 13 && values[0] == "4");
            bool version3 = version4 || (values.Length == 12 && values[0] == "3");
            if ((!version1 && !version2 && !version3 && !version6) || (values[1] != "0" && values[1] != "1" && values[1] != "2"))
                return false;
            for (int i = 5; i < 9; i++)
                if (values[i] != "0" && values[i] != "1")
                    return false;

            int autoEasyIdx = version6 ? 13 : 11;
            int virtualIdx = version6 ? 14 : 12;
            int sysDesktopIdx = version6 ? 15 : 13;
            int autoHostIdx = version6 ? 16 : 14;
            bool hasVirtual = version4 || version6;
            bool hasServiceFlags = version5 || version6;
            bool hasAutoEasy = version3 || version6;
            if (hasVirtual && values[virtualIdx] != "0" && values[virtualIdx] != "1") return false;
            if (hasServiceFlags && ((values[sysDesktopIdx] != "0" && values[sysDesktopIdx] != "1") || (values[autoHostIdx] != "0" && values[autoHostIdx] != "1")))
                return false;
            if (hasAutoEasy && values[autoEasyIdx] != "0" && values[autoEasyIdx] != "1" && !(hasVirtual && values[autoEasyIdx] == "2"))
                return false;

            int restoredWidth = 0, restoredFps = 0, restoredBitrate = 0;
            string restoredEncoder = null;
            string legacyProfile = null;
            if (version6)
            {
                if (!Int32.TryParse(values[9], NumberStyles.None, CultureInfo.InvariantCulture, out restoredWidth) ||
                    !Int32.TryParse(values[10], NumberStyles.None, CultureInfo.InvariantCulture, out restoredFps) ||
                    !Int32.TryParse(values[11], NumberStyles.None, CultureInfo.InvariantCulture, out restoredBitrate))
                    return false;
                restoredEncoder = values[12];
            }
            else if (version2 || version3)
            {
                legacyProfile = values[9];
                restoredEncoder = values[10];
            }

            IPAddress ip = null;
            if (values[2].Length != 0 && (!IPAddress.TryParse(values[2], out ip) || !IsAllowedLanHttpIP(ip)))
                return false;
            int restoredPort;
            if (!Int32.TryParse(values[3], NumberStyles.None, CultureInfo.InvariantCulture, out restoredPort) ||
                restoredPort < 1 || restoredPort > 65535)
                return false;
            string origin = "";
            if (values[4].Length != 0 && !TryOrigin(values[4], values[5] == "1", out origin))
                return false;

            if (version6)
            {
                if (!ApplyVideoSettings(restoredWidth, restoredFps, restoredBitrate, restoredEncoder))
                    return false;
            }
            else if (legacyProfile != null)
            {
                if (!ApplyLegacyVideoPreset(legacyProfile, restoredEncoder))
                    return false;
            }

            port.Value = restoredPort;
            relay.Text = origin;
            demo.Checked = values[5] == "1";
            audio.Checked = values[6] == "1";
            privacy.Checked = values[7] == "1";
            speakerMute.Checked = values[8] == "1";
            remoteMode.Checked = values[1] == "1";
            meshMode.Checked = values[1] == "2";
            lanMode.Checked = values[1] == "0";
            quickMesh = hasVirtual && values[autoEasyIdx] == "2";
            virtualScreen.Checked = hasVirtual && values[virtualIdx] == "1";
            if (hasServiceFlags)
            {
                systemDesktopMode.Checked = values[sysDesktopIdx] == "1" && SystemServiceConfigured();
                autoStartHostPending = values[autoHostIdx] == "1";
            }
            autoStartEasyTierPending = hasAutoEasy && values[autoEasyIdx] != "0";
            PopulateAddressList(ip);
            return true;
        }

        private void RestartElevated(bool autoStartEasyTier, bool autoStartHost = false)
        {
            if (administrator || IsHostRunning || stopping)
                return;
            SaveMeshConfig();
            SaveLauncherPrefs();
            try
            {
                if (HasHostInThisSession())
                {
                    note.Text = Ui("请先停止这台电脑上正在运行的星渡主机，再以管理员身份重开。", "Stop the running AstraFerry host before restarting as administrator.");
                    return;
                }
            }
            catch (System.ComponentModel.Win32Exception)
            {
                note.Text = Ui("无法确认旧主机已停止。请检查后再重开。", "Cannot confirm the old host stopped. Check it before restarting.");
                return;
            }

            try
            {
                // Request consent from Windows in response to the local
                // launcher button. Only connection preferences cross this
                // boundary; credentials, pair codes and sessions never do.
                using (var child = Process.Start(new ProcessStartInfo
                {
                    FileName = Application.ExecutablePath,
                    WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory,
                    UseShellExecute = true,
                    Verb = "runas",
                    Arguments = RestoreArguments(autoStartEasyTier, autoStartHost),
                }))
                {
                    if (child == null)
                    {
                        note.Text = Ui("未能重开启动器。", "Could not restart the launcher.");
                        return;
                    }
                }
                Close();
            }
            catch (System.ComponentModel.Win32Exception error)
            {
                const int Cancelled = 1223;
                note.Text = error.NativeErrorCode == Cancelled ? Ui("已取消管理员模式。", "Administrator request cancelled.")
                    : Ui("未能以管理员身份重开启动器。请检查 Windows 权限设置。", "Could not restart as administrator. Check Windows permissions.");
            }
        }

        private static int RunSystemSetup(string mode)
        {
            string exe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "remote-input-setup.exe");
            if (!File.Exists(exe)) return -2;
            var info = new ProcessStartInfo(exe, mode) { UseShellExecute = !IsAdministrator() };
            if (info.UseShellExecute) info.Verb = "runas";
            using (var proc = Process.Start(info))
            {
                if (proc == null || !proc.WaitForExit(120000)) return -1;
                return proc.ExitCode;
            }
        }

        private async void ManageSystemFeatures()
        {
            if (IsHostRunning || easyTierProcess != null || loginBindingPending) {
                MessageBox.Show(this, Ui("请先停止主机和内置 EasyTier。", "Stop the host and built-in EasyTier first."));
                return;
            }
            bool configured = MeshLoginConfigured();
            bool serviceInstalled = HasServiceInstallation();
            string loginText = configured ? Ui("关闭专用 Windows 登录", "Disable Windows sign-in") : Ui("启用专用 Windows 登录", "Enable Windows sign-in");
            string serviceText = serviceInstalled ? Ui("卸载锁屏输 PIN 服务", "Remove PIN service") : Ui("安装锁屏输 PIN 服务", "Install PIN service");
            string operation = null;
            using (var dialog = new Form
            {
                Text = serviceInstalled ? Ui("显示与登录 · ", "Display and sign-in · ") + ServiceStatusText() : Ui("显示与登录", "Display and sign-in"),
                Font = Font,
                BackColor = Background,
                ForeColor = Ink,
                AutoScaleMode = AutoScaleMode.Dpi,
                ClientSize = new Size(520, 480),
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false,
                MinimizeBox = false,
                StartPosition = FormStartPosition.CenterParent,
            })
            {
                var content = StackPanel(Background, new Padding(18, 16, 18, 16));
                content.Dock = DockStyle.Fill;
                content.AutoScroll = true;
                dialog.Controls.Add(content);

                var infoCard = StackPanel(Panel, new Padding(12, 10, 12, 10));
                AddRow(infoCard, SectionTitle(Ui("系统能力说明", "Optional system features")), 6);
                var text = new Label
                {
                    AutoSize = true,
                    MaximumSize = new Size(456, 0),
                    ForeColor = Muted,
                    Text = Ui("系统服务（可选）：以 LocalSystem 运行。启用后，已授权设备能查看锁屏和 UAC 并输入 PIN。可在这里卸载。\r\n\r\n", "Service: Runs as LocalSystem. Authorized devices can see UAC and the lock screen and enter a PIN. Uninstall here.\r\n\r\n") +
                           Ui("虚拟屏（可选）：用于彻底断开实体显示器信号。安装驱动可能使画面短暂闪烁。\r\n\r\n", "Virtual display: Disables physical outputs. Installing the driver may make the screen flicker.\r\n\r\n") +
                           Ui("专用登录（可选）：启用远程桌面并修改防火墙，仅向内置组网开放 TCP 3389，阻断其他来源。可在这里关闭。撤销配对不会撤销 Windows 账户。", "Windows sign-in: Enables Remote Desktop and limits TCP 3389 to the built-in VPN using firewall rules. Disable it here. Revoking pairing does not disable a Windows account.")
                };
                AddRow(infoCard, text, 0);
                AddRow(content, infoCard, 12);

                var serviceBtn = ActionButton(serviceText, !serviceInstalled);
                serviceBtn.Dock = DockStyle.Top;
                serviceBtn.MinimumSize = new Size(0, 42);
                if (serviceInstalled)
                {
                    serviceBtn.ForeColor = Red;
                }
                serviceBtn.Click += delegate { operation = serviceInstalled ? "undo-service" : "service"; dialog.DialogResult = DialogResult.OK; dialog.Close(); };
                AddRow(content, serviceBtn, 8);

                var extraRow = Grid(2, Background);
                extraRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 44));
                extraRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 56));
                var display = ActionButton(Ui("安装虚拟屏（可选）", "Install virtual display"), false);
                display.Dock = DockStyle.Fill;
                display.MinimumSize = new Size(0, 40);
                display.Margin = new Padding(0, 0, 6, 0);
                var login = ActionButton(loginText, false);
                login.Dock = DockStyle.Fill;
                login.MinimumSize = new Size(0, 40);
                login.Margin = new Padding(6, 0, 0, 0);
                extraRow.Controls.Add(display, 0, 0);
                extraRow.Controls.Add(login, 1, 0);
                AddRow(content, extraRow, 12);

                var statusCard = StackPanel(Panel, new Padding(12, 10, 12, 10));
                AddRow(statusCard, SectionTitle(Ui("状态与工具", "Status and tools")), 6);
                var status = new Label
                {
                    AutoSize = true,
                    MaximumSize = new Size(456, 0),
                    MinimumSize = new Size(0, 44),
                    ForeColor = Ink,
                    Text = Ui("安装后将自动检查驱动及显示配置。已安装时可直接点「重新检测」。", "Checks run after installation. For an installed driver, choose Check again.")
                };
                var progress = new ProgressBar
                {
                    Dock = DockStyle.Top,
                    Height = 6,
                    Style = ProgressBarStyle.Marquee,
                    Visible = false
                };
                var toolRow = Grid(3, Panel);
                toolRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 32));
                toolRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 32));
                toolRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36));
                var check = ActionButton(Ui("重新检测", "Check again"), false);
                check.Dock = DockStyle.Fill;
                check.Margin = new Padding(0, 0, 6, 0);
                var settings = ActionButton(Ui("显示设置", "Display settings"), false);
                settings.Dock = DockStyle.Fill;
                settings.Margin = new Padding(3, 0, 3, 0);
                var logs = ActionButton(Ui("查看安装日志", "View setup log"), false);
                logs.Dock = DockStyle.Fill;
                logs.Margin = new Padding(6, 0, 0, 0);
                toolRow.Controls.Add(check, 0, 0);
                toolRow.Controls.Add(settings, 1, 0);
                toolRow.Controls.Add(logs, 2, 0);
                AddRow(statusCard, status, 6);
                AddRow(statusCard, progress, 8);
                AddRow(statusCard, toolRow, 0);
                AddRow(content, statusCard, 0);

                var allButtons = new Button[] { serviceBtn, display, login, check, settings, logs };
                bool busy = false;
                dialog.FormClosing += delegate(object sender, FormClosingEventArgs e) {
                    if (busy && e.CloseReason == CloseReason.UserClosing) e.Cancel = true;
                };
                settings.Click += delegate {
                    try { Process.Start(new ProcessStartInfo("ms-settings:display") { UseShellExecute = true }); }
                    catch (Exception ex) { status.Text = ex.Message; }
                };
                logs.Click += delegate {
                    string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "RemoteInput");
                    string file = Path.Combine(dir, @"Display-26.12.3\install.log");
                    string setupLog = Path.Combine(dir, @"Setup\install.log");
                    if (!File.Exists(file)) file = setupLog;
                    if (!File.Exists(file)) { status.Text = Ui("尚未生成安装日志。请检查管理员授权及安装程序是否完整。", "No log yet. Check administrator approval."); return; }
                    try { Process.Start(Path.Combine(Environment.SystemDirectory, "notepad.exe"), "\"" + file + "\""); }
                    catch (Exception ex) { status.Text = ex.Message; }
                };
                Func<bool, Task> inspect = async install => {
                    if (busy) return;
                    busy = true;
                    progress.Visible = true;
                    foreach (Button b in allButtons) b.Enabled = false;
                    try {
                        if (install) {
                            status.Text = Ui("正在检查或安装虚拟屏驱动，请确认管理员授权。屏幕可能短暂闪烁。", "Checking or installing the virtual display driver…");
                            int rc = await Task.Run(() => RunSystemSetup("display"));
                            if (dialog.IsDisposed) return;
                            if (rc != 0) { status.Text = DisplayInstallMessage(rc); return; }
                        }
                        status.Text = Ui("正在验证显示配置，不会切换屏幕…", "Checking your display settings without switching displays…");
                        string reason = "";
                        bool ready = await Task.Run(() => ValidateVirtualScreen(out reason));
                        if (dialog.IsDisposed) return;
                        status.Text = ready ? Ui("虚拟屏已就绪。主屏 → 隐私屏：", "Ready. Main → private display: ") + reason + Ui("。关闭隐私屏后将尝试恢复原配置。", ". Exiting privacy mode attempts to restore the prior settings.") :
                            (install ? Ui("驱动已检测到。 ", "Driver detected. ") : "") + reason;
                    } catch (System.ComponentModel.Win32Exception ex) {
                        if (!dialog.IsDisposed) status.Text = ex.NativeErrorCode == 1223 ? Ui("已取消管理员授权，未执行安装。", "Administrator approval cancelled. No installation performed.") : ex.Message;
                    } catch (Exception ex) { if (!dialog.IsDisposed) status.Text = ex.Message; }
                    finally {
                        busy = false;
                        if (!dialog.IsDisposed) {
                            progress.Visible = false;
                            foreach (Button b in allButtons) b.Enabled = true;
                            note.Text = status.Text;
                        }
                    }
                };
                display.Click += async delegate { await inspect(true); };
                check.Click += async delegate { await inspect(false); };
                login.Click += delegate { operation = configured ? "undo-login" : "login"; dialog.DialogResult = DialogResult.OK; dialog.Close(); };
                content.PerformLayout();
                dialog.ClientSize = new Size(520, Math.Min(Screen.FromControl(this).WorkingArea.Height - 72,
                    Math.Max(420, content.PreferredSize.Height + 16)));
                if (dialog.ShowDialog(this) != DialogResult.OK || operation == null) return;
                try {
                    loginBindingPending = true;
                    UpdateButtons();
                    int result = await Task.Run(() => RunSystemSetup(operation));
                    if (IsDisposed) return;
                    if (result == 0 && operation == "login") meshMode.Checked = true;
                    if (operation == "service" || operation == "undo-service")
                    {
                        bool serviceReady = SystemServiceConfigured();
                        systemDesktopMode.Visible = serviceReady;
                        systemDesktopMode.Checked = false;
                        FitClientHeight();
                    }
                    RefreshAddresses();
                    UpdatePermissionLabel();
                    if (result == 0 && operation == "service")
                        note.Text = Ui("安装完成，", "Installed. ") + ServiceStatusText() + Ui("。主机未勾选服务模式。", ". Service mode is unchecked.");
                    else if (result == 0 && operation == "undo-service")
                        note.Text = Ui("已卸载锁屏输 PIN 服务。", "PIN service removed.");
                    else if (result == -2)
                        note.Text = Ui("未找到 remote-input-setup.exe，请确认程序来自完整的 Windows 发行包。", "Setup is missing. Extract the complete Windows ZIP.");
                    else
                        note.Text = result == 0 ? Ui("系统配置完成。请重新启动主机。", "Configuration complete. Restart the host.") :
                            result == 3010 ? Ui("Windows 要求重启以完成驱动安装。", "Restart Windows to finish installing the driver.") : Ui("配置未完成，请检查 Program Files 下 RemoteInput 的安装日志。", "Setup incomplete. Check the installation log under Program Files\\RemoteInput.");
                }
                catch (System.ComponentModel.Win32Exception error)
                {
                    if (!IsDisposed)
                        note.Text = error.NativeErrorCode == 1223 ? Ui("已取消管理员授权。", "Administrator approval cancelled.") : error.Message;
                }
                catch (Exception error) { if (!IsDisposed) ShowError(error.Message); }
                finally { loginBindingPending = false; if (!IsDisposed) { UpdatePermissionLabel(); UpdateButtons(); } }
            }
        }

        internal static string DisplayInstallMessage(int code)
        {
            switch (code) {
                case 3010: return Ui("Windows 要求重启。重启电脑后再检测虚拟屏。", "Restart Windows and check again.");
                case 22: return Ui("虚拟显示驱动已禁用。请在设备管理器的显示适配器中启用 Virtual Display Driver。", "Virtual display disabled. Enable it in Device Manager.");
                case 13: return Ui("驱动设备异常，请检查设备管理器及安装日志。", "Check driver status in Device Manager.");
                case 12: return Ui("检测到多个虚拟显示适配器，请在设备管理器中核对。", "Multiple virtual adapters detected. Keep only one active.");
                case -2: return Ui("缺少 remote-input-setup.exe，请完整解压 Windows 安装包。", "Missing remote-input-setup.exe. Extract the complete Windows ZIP.");
                case -1: return Ui("安装等待超时，后台可能仍在运行。请先查看安装日志，避免重复安装。", "Setup timed out. It may still be running.");
                case 5: return Ui("安装权限不足。请确认管理员授权并检查安装日志。", "Insufficient permissions. Verify administrator approval.");
                default: return Ui("虚拟屏安装未完成（退出码 ", "Virtual display setup failed (exit ") + code + Ui("），请点「查看安装日志」。", "). Choose View setup log.");
            }
        }

        private bool ValidateVirtualScreen(out string reason)
        {
            reason = Ui("虚拟屏未就绪。请在高级设置中安装虚拟屏，并在 Windows 显示设置中选择扩展显示。", "Install the virtual display under Advanced, then extend your desktop to it.");
            try {
                var check = new ProcessStartInfo(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"remote-input-privacy.exe"),"--check-virtual") {
                    CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true
                };
                using (var proc = Process.Start(check))
                {
                    if (proc != null && proc.WaitForExit(5000))
                    {
                        if(proc.ExitCode==0) {
                            reason = proc.StandardOutput.ReadToEnd().Trim();
                            return true;
                        }
                        if (proc.ExitCode == 15) {
                            reason = Ui("虚拟屏没有可用的兼容分辨率，请检查显示驱动及扩展模式。", "No compatible resolution. Check the driver and extended desktop settings.");
                            return false;
                        }
                        if (proc.ExitCode == 11) {
                            reason = Ui("未检测到可用的扩展虚拟屏。请在显示设置中将桌面扩展到虚拟屏后重新检测。", "Extend the desktop to the virtual display and check again.");
                            return false;
                        }
                        if (proc.ExitCode == 12) {
                            reason = Ui("存在多个活动虚拟屏，请仅保留一个虚拟屏并重新检测。", "Multiple virtual displays active. Keep one active and check again.");
                            return false;
                        }
                        if(proc.ExitCode==5) {
                            reason = Ui("Windows 拒绝切换显示器。请在高级设置中以管理员身份重开。", "Windows rejected the display change. Reopen as administrator.");
                            return false;
                        }
                        reason = Ui("当前显示配置未通过验证（", "Display check failed (") + proc.ExitCode + Ui("）。请检查主屏分辨率与虚拟屏支持的模式。", "). Check the primary resolution and supported virtual display modes.");
                    } else reason = Ui("虚拟屏检测超时，请稍后重新检测。", "Display check timed out. Try again later.");
                }
            } catch (Exception ex) { reason = Ui("无法运行虚拟屏检测组件：", "Cannot run the display check: ") + ex.Message; }
            return false;
        }

        private void StartHost()
        {
            if (IsHostRunning)
                return;
            SaveLauncherPrefs();

            string directory = AppDomain.CurrentDomain.BaseDirectory;
            string executable = Path.Combine(directory, "remote-input-host.exe");
            if (!File.Exists(executable) || !File.Exists(Path.Combine(directory, "remote-input-bridge.exe")))
            {
                ShowError(Ui("请把主机程序和输入组件与启动器放在同一个文件夹。", "Keep the host and input bridge alongside the launcher."));
                return;
            }
            if (UseSystemServiceMode())
            {
                string mismatch = PayloadMismatch(directory, ServiceRuntime());
                if (mismatch != null)
                {
                    MessageBox.Show(this, Ui("系统服务与当前目录组件不一致或无法读取：", "Stopped. The installed service files differ or cannot be read: ") + mismatch +
                        Ui("\r\n\r\n已停止本次启动。普通控屏请取消「支持锁屏输 PIN 与 UAC」。", "\r\n\r\nUncheck Lock screen PIN and UAC for standard mode.") +
                        Ui("\r\n如需服务模式，请停止组网，在「高级设置 → 显示与登录」卸载旧服务，再从当前目录重新安装。", "\r\nFor service mode, stop the VPN. Uninstall the old service under Advanced → Display and sign-in and reinstall from this folder."),
                        Ui("星渡 · 系统服务需更新", "AstraFerry · Service update required"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }
            string reason;
            if (privacy.Checked && virtualScreen.Checked && !demo.Checked && !ValidateVirtualScreen(out reason))
            {
                if (MessageBox.Show(this, reason + Ui("\r\n\r\n要关闭本次隐私屏并继续启动吗？电脑屏幕会保持可见。", "\r\n\r\nStart without privacy mode? The physical screen will stay visible."),
                    Ui("星渡 · 无法停用实体屏", "AstraFerry · Cannot disable physical display"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                privacy.Checked = false;
                virtualScreen.Checked = false;
            }

            bool useSystemService = UseSystemServiceMode();
            var video = CurrentVideoSettings();
            string ffmpegSource;
            string resolvedFFmpeg = FindFFmpegExecutable(customFFmpegPath, out ffmpegSource);
            bool hasNativeCapture = File.Exists(Path.Combine(directory, "remote-input-capture.exe"));
            bool needsFFmpeg = !demo.Checked && !useSystemService &&
                (audio.Checked || video.Encoder == "vp8" || !hasNativeCapture);
            if (needsFFmpeg && String.IsNullOrEmpty(resolvedFFmpeg))
            {
                ManageComponents("ffmpeg");
                resolvedFFmpeg = FindFFmpegExecutable(customFFmpegPath, out ffmpegSource);
                if (String.IsNullOrEmpty(resolvedFFmpeg))
                {
                    ShowError(Ui("未找到 ffmpeg.exe。请打开「高级设置 → 组件管理」一键下载校验版，或手动选择 ffmpeg.exe。", "FFmpeg missing. Use Advanced → Components to download a verified build or select ffmpeg.exe."));
                    return;
                }
            }
            var argList = new List<string> { "--stop-on-stdin" };
            video.AppendHostArguments(argList);
            string arguments = "--stop-on-stdin" + video.FormatHostArguments();
            string bundledFFmpeg = Path.GetFullPath(Path.Combine(directory, "ffmpeg.exe"));
            if (!useSystemService && !String.IsNullOrEmpty(resolvedFFmpeg) &&
                !String.Equals(resolvedFFmpeg, bundledFFmpeg, StringComparison.OrdinalIgnoreCase))
            {
                arguments += " --ffmpeg \"" + resolvedFFmpeg + "\"";
                argList.Add("--ffmpeg");
                argList.Add(resolvedFFmpeg);
            }
            bool remote = remoteMode.Checked;
            bool allInterfaces = false;
            int selectedPort = (int)port.Value;
            if (remote)
            {
                string origin;
                if (!TryOrigin(relay.Text.Trim(), demo.Checked, out origin))
                {
                    ShowError(Ui("请输入配对服务的 HTTPS 地址，例如 https://pair.example.com。", "Enter the HTTPS pairing service URL."));
                    relay.Focus();
                    return;
                }
                if (enrollment.Text.Trim().Length == 0)
                {
                    ShowError(Ui("请输入配对服务管理员提供的主机登记密钥。", "Enter the enrollment key provided by the pairing administrator."));
                    enrollment.Focus();
                    return;
                }
                arguments += " --relay " + origin;
                argList.Add("--relay");
                argList.Add(origin);
            }
            else
            {
                var address = addresses.SelectedItem as AddressChoice;
                if (address == null || address.IP == null)
                {
                    ShowError(meshMode.Checked
                        ? Ui("未检测到异地组网网卡。请先启动 EasyTier / Tailscale / ZeroTier 后点击「刷新」。", "No mesh adapter found. Start your VPN and refresh.")
                        : Ui("请选择用于连接的网络地址。", "Select a network address."));
                    return;
                }
                if (IPAddress.IsLoopback(address.IP))
                {
                    string listen = FormatHostPort(address.IP, selectedPort);
                    arguments += " --listen " + listen;
                    argList.Add("--listen");
                    argList.Add(listen);
                }
                else
                {
                    if (administrator && !firewallReady && ConfirmFirewallRule())
                    {
                        if (EnsureFirewallRule(executable, false))
                            firewallReady = true;
                    }
                    allInterfaces = true;
                    string listen = "[::]:" + selectedPort.ToString(CultureInfo.InvariantCulture);
                    string advertise = address.IP.ToString();
                    arguments += " --listen " + listen + " --advertise " + advertise;
                    argList.Add("--listen");
                    argList.Add(listen);
                    argList.Add("--advertise");
                    argList.Add(advertise);
                }
            }
            if (allInterfaces && !demo.Checked)
            {
                arguments += " --mobile";
                argList.Add("--mobile");
                if (meshMode.Checked && loginVerified && easyTierProcess != null)
                {
                    arguments += " --mesh-login";
                    argList.Add("--mesh-login");
                }
            }
            if (demo.Checked)
            {
                arguments += " --dry-run";
                argList.Add("--dry-run");
                if (!String.IsNullOrEmpty(resolvedFFmpeg) || hasNativeCapture)
                {
                    arguments += " --test-pattern";
                    argList.Add("--test-pattern");
                }
            }
            if (audio.Checked)
            {
                arguments += " --audio";
                argList.Add("--audio");
            }
            if (gamepad.Checked && !demo.Checked && !useSystemService)
            {
                arguments += " --gamepad";
                argList.Add("--gamepad");
            }
            if (speakerMute.Checked && !demo.Checked)
            {
                arguments += " --allow-speaker-mute";
                argList.Add("--allow-speaker-mute");
            }
            if (privacy.Checked && !demo.Checked)
            {
                if (!File.Exists(Path.Combine(directory, "remote-input-privacy.exe")))
                {
                    ShowError(Ui("请把隐私屏组件放到启动器同一文件夹。", "Keep the privacy helper alongside the launcher."));
                    return;
                }
                arguments += virtualScreen.Checked ? " --privacy --virtual-screen" : " --privacy";
                argList.Add("--privacy");
                if (virtualScreen.Checked)
                    argList.Add("--virtual-screen");
            }

            if (useSystemService)
            {
                if (!administrator)
                {
                    note.Text = remote
                        ? Ui("系统服务模式需要管理员权限，正在以管理员身份重开（重开后请重新填写主机登记密钥并启动）…", "The service requires administrator access. After restart, enter the enrollment key and start the host.")
                        : Ui("系统服务模式需要管理员权限，正在以管理员身份重开并自动启动…", "The service requires administrator access. Restarting and starting the host…");
                    RestartElevated(false, !remote);
                    return;
                }
                try
                {
                    Directory.CreateDirectory(Devices);
                }
                catch (Exception ex)
                {
                    ShowError(Ui("无法准备设备目录：", "Cannot prepare the device folder: ") + ex.Message);
                    return;
                }
                argList.Add("--system-desktop");
                argList.Add("--devices-dir");
                argList.Add(Devices);
                string enrollmentKey = remote ? enrollment.Text.Trim() : null;
                enrollment.Clear();
                StartServiceHost(argList, enrollmentKey, remote, allInterfaces, selectedPort);
                return;
            }

            // The arguments above contain only a validated origin, a private
            // IPv4 address, or literal flags. The enrollment key never enters
            // the command line or any output shown in this window.
            var options = new ProcessStartInfo(executable, arguments)
            {
                WorkingDirectory = directory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            options.EnvironmentVariables.Remove(EnrollmentVariable);
            options.EnvironmentVariables.Remove(GameVariable);
            if (remote)
                options.EnvironmentVariables[EnrollmentVariable] = enrollment.Text.Trim();

            var child = new Process { StartInfo = options };
            child.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e)
            {
                PostHostLine(child, e.Data, false);
            };
            child.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e)
            {
                PostHostLine(child, e.Data, true);
            };
            try
            {
                if (!child.Start())
                    throw new InvalidOperationException("Process did not start.");
            }
            catch (System.ComponentModel.Win32Exception)
            {
                child.Dispose();
                ShowError(Ui("无法启动主机。请确认程序来自完整的 Windows 发行包。", "Cannot start the host. Check the Windows package."));
                return;
            }
            catch (InvalidOperationException)
            {
                child.Dispose();
                ShowError(Ui("无法启动主机。请重新打开启动器后再试。", "Cannot start the host. Reopen the launcher."));
                return;
            }
            finally
            {
                options.EnvironmentVariables.Remove(EnrollmentVariable);
                options.EnvironmentVariables.Remove(GameVariable);
                enrollment.Clear();
            }

            host = child;
            controlStage = Stage.Waiting;
            runningAllInterfaces = allInterfaces;
            runningPort = selectedPort;
            lastHostError = null;
            pairCode.Clear();
            pageUrl.Clear();
            SetState(Ui("● 正在启动", "● Starting"), Amber);
            note.Text = remote ? Ui("正在向配对服务申请一次性配对码。", "Requesting a single-use code…") : Ui("正在启动局域网控制页面。", "Starting LAN controller…");
            UpdateButtons();
            child.BeginOutputReadLine();
            child.BeginErrorReadLine();
            WatchHost(child);
        }

        private async void StartServiceHost(List<string> argList, string enrollmentKey, bool remote, bool allInterfaces, int selectedPort)
        {
            var session = new ServiceHostSession();
            serviceHost = session;
            controlStage = Stage.Waiting;
            runningAllInterfaces = allInterfaces;
            runningPort = selectedPort;
            lastHostError = null;
            pairCode.Clear();
            pageUrl.Clear();
            SetState(Ui("● 正在启动", "● Starting"), Amber);
            note.Text = remote
                ? Ui("正在通过系统服务向配对服务申请一次性配对码。", "Requesting a single-use code via the service…")
                : Ui("正在通过系统服务启动主机（支持锁屏输 PIN / UAC）。", "Starting the host via the service with PIN and UAC support…");
            UpdatePermissionLabel();
            UpdateButtons();

            ServiceExitResult result = await Task.Run(() => session.Run(
                argList,
                enrollmentKey,
                delegate(string line, bool isError) { PostServiceHostLine(session, line, isError); }));

            session.Dispose();
            if (IsDisposed || serviceHost != session)
                return;

            serviceHost = null;
            mobilePin = null;
            stopping = false;
            runningAllInterfaces = false;
            pairCode.Clear();
            pageUrl.Clear();

            if (!String.IsNullOrEmpty(result.StartupError))
            {
                ShowError(result.StartupError);
            }
            else if (result.ExitCode == 0)
            {
                SetState(Ui("● 已停止", "● Stopped"), Muted);
                note.Text = Ui("主机已停止。", "Host stopped.");
            }
            else
            {
                ShowError(lastHostError ?? Ui("系统服务主机异常退出。请检查 Program Files\\RemoteInput\\Service\\service.log 后重试。", "Service host exited. Check Program Files\\RemoteInput\\Service\\service.log."));
            }
            UpdatePermissionLabel();
            UpdateButtons();
            UpdateQrCode();
            if (closeWhenStopped)
                Close();
        }

        private void PostServiceHostLine(ServiceHostSession session, string line, bool errorStream)
        {
            if (line == null || IsDisposed)
                return;
            try
            {
                BeginInvoke(new Action(delegate
                {
                    if (serviceHost == session && !stopping)
                        ReadHostLine(line, errorStream);
                }));
            }
            catch (InvalidOperationException)
            {
                // The window may close before an asynchronous read completes.
            }
        }

        private void PostHostLine(Process child, string line, bool errorStream)
        {
            if (line == null || IsDisposed)
                return;
            try
            {
                BeginInvoke(new Action(delegate
                {
                    if (host == child && !stopping)
                        ReadHostLine(line, errorStream);
                }));
            }
            catch (InvalidOperationException)
            {
                // The window may close before an asynchronous read completes.
            }
        }

        private void ReadHostLine(string line, bool errorStream)
        {
            if (errorStream)
            {
                // Do not display arbitrary logs. In particular, the dry-run
                // bridge can log sample text typed by the controller.
                lastHostError = KnownError(line) ?? lastHostError;
                if (lastHostError != null)
                    note.Text = lastHostError;
                return;
            }
            if (line == "控制已连接") { controlStage = Stage.Connected; UpdateNextStep(); SetState(Ui("● 控制中", "● Connected"), Green); return; }
            if (line == "控制已暂停") { controlStage = Stage.Paused; UpdateNextStep(); SetState(Ui("● 等待 Windows 确认", "● Waiting for Windows"), Amber); return; }
            if (line == "控制已结束") { controlStage = Stage.Waiting; UpdateNextStep(); SetState(Ui("● 等待连接", "● Waiting for a connection"), Green); return; }
            if (line == "手机服务不可用") { mobilePin = null; note.Text = Ui("手机服务不可用，请重新启动主机。", "Mobile service unavailable. Restart the host."); }
            else if (line.StartsWith("手机指纹 ", StringComparison.Ordinal) && Regex.IsMatch(line.Substring(5), @"^[a-zA-Z0-9_-]{43}$"))
                mobilePin = line.Substring(5);
            else if (line.StartsWith(PagePrefix, StringComparison.Ordinal))
            {
                string origin;
                if (TryOrigin(line.Substring(PagePrefix.Length).Trim(), !remoteMode.Checked || demo.Checked, out origin, !remoteMode.Checked))
                    pageUrl.Text = origin + "/";
            }
            else if (line.StartsWith(LanCodePrefix, StringComparison.Ordinal))
            {
                string code = line.Substring(LanCodePrefix.Length).Trim();
                if (Regex.IsMatch(code, @"\A[A-Za-z0-9_-]{32}\z"))
                    ShowPairCode(code, false);
            }
            else if (line.StartsWith(InvitePrefix, StringComparison.Ordinal))
            {
                string code = line.Substring(InvitePrefix.Length).Trim();
                if (Regex.IsMatch(code, @"\A[A-Z0-9]{4}-[A-Z0-9]{4}-[A-Z0-9]{4}\z"))
                    ShowPairCode(code, true);
            }
            else if (line == "配对码已使用")
            {
                pairCode.Clear();
                SetState(Ui("● 配对码已使用", "● Code used"), Green);
                note.Text = Ui("本次连接结束后，主机会生成新的配对码。", "A new pairing code will be generated when this session ends.");
            }
            UpdateButtons();
            UpdateQrCode();
        }

        private void ShowPairCode(string code, bool oneTime)
        {
            pairCode.Text = code;
            lastHostError = null;
            SetState(Ui("● 等待连接", "● Waiting for a connection"), Green);
            if (mobilePin == null && !oneTime && !demo.Checked && runningAllInterfaces) {
                note.Text = Ui("仅临时连接可用。请在高级设置中换一个端口，确保下一号端口可用。", "Temporary access only. Choose another port with the next port also free.");
                return;
            }
            if (mobilePin != null)
            {
                if (!firewallReady && !UseSystemServiceMode()) {
                    note.Text = Ui("首次连接点「添加手机」。若超时，请检查高级设置中的防火墙规则。手机服务端口 ", "Use Add phone to pair. Check the firewall if it times out. Mobile port: ") + (runningPort + 1) + "。";
                    return;
                }
                if (loginVerified && meshMode.Checked) {
                    note.Text = Ui("专用组网已就绪 · 安卓可选择「连接并控屏」或「Windows 登录与管理」。首次使用点「添加手机」。", "Private mesh ready. Choose Connect and control or Windows sign-in on Android. Pair with Add phone first.");
                    return;
                }
                note.Text = Ui("已配对的手机可直接连接。首次使用请点「添加手机」，浏览器请点「临时连接」。", "Use Add phone to pair or Temporary connection for browsers.");
                return;
            }
            if (oneTime)
            {
                note.Text = Ui("用手机打开页面，输入这次的一次性配对码。", "Open the URL on your phone and enter the single-use code.");
            }
            else if (meshMode.Checked)
            {
                note.Text = firewallReady
                    ? Ui("让已连入同一异地组网（EasyTier / Tailscale / ZeroTier）的手机打开页面并输入配对码。", "Join the same VPN on your phone and enter the pairing code at the host URL.")
                    : Ui("已启动异地组网主机。若手机连接超时，请确认双方已加入同一组网并检查防火墙规则。", "Mesh host running. Check VPN membership and firewall rules if the phone times out.");
            }
            else
            {
                var selected = addresses.SelectedItem as AddressChoice;
                if (selected != null && selected.IP != null && !IPAddress.IsLoopback(selected.IP) && !selected.Hotspot)
                {
                    note.Text = firewallReady
                        ? Ui("让手机打开页面并输入配对码。若校园网开启了 AP 客户端隔离导致 IPv4 超时，请优先切换下拉框中的 IPv6 地址（无需重启），或点「开启热点」后刷新。", "Open the URL and enter the pairing code. For isolated Wi-Fi try IPv6 or a PC hotspot, then refresh.")
                        : Ui("若手机在校园网/公用 Wi-Fi 下打不开页面，请先点「放行防火墙」；若仍超时，通常是校园网开启了 AP 客户端隔离，请优先试 IPv6 地址或点「开启热点」后刷新。", "Check firewall rules. For isolated Wi-Fi try IPv6 or a PC hotspot, then refresh.");
                }
                else
                {
                    note.Text = Ui("让手机和电脑连同一网络，打开页面后输入配对码。", "Join the same network, open the URL and enter the code.");
                }
            }
            if (demo.Checked)
                note.Text += Ui(" 当前是演练模式。", " Simulation mode.");
            else if (!administrator)
                note.Text += Ui(" 普通模式遇到管理员游戏时，键鼠会暂停。", " Input pauses in elevated games.");
        }

        private static string KnownError(string line)
        {
            if (line.IndexOf("mobile unavailable", StringComparison.OrdinalIgnoreCase) >= 0)
                return Ui("手机配对服务未启动。请检查端口的下一号端口是否被占用。", "Mobile pairing unavailable. Check the port just above the host port.");
            if (line.IndexOf("find FFmpeg", StringComparison.OrdinalIgnoreCase) >= 0)
                return Ui("未找到 FFmpeg。请打开「高级设置 → 组件管理」一键下载校验版，或将 ffmpeg.exe 放到启动器目录。", "FFmpeg missing. Open Advanced → Components.");
            if (line.IndexOf("start local listener", StringComparison.OrdinalIgnoreCase) >= 0)
                return Ui("无法监听所选地址。请刷新地址列表或换一个端口。", "Address unavailable. Refresh the list and check the port.");
            if (line.IndexOf("rejected the host key", StringComparison.OrdinalIgnoreCase) >= 0)
                return Ui("配对服务拒绝主机登记。请核对登记密钥。", "Enrollment rejected. Check the pairing address and enrollment key.");
            if (line.IndexOf("rendezvous register", StringComparison.OrdinalIgnoreCase) >= 0)
                return Ui("未能向配对服务登记。请检查地址和网络，主机会自动重试。", "Cannot register. Check the pairing service address and network.");
            if (line.IndexOf("capture stopped", StringComparison.OrdinalIgnoreCase) >= 0)
                return Ui("主机画面采集停止。请确认 Windows 桌面处于解锁状态。", "Capture stopped. Check the Windows desktop.");
            if (line.IndexOf("input release uncertain", StringComparison.OrdinalIgnoreCase) >= 0)
                return Ui("无法确认输入已释放。检查主机后重新启动。", "Could not confirm key release. Check the host before restarting.");
            if (line.IndexOf("requires running under LocalSystem", StringComparison.OrdinalIgnoreCase) >= 0)
                return Ui("安全桌面模式需要通过系统服务运行，请在「显示与登录」中重新安装锁屏输 PIN 服务。", "Secure desktop requires the system service.");
            if (line.IndexOf("host-dir.txt", StringComparison.OrdinalIgnoreCase) >= 0 ||
                line.IndexOf("Trusted host directory", StringComparison.OrdinalIgnoreCase) >= 0)
                return Ui("系统服务配置缺失或路径无效，请在「显示与登录」中重新安装锁屏输 PIN 服务。", "Service configuration missing or invalid. Reinstall the service.");
            if (line.IndexOf("No active console session", StringComparison.OrdinalIgnoreCase) >= 0)
                return Ui("未检测到活动控制台会话，请确认电脑已进入本地桌面或锁屏界面。", "No active console session. Check the local desktop or lock screen.");
            if (line.IndexOf("CreateProcessAsUserW", StringComparison.OrdinalIgnoreCase) >= 0)
                return Ui("系统服务无法启动主机进程，请检查 Program Files\\RemoteInput\\Service\\service.log。", "Cannot start service host. Check Program Files\\RemoteInput\\Service\\service.log.");
            return null;
        }

        private async void WatchHost(Process child)
        {
            int exitCode = await Task.Run(delegate
            {
                child.WaitForExit();
                return child.ExitCode;
            });
            child.Dispose();
            if (IsDisposed || host != child)
                return;
            host = null;
            mobilePin = null;
            stopping = false;
            runningAllInterfaces = false;
            pairCode.Clear();
            pageUrl.Clear();
            if (exitCode == 0)
            {
                SetState(Ui("● 已停止", "● Stopped"), Muted);
                note.Text = Ui("主机已停止。", "Host stopped.");
            }
            else
            {
                ShowError(lastHostError ?? Ui("主机异常退出。请检查地址、网络和主机组件后重试。", "Host exited unexpectedly. Check the address, network and video settings."));
            }
            UpdateButtons();
            UpdateQrCode();
            if (closeWhenStopped)
                Close();
        }

        private async void StopHost()
        {
            var svc = serviceHost;
            if (svc != null)
            {
                if (stopping)
                    return;
                stopping = true;
                runningAllInterfaces = false;
                pairCode.Clear();
                pageUrl.Clear();
                SetState(Ui("● 正在停止", "● Stopping"), Amber);
                note.Text = Ui("正在结束连接并释放键鼠。", "Disconnecting and releasing input…");
                UpdateButtons();
                await Task.Run(delegate { svc.RequestStop(); });
                await Task.Delay(TimeSpan.FromSeconds(10));
                if (!IsDisposed && serviceHost == svc)
                {
                    note.Text = Ui("系统服务响应超时，正在断开连接…", "Service timed out. Disconnecting…");
                    svc.ForceClose();
                }
                return;
            }

            var child = host;
            if (child == null || stopping)
                return;
            stopping = true;
            runningAllInterfaces = false;
            pairCode.Clear();
            pageUrl.Clear();
            SetState(Ui("● 正在停止", "● Stopping"), Amber);
            note.Text = Ui("正在结束连接并释放键鼠。", "Disconnecting and releasing input…");
            UpdateButtons();
            try
            {
                child.StandardInput.Close();
            }
            catch (IOException)
            {
                // An exiting child can close its end of the pipe first.
            }
            catch (InvalidOperationException)
            {
                // The watcher will handle a process that has already exited.
            }
            await Task.Delay(TimeSpan.FromSeconds(15));
            if (!IsDisposed && host == child)
                note.Text = Ui("主机还在结束会话，窗口会等它退出。", "Waiting for the host to finish closing.");
        }
    }
}
