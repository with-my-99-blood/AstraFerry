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
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RemoteInput
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new Launcher(args));
        }
    }

    internal sealed class Launcher : Form
    {
        private static readonly Color Background = Color.FromArgb(20, 22, 20);
        private static readonly Color Panel = Color.FromArgb(29, 32, 28);
        private static readonly Color Field = Color.FromArgb(39, 44, 37);
        private static readonly Color Line = Color.FromArgb(55, 59, 52);
        private static readonly Color Ink = Color.FromArgb(238, 237, 227);
        private static readonly Color Muted = Color.FromArgb(169, 171, 161);
        private static readonly Color Amber = Color.FromArgb(246, 185, 78);
        private static readonly Color Green = Color.FromArgb(168, 214, 150);
        private static readonly Color Red = Color.FromArgb(244, 154, 131);
        private const string EnrollmentVariable = "REMOTE_INPUT_ENROLLMENT_KEY";
        private const string GameVariable = "REMOTE_INPUT_GAME";
        private const string PagePrefix = "控制页面  ";
        private const string LanCodePrefix = "配对令牌  ";
        private const string InvitePrefix = "跨网配对码  ";
        private const string RestorePrefix = "--restore-settings=";
        private static readonly string[] VideoProfileIds = { "balanced", "quality", "data-saver", "compatible" };
        private static readonly string[] VideoEncoderIds = { "auto", "software", "vp8" };

        private readonly RadioButton lanMode = ModeButton("局域网");
        private readonly RadioButton remoteMode = ModeButton("跨网配对");
        private readonly ComboBox addresses = new ComboBox();
        private readonly NumericUpDown port = new NumericUpDown();
        private readonly TextBox relay = TextField();
        private readonly TextBox enrollment = TextField();
        private readonly CheckBox demo = new CheckBox();
        private readonly CheckBox audio = new CheckBox();
        private readonly CheckBox privacy = new CheckBox();
        private readonly CheckBox speakerMute = new CheckBox();
        private readonly ComboBox videoProfile = new ComboBox();
        private readonly ComboBox videoEncoder = new ComboBox();
        private readonly Label videoTip = Caption("");
        private readonly TextBox game = TextField();
        private readonly Button chooseGame = ActionButton("选择游戏", false);
        private readonly Button clearGame = ActionButton("清除", false);
        private readonly Label modeTip = Caption("");
        private readonly Label state = Caption("");
        private readonly Label note = Caption("");
        private readonly TextBox pairCode = TextField();
        private readonly TextBox pageUrl = TextField();
        private readonly Button refresh = ActionButton("刷新", false);
        private readonly Button start = ActionButton("启动主机", true);
        private readonly Button stop = ActionButton("停止", false);
        private readonly Button elevate = ActionButton("以管理员身份重开", false);
        private readonly Button copyCode = ActionButton("复制配对码", false);
        private readonly Button copyUrl = ActionButton("复制地址", false);
        private readonly Button open = ActionButton("打开页面", false);
        private readonly TableLayoutPanel lanFields;
        private readonly TableLayoutPanel remoteFields;
        private readonly bool administrator = IsAdministrator();

        private Process host;
        private bool stopping;
        private bool closeWhenStopped;
        private string lastHostError;
        private int preferredEncoderIndex;
        private bool updatingVideo;

        internal Launcher(string[] args)
        {
            Text = "远程互联 · Windows 主机 · 2026.11.08.1";
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(658, 720);
            MinimumSize = new Size(642, 661);
            BackColor = Background;
            ForeColor = Ink;
            Font = new Font("Microsoft YaHei UI", 10);
            AutoScaleMode = AutoScaleMode.Dpi;

            var body = StackPanel(Background, new Padding(24, 16, 24, 16));
            body.Dock = DockStyle.Fill;
            body.AutoScroll = true;
            Controls.Add(body);

            var header = Grid(2, Background);
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var brand = StackPanel(Background, Padding.Empty);
            var kicker = Caption("REMOTE INPUT   /   WINDOWS");
            kicker.ForeColor = Amber;
            kicker.Font = new Font("Consolas", 9, FontStyle.Bold);
            AddRow(brand, kicker, 1);
            var title = Caption("远程互联");
            title.ForeColor = Ink;
            title.Font = new Font(Font.FontFamily, 24, FontStyle.Bold);
            AddRow(brand, title, 0);
            header.Controls.Add(brand, 0, 0);
            var identity = StackPanel(Background, Padding.Empty);
            identity.Anchor = AnchorStyles.Right;
            state.Anchor = AnchorStyles.Right;
            state.Font = new Font(Font.FontFamily, 10, FontStyle.Bold);
            AddRow(identity, state, 2);
            var permissions = Caption(administrator ? "管理员模式" : "普通模式 · 桌面控制");
            permissions.Anchor = AnchorStyles.Right;
            if (administrator)
                permissions.ForeColor = Amber;
            AddRow(identity, permissions, 0);
            header.Controls.Add(identity, 1, 0);
            AddRow(body, header, 14);

            var setup = StackPanel(Panel, new Padding(14, 12, 14, 12));
            AddRow(setup, SectionTitle("01   连接方式"), 7);
            lanMode.Checked = true;
            var modes = Row(lanMode, remoteMode);
            AddRow(setup, modes, 7);

            addresses.DropDownStyle = ComboBoxStyle.DropDownList;
            addresses.BackColor = Field;
            addresses.ForeColor = Ink;
            addresses.FlatStyle = FlatStyle.Flat;
            addresses.DrawMode = DrawMode.OwnerDrawFixed;
            addresses.DrawItem += DrawAddress;
            addresses.Dock = DockStyle.Fill;
            addresses.AccessibleName = "主机网络地址";
            port.Minimum = 1;
            port.Maximum = 65535;
            port.Value = 8766;
            port.Width = 72;
            port.BackColor = Field;
            port.ForeColor = Ink;
            port.BorderStyle = BorderStyle.FixedSingle;
            port.AccessibleName = "局域网端口";
            lanFields = Grid(4, Panel);
            lanFields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int i = 0; i < 3; i++)
                lanFields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            lanFields.Controls.Add(addresses, 0, 0);
            lanFields.Controls.Add(refresh, 1, 0);
            var portLabel = Caption("端口");
            portLabel.Anchor = AnchorStyles.Left;
            lanFields.Controls.Add(portLabel, 2, 0);
            lanFields.Controls.Add(port, 3, 0);
            AddRow(setup, lanFields, 5);

            relay.AccessibleName = "配对服务地址";
            relay.MaxLength = 512;
            enrollment.AccessibleName = "主机登记密钥";
            enrollment.UseSystemPasswordChar = true;
            enrollment.MaxLength = 512;
            remoteFields = Grid(2, Panel);
            remoteFields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            remoteFields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            var serviceLabel = Caption("配对服务");
            var keyLabel = Caption("主机登记密钥");
            serviceLabel.Anchor = AnchorStyles.Left;
            keyLabel.Anchor = AnchorStyles.Left;
            remoteFields.Controls.Add(serviceLabel, 0, 0);
            remoteFields.Controls.Add(relay, 1, 0);
            remoteFields.Controls.Add(keyLabel, 0, 1);
            remoteFields.Controls.Add(enrollment, 1, 1);
            AddRow(setup, remoteFields, 5);
            AddRow(setup, modeTip, 4);

            ConfigureVideoChoice(videoProfile, "画面档位", new[]
            {
                "流畅 · 720p / 60帧", "清晰 · 1080p / 60帧",
                "省流 · 720p / 30帧", "兼容 · 720p / 30帧",
            });
            ConfigureVideoChoice(videoEncoder, "视频编码方式", new[] { "自动选择", "软件编码", "VP8 兼容" });
            var videoFields = Grid(4, Panel);
            videoFields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            videoFields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60));
            videoFields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            videoFields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40));
            var profileLabel = Caption("画面");
            var encoderLabel = Caption("编码");
            profileLabel.Anchor = encoderLabel.Anchor = AnchorStyles.Left;
            encoderLabel.Margin = new Padding(12, 2, 5, 2);
            videoFields.Controls.Add(profileLabel, 0, 0);
            videoFields.Controls.Add(videoProfile, 1, 0);
            videoFields.Controls.Add(encoderLabel, 2, 0);
            videoFields.Controls.Add(videoEncoder, 3, 0);
            AddRow(setup, videoFields, 5);
            videoTip.MaximumSize = new Size(550, 0);
            AddRow(setup, videoTip, 8);

            demo.Text = "演练模式";
            demo.AutoSize = true;
            demo.ForeColor = Ink;
            AddRow(setup, Row(demo, Caption("使用模拟键鼠，装有 FFmpeg 时显示测试画面。")), 0);
            audio.Text = "同传电脑声音";
            privacy.Text = "允许开启隐私屏";
            speakerMute.Text = "允许手机静音电脑扬声器";
            audio.AutoSize = privacy.AutoSize = true;
            audio.ForeColor = privacy.ForeColor = Ink;
            AddRow(setup, Row(audio, privacy), 5);
            speakerMute.AutoSize = true;
            speakerMute.ForeColor = Ink;
            AddRow(setup, speakerMute, 5);
            var permissionTip = Caption(administrator
                ? "管理员模式可控制管理员游戏。新的 Windows 权限确认仍需在电脑上完成。"
                : "普通模式可控制普通桌面；切到管理员游戏时，键鼠会暂停。\r\n准备玩游戏时，请先用下方按钮以管理员身份重开，再启动主机。");
            permissionTip.MaximumSize = new Size(550, 0);
            permissionTip.ForeColor = administrator ? Muted : Amber;
            AddRow(setup, permissionTip, 5);
            if (administrator)
            {
                game.ReadOnly = true;
                game.AccessibleName = "本机已授权的游戏程序";
                AddRow(setup, FieldRow(game, chooseGame, clearGame), 4);
                AddRow(setup, Caption("选定游戏后，已配对的手机可以确认启动这个程序。"), 0);
            }
            AddRow(body, setup, 12);

            var pairing = StackPanel(Panel, new Padding(14, 12, 14, 12));
            AddRow(pairing, SectionTitle("02   手机连接"), 7);
            pairCode.ReadOnly = true;
            pairCode.Font = new Font("Consolas", 20, FontStyle.Bold);
            pairCode.ForeColor = Amber;
            pairCode.AccessibleName = "配对码";
            AddRow(pairing, FieldRow(pairCode, copyCode), 7);
            pageUrl.ReadOnly = true;
            pageUrl.Font = new Font("Consolas", 10);
            pageUrl.AccessibleName = "控制页面地址";
            AddRow(pairing, FieldRow(pageUrl, copyUrl, open), 6);
            AddRow(pairing, Caption("将页面地址和配对码交给你允许控制这台电脑的人。"), 0);
            AddRow(body, pairing, 12);

            elevate.Visible = !administrator;
            AddRow(body, Row(start, stop, elevate), 5);
            AddRow(body, Caption(administrator
                ? "请复制地址后打开页面。"
                : "管理员重开会保留连接设置；Windows 权限确认需在电脑上完成。"), 5);
            AddRow(body, note, 0);
            SetState("● 等待启动", Muted);
            note.Text = "启动后，控制页面地址和配对码会显示在这里。";
            AcceptButton = start;

            lanMode.CheckedChanged += delegate { UpdateMode(); };
            remoteMode.CheckedChanged += delegate { UpdateMode(); };
            refresh.Click += delegate { RefreshAddresses(); };
            demo.CheckedChanged += delegate { UpdateButtons(); };
            videoProfile.SelectedIndexChanged += delegate { UpdateVideoSettings(); };
            videoEncoder.SelectedIndexChanged += delegate
            {
                if (!updatingVideo && videoProfile.SelectedIndex != 3 && videoEncoder.SelectedIndex >= 0)
                    preferredEncoderIndex = videoEncoder.SelectedIndex;
                UpdateVideoSettings();
            };
            chooseGame.Click += delegate
            {
                using (var dialog = new OpenFileDialog
                {
                    Title = "选择要授权远程启动的游戏",
                    Filter = "Windows 程序 (*.exe)|*.exe",
                    CheckFileExists = true,
                })
                {
                    if (dialog.ShowDialog(this) == DialogResult.OK)
                        game.Text = dialog.FileName;
                }
            };
            clearGame.Click += delegate { game.Clear(); };
            start.Click += delegate { StartHost(); };
            stop.Click += delegate { StopHost(); };
            elevate.Click += delegate { RestartElevated(); };
            copyCode.Click += delegate { Copy(pairCode.Text, "已复制配对码。"); };
            copyUrl.Click += delegate { Copy(pageUrl.Text, "已复制页面地址。"); };
            open.Click += delegate { OpenPage(); };
            FormClosing += HandleClosing;

            RefreshAddresses();
            if (RestoreSettings(args))
                note.Text = remoteMode.Checked ? "已保留连接设置，请重新填写主机登记密钥后启动。"
                    : "已保留连接设置。确认后启动主机，并让手机重新连接。";
            UpdateMode();
            UpdateVideoSettings();
            UpdateButtons();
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

        private string RestoreArguments()
        {
            var address = addresses.SelectedItem as AddressChoice;
            string origin;
            if (!TryOrigin(relay.Text.Trim(), demo.Checked, out origin))
                origin = "";
            // A fixed, validated payload avoids quoting user text in the
            // elevation command. Never add the enrollment key or game path.
            string payload = String.Join("\n", new[]
            {
                "2", remoteMode.Checked ? "1" : "0",
                address == null ? "" : address.IP.ToString(),
                port.Value.ToString(CultureInfo.InvariantCulture), origin,
                demo.Checked ? "1" : "0", audio.Checked ? "1" : "0",
                privacy.Checked ? "1" : "0", speakerMute.Checked ? "1" : "0",
                VideoProfileIds[Math.Max(0, videoProfile.SelectedIndex)],
                VideoEncoderIds[preferredEncoderIndex],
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
            bool previousVersion = values.Length == 9 && values[0] == "1";
            bool currentVersion = values.Length == 11 && values[0] == "2";
            if ((!previousVersion && !currentVersion) || (values[1] != "0" && values[1] != "1"))
                return false;
            for (int i = 5; i < 9; i++)
                if (values[i] != "0" && values[i] != "1")
                    return false;
            int restoredProfile = currentVersion ? Array.IndexOf(VideoProfileIds, values[9]) : 0;
            int restoredEncoder = currentVersion ? Array.IndexOf(VideoEncoderIds, values[10]) : 0;
            if (restoredProfile < 0 || restoredEncoder < 0)
                return false;
            IPAddress ip = null;
            if (values[2].Length != 0 && (!IPAddress.TryParse(values[2], out ip) ||
                ip.AddressFamily != AddressFamily.InterNetwork || (!IsPrivateV4(ip) && !IPAddress.IsLoopback(ip))))
                return false;
            int restoredPort;
            if (!Int32.TryParse(values[3], NumberStyles.None, CultureInfo.InvariantCulture, out restoredPort) ||
                restoredPort < 1 || restoredPort > 65535)
                return false;
            string origin = "";
            if (values[4].Length != 0 && !TryOrigin(values[4], values[5] == "1", out origin))
                return false;

            if (ip != null)
                for (int i = 0; i < addresses.Items.Count; i++)
                    if (((AddressChoice)addresses.Items[i]).IP.Equals(ip))
                        addresses.SelectedIndex = i;
            port.Value = restoredPort;
            relay.Text = origin;
            demo.Checked = values[5] == "1";
            audio.Checked = values[6] == "1";
            privacy.Checked = values[7] == "1";
            speakerMute.Checked = values[8] == "1";
            preferredEncoderIndex = restoredEncoder;
            videoProfile.SelectedIndex = restoredProfile;
            UpdateVideoSettings();
            remoteMode.Checked = values[1] == "1";
            lanMode.Checked = !remoteMode.Checked;
            return true;
        }

        private void RestartElevated()
        {
            if (administrator || host != null || stopping)
                return;
            try
            {
                if (HasHostInThisSession())
                {
                    note.Text = "请先停止这台电脑上正在运行的远程互联主机，再以管理员身份重开。";
                    return;
                }
            }
            catch (System.ComponentModel.Win32Exception)
            {
                note.Text = "无法确认旧主机已停止。请检查后再重开。";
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
                    Arguments = RestoreArguments(),
                }))
                {
                    if (child == null)
                    {
                        note.Text = "未能重开启动器。";
                        return;
                    }
                }
                Close();
            }
            catch (System.ComponentModel.Win32Exception error)
            {
                const int Cancelled = 1223;
                note.Text = error.NativeErrorCode == Cancelled ? "已取消管理员模式。"
                    : "未能以管理员身份重开启动器。请检查 Windows 权限设置。";
            }
        }

        private void StartHost()
        {
            if (host != null)
                return;

            string directory = AppDomain.CurrentDomain.BaseDirectory;
            string executable = Path.Combine(directory, "remote-input-host.exe");
            if (!File.Exists(executable) || !File.Exists(Path.Combine(directory, "remote-input-bridge.exe")))
            {
                ShowError("请把主机程序和输入组件与启动器放在同一个文件夹。");
                return;
            }
            string arguments = "--stop-on-stdin" + VideoArguments();
            bool remote = remoteMode.Checked;
            if (remote)
            {
                string origin;
                if (!TryOrigin(relay.Text.Trim(), demo.Checked, out origin))
                {
                    ShowError("请输入配对服务的 HTTPS 地址，例如 https://pair.example.com。");
                    relay.Focus();
                    return;
                }
                if (enrollment.Text.Trim().Length == 0)
                {
                    ShowError("请输入配对服务管理员提供的主机登记密钥。");
                    enrollment.Focus();
                    return;
                }
                arguments += " --relay " + origin;
            }
            else
            {
                var address = addresses.SelectedItem as AddressChoice;
                if (address == null)
                {
                    ShowError("请选择用于连接的网络地址。");
                    return;
                }
                arguments += " --listen " + address.IP + ":" + port.Value.ToString(CultureInfo.InvariantCulture);
            }
            if (demo.Checked)
            {
                arguments += " --dry-run";
                if (File.Exists(Path.Combine(directory, "ffmpeg.exe")))
                    arguments += " --test-pattern";
            }
            if (audio.Checked)
                arguments += " --audio";
            if (speakerMute.Checked && !demo.Checked)
                arguments += " --allow-speaker-mute";
            if (privacy.Checked && !demo.Checked)
            {
                if (!File.Exists(Path.Combine(directory, "remote-input-privacy.exe")))
                {
                    ShowError("请把隐私屏组件放到启动器同一文件夹。");
                    return;
                }
                arguments += " --privacy";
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
            if (administrator && !demo.Checked && game.TextLength != 0)
                options.EnvironmentVariables[GameVariable] = game.Text;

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
                ShowError("无法启动主机。请确认程序来自完整的 Windows 发行包。");
                return;
            }
            catch (InvalidOperationException)
            {
                child.Dispose();
                ShowError("无法启动主机。请重新打开启动器后再试。");
                return;
            }
            finally
            {
                options.EnvironmentVariables.Remove(EnrollmentVariable);
                options.EnvironmentVariables.Remove(GameVariable);
                enrollment.Clear();
            }

            host = child;
            lastHostError = null;
            pairCode.Clear();
            pageUrl.Clear();
            SetState("● 正在启动", Amber);
            note.Text = remote ? "正在向配对服务申请一次性配对码。" : "正在启动局域网控制页面。";
            UpdateButtons();
            child.BeginOutputReadLine();
            child.BeginErrorReadLine();
            WatchHost(child);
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
            if (line.StartsWith(PagePrefix, StringComparison.Ordinal))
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
                SetState("● 配对码已使用", Green);
                note.Text = "本次连接结束后，主机会生成新的配对码。";
            }
            UpdateButtons();
        }

        private void ShowPairCode(string code, bool oneTime)
        {
            pairCode.Text = code;
            lastHostError = null;
            SetState("● 等待连接", Green);
            note.Text = oneTime ? "用手机打开页面，输入这次的一次性配对码。" :
                "让手机和电脑连同一网络，打开页面后输入配对码。";
            if (demo.Checked)
                note.Text += " 当前是演练模式。";
            else if (!administrator)
                note.Text += " 普通模式遇到管理员游戏时，键鼠会暂停。";
        }

        private static string KnownError(string line)
        {
            if (line.IndexOf("find FFmpeg", StringComparison.OrdinalIgnoreCase) >= 0)
                return "未找到 FFmpeg。请将 ffmpeg.exe 放在启动器同一个文件夹。";
            if (line.IndexOf("start local listener", StringComparison.OrdinalIgnoreCase) >= 0)
                return "无法监听所选地址。请刷新地址列表或换一个端口。";
            if (line.IndexOf("rejected the host key", StringComparison.OrdinalIgnoreCase) >= 0)
                return "配对服务拒绝主机登记。请核对登记密钥。";
            if (line.IndexOf("rendezvous register", StringComparison.OrdinalIgnoreCase) >= 0)
                return "未能向配对服务登记。请检查地址和网络，主机会自动重试。";
            if (line.IndexOf("capture stopped", StringComparison.OrdinalIgnoreCase) >= 0)
                return "主机画面采集停止。请确认 Windows 桌面处于解锁状态。";
            if (line.IndexOf("input release uncertain", StringComparison.OrdinalIgnoreCase) >= 0)
                return "无法确认输入已释放。检查主机后重新启动。";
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
            stopping = false;
            pairCode.Clear();
            pageUrl.Clear();
            if (exitCode == 0)
            {
                SetState("● 已停止", Muted);
                note.Text = "主机已停止。";
            }
            else
            {
                ShowError(lastHostError ?? "主机异常退出。请检查地址、网络和主机组件后重试。");
            }
            UpdateButtons();
            if (closeWhenStopped)
                Close();
        }

        private async void StopHost()
        {
            var child = host;
            if (child == null || stopping)
                return;
            stopping = true;
            pairCode.Clear();
            pageUrl.Clear();
            SetState("● 正在停止", Amber);
            note.Text = "正在结束连接并释放键鼠。";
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
                note.Text = "主机还在结束会话，窗口会等它退出。";
        }

        private void HandleClosing(object sender, FormClosingEventArgs e)
        {
            if (host == null)
                return;
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                closeWhenStopped = true;
            }
            StopHost();
        }

        private void UpdateMode()
        {
            bool remote = remoteMode.Checked;
            lanFields.Visible = !remote;
            remoteFields.Visible = remote;
            modeTip.Text = remote
                ? "填写配对服务的 HTTPS 地址和管理员提供的登记密钥。"
                : "选择手机所在网络的地址。仅本机适合先看效果。";
            if (!remote)
                enrollment.Clear();
            lanMode.BackColor = remote ? Field : Amber;
            lanMode.ForeColor = remote ? Ink : Background;
            remoteMode.BackColor = remote ? Amber : Field;
            remoteMode.ForeColor = remote ? Background : Ink;
        }

        private string VideoArguments()
        {
            int profile = Math.Max(0, videoProfile.SelectedIndex);
            int encoder = profile == 3 ? 2 : preferredEncoderIndex;
            return " --profile " + VideoProfileIds[profile] + " --encoder " + VideoEncoderIds[encoder];
        }

        private void UpdateVideoSettings()
        {
            if (updatingVideo)
                return;
            updatingVideo = true;
            int profile = Math.Max(0, videoProfile.SelectedIndex);
            videoEncoder.SelectedIndex = profile == 3 ? 2 : preferredEncoderIndex;
            updatingVideo = false;
            string[] tips =
            {
                "720p、60帧/秒，目标约 5 Mb/s。优先流畅，适合日常游戏。",
                "1080p、60帧/秒，目标约 12 Mb/s。细节更清晰，建议稳定的 Wi-Fi 或有线连接。",
                "720p、30帧/秒，目标约 2.5 Mb/s。适合网络较慢或使用移动数据。",
                "720p、30帧/秒，目标约 3 Mb/s。固定使用 VP8，供旧浏览器或播放异常时选择。",
            };
            videoTip.Text = tips[profile];
            if (profile != 3 && preferredEncoderIndex == 1)
                videoTip.Text += " 软件编码会增加电脑负载。";
            else if (profile != 3 && preferredEncoderIndex == 2)
                videoTip.Text += " 使用 VP8 兼容编码。";
            UpdateButtons();
        }

        private void RefreshAddresses()
        {
            var selected = addresses.SelectedItem as AddressChoice;
            var available = new List<AddressChoice>();
            var seen = new HashSet<IPAddress>();
            try
            {
                foreach (var network in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (network.OperationalStatus != OperationalStatus.Up)
                        continue;
                    var properties = network.GetIPProperties();
                    bool preferred = properties.GatewayAddresses.Any(gateway =>
                        gateway.Address.AddressFamily == AddressFamily.InterNetwork &&
                        !gateway.Address.Equals(IPAddress.Any));
                    foreach (var entry in properties.UnicastAddresses)
                    {
                        if (IsPrivateV4(entry.Address) && seen.Add(entry.Address))
                            available.Add(new AddressChoice(entry.Address, network.Name, preferred));
                    }
                }
            }
            catch (NetworkInformationException)
            {
                // The localhost entry remains usable if adapters are changing.
            }
            addresses.Items.Clear();
            foreach (var choice in available.OrderByDescending(item => item.Preferred).ThenBy(item => item.Name))
                addresses.Items.Add(choice);
            addresses.Items.Add(new AddressChoice(IPAddress.Loopback, "仅本机", false));
            addresses.SelectedIndex = 0;
            if (selected == null)
                return;
            for (int i = 0; i < addresses.Items.Count; i++)
            {
                if (((AddressChoice)addresses.Items[i]).IP.Equals(selected.IP))
                    addresses.SelectedIndex = i;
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

        private static bool IsPrivateV4(IPAddress ip)
        {
            if (ip.AddressFamily != AddressFamily.InterNetwork)
                return false;
            byte[] b = ip.GetAddressBytes();
            return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) ||
                (b[0] == 192 && b[1] == 168);
        }

        private static bool TryOrigin(string value, bool allowLocalHttp, out string origin, bool allowPrivateHttp = false)
        {
            origin = null;
            Uri uri;
            if (!Uri.TryCreate(value, UriKind.Absolute, out uri) ||
                String.IsNullOrEmpty(uri.Host) || uri.UserInfo.Length != 0 ||
                uri.AbsolutePath != "/" || uri.Query.Length != 0 || uri.Fragment.Length != 0 ||
                value.IndexOfAny(new[] { '"', '\\', ' ', '\r', '\n', '\t' }) >= 0)
                return false;
            IPAddress ip;
            bool isIp = IPAddress.TryParse(uri.Host, out ip);
            bool loopback = isIp ? IPAddress.IsLoopback(ip) :
                String.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase);
            if (uri.Scheme != Uri.UriSchemeHttps &&
                !(uri.Scheme == Uri.UriSchemeHttp && allowLocalHttp &&
                  (loopback || (allowPrivateHttp && isIp && IsPrivateV4(ip)))))
                return false;
            string authority = uri.GetComponents(UriComponents.HostAndPort, UriFormat.UriEscaped);
            if (!Regex.IsMatch(authority, @"\A[A-Za-z0-9.\[\]:-]+\z"))
                return false;
            origin = uri.GetLeftPart(UriPartial.Authority);
            // Check the exact string that will be used as an argument.
            return Regex.IsMatch(origin, @"\Ahttps?://[A-Za-z0-9.\[\]:-]+\z");
        }

        private void UpdateButtons()
        {
            bool idle = host == null;
            start.Enabled = idle;
            stop.Enabled = !idle && !stopping;
            elevate.Enabled = idle && !administrator;
            lanMode.Enabled = remoteMode.Enabled = addresses.Enabled = port.Enabled =
                relay.Enabled = enrollment.Enabled = refresh.Enabled = demo.Enabled = idle;
            audio.Enabled = idle;
            videoProfile.Enabled = idle;
            videoEncoder.Enabled = idle && videoProfile.SelectedIndex != 3;
            privacy.Enabled = speakerMute.Enabled = chooseGame.Enabled = clearGame.Enabled = idle && !demo.Checked;
            copyCode.Enabled = !stopping && pairCode.TextLength != 0;
            copyUrl.Enabled = !stopping && pageUrl.TextLength != 0;
            open.Enabled = copyUrl.Enabled && !administrator;
        }

        private void SetState(string text, Color color)
        {
            state.Text = text;
            state.ForeColor = color;
        }

        private void ShowError(string message)
        {
            SetState("● 请检查设置", Red);
            note.Text = message;
        }

        private void Copy(string value, string confirmation)
        {
            if (value.Length == 0)
                return;
            try
            {
                Clipboard.SetText(value);
                note.Text = confirmation;
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                note.Text = "剪贴板暂不可用。可以选中内容后手动复制。";
            }
        }

        private void OpenPage()
        {
            if (administrator || pageUrl.TextLength == 0)
                return;
            try
            {
                Process.Start(new ProcessStartInfo { FileName = pageUrl.Text, UseShellExecute = true });
            }
            catch (System.ComponentModel.Win32Exception)
            {
                note.Text = "无法打开默认浏览器。请复制地址后手动打开。";
            }
        }

        private static Label Caption(string text)
        {
            return new Label { Text = text, AutoSize = true, ForeColor = Muted, Margin = new Padding(0, 2, 5, 2) };
        }

        private static Label SectionTitle(string text)
        {
            var label = Caption(text);
            label.ForeColor = Amber;
            return label;
        }

        private static TextBox TextField()
        {
            return new TextBox { BackColor = Field, ForeColor = Ink, BorderStyle = BorderStyle.FixedSingle, Dock = DockStyle.Fill };
        }

        private static void ConfigureVideoChoice(ComboBox choice, string accessibleName, string[] items)
        {
            choice.DropDownStyle = ComboBoxStyle.DropDownList;
            choice.BackColor = Field;
            choice.ForeColor = Ink;
            choice.FlatStyle = FlatStyle.Flat;
            choice.Dock = DockStyle.Fill;
            choice.AccessibleName = accessibleName;
            choice.Items.AddRange(items);
            choice.SelectedIndex = 0;
        }

        private static Button ActionButton(string text, bool primary)
        {
            var button = new Button
            {
                Text = text,
                AutoSize = true,
                MinimumSize = new Size(68, 30),
                Padding = new Padding(9, 2, 9, 2),
                FlatStyle = FlatStyle.Flat,
                BackColor = primary ? Amber : Field,
                ForeColor = primary ? Background : Ink,
                UseVisualStyleBackColor = false,
            };
            button.FlatAppearance.BorderColor = primary ? Amber : Line;
            return button;
        }

        private static RadioButton ModeButton(string text)
        {
            var button = new RadioButton
            {
                Appearance = Appearance.Button,
                Text = text,
                AutoSize = true,
                TextAlign = ContentAlignment.MiddleCenter,
                Padding = new Padding(12, 2, 12, 2),
                FlatStyle = FlatStyle.Flat,
                UseVisualStyleBackColor = false,
            };
            button.FlatAppearance.BorderColor = Line;
            button.FlatAppearance.CheckedBackColor = Amber;
            return button;
        }

        private static TableLayoutPanel Grid(int columns, Color color)
        {
            return new TableLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = columns,
                BackColor = color,
                Margin = Padding.Empty,
                Dock = DockStyle.Top,
            };
        }

        private static TableLayoutPanel StackPanel(Color color, Padding padding)
        {
            var panel = Grid(1, color);
            panel.Padding = padding;
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            return panel;
        }

        private static void AddRow(TableLayoutPanel panel, Control child, int gap)
        {
            int row = panel.RowCount++;
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            child.Margin = new Padding(0, 0, 0, gap);
            panel.Controls.Add(child, 0, row);
        }

        private static FlowLayoutPanel Row(params Control[] items)
        {
            var row = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Dock = DockStyle.Top,
                WrapContents = false,
                Margin = Padding.Empty,
            };
            row.Controls.AddRange(items);
            return row;
        }

        private static TableLayoutPanel FieldRow(TextBox text, params Button[] buttons)
        {
            var row = Grid(buttons.Length + 1, Panel);
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            row.Controls.Add(text, 0, 0);
            for (int i = 0; i < buttons.Length; i++)
            {
                row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                row.Controls.Add(buttons[i], i + 1, 0);
            }
            return row;
        }

        private sealed class AddressChoice
        {
            internal readonly IPAddress IP;
            internal readonly string Name;
            internal readonly bool Preferred;

            internal AddressChoice(IPAddress ip, string name, bool preferred)
            {
                IP = ip;
                Name = name;
                Preferred = preferred;
            }

            public override string ToString()
            {
                return Name + "  ·  " + IP;
            }
        }
    }
}
