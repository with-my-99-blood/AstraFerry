using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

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
        private const string FirewallRuleName = "Remote Input Host";
        private const string SystemServiceName = "RemoteInputHostService";
        private const string SystemServicePipeName = "RemoteInputHostService";
        private const string DefaultEasyTierPeer = "tcp://183.230.36.171:11010,tcp://easytier.weiai.org.cn:11010";
        private const string PagePrefix = "控制页面  ";
        private const string LanCodePrefix = "配对令牌  ";
        private const string InvitePrefix = "跨网配对码  ";
        private const string RestorePrefix = "--restore-settings=";
        private static readonly string[] VideoProfileIds = { "balanced", "quality", "data-saver", "compatible" };
        private static readonly string[] VideoEncoderIds = { "auto", "software", "vp8" };

        private readonly RadioButton lanMode = ModeButton("局域网");
        private readonly RadioButton meshMode = ModeButton("异地组网 · 自动选路");
        private readonly RadioButton remoteMode = ModeButton("自建跨网");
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
        private readonly Label permissions = Caption("");
        private readonly Label note = Caption("");
        private readonly TextBox pairCode = TextField();
        private readonly TextBox pageUrl = TextField();
        private readonly Button refresh = ActionButton("刷新", false);
        private readonly Button start = ActionButton("启动主机", true);
        private readonly Button stop = ActionButton("停止主机", false);
        private readonly Button allowFirewall = ActionButton("放行防火墙", false);
        private readonly Button openHotspot = ActionButton("开启热点", false);
        private readonly Button meshGuide = ActionButton("组网教程", false);
        private readonly Button elevate = ActionButton("以管理员身份重开", false);
        private readonly Button copyCode = ActionButton("复制配对码", false);
        private readonly Button copyUrl = ActionButton("复制地址", false);
        private readonly Button open = ActionButton("打开页面", false);
        private readonly TableLayoutPanel lanFields;
        private readonly TableLayoutPanel meshFields;
        private readonly TableLayoutPanel remoteFields;
        private readonly TextBox meshName = TextField();
        private readonly TextBox meshSecret = TextField();
        private readonly TextBox meshPeers = TextField();
        private readonly Button randomMesh = ActionButton("随机生成", false);
        private readonly Button showMeshSecret = ActionButton("显示", false);
        private readonly Button toggleEasyTier = ActionButton("启动内置 EasyTier", false);
        private readonly Button copyMeshParams = ActionButton("复制手机组网参数", false);
        private readonly Button chooseEasyTier = ActionButton("选择程序", false);
        private readonly Label meshStatus = Caption("");
        private readonly PictureBox qrBox = new PictureBox();
        private readonly Label qrCaption = Caption("");
        private readonly bool administrator = IsAdministrator();
        private readonly List<AddressChoice> lanChoices = new List<AddressChoice>();
        private readonly List<AddressChoice> meshChoices = new List<AddressChoice>();

        private Process host;
        private ServiceHostSession serviceHost;
        private Process easyTierProcess;
        private string customEasyTierPath = "";
        private string detectedEasyTierPath;
        private string detectedEasyTierGuiPath;
        private string lastEasyTierError;
        private string currentQrPayload = "";
        private bool autoStartEasyTierPending;
        private bool autoStartHostPending;
        private bool stopping;
        private bool closeWhenStopped;
        private bool runningAllInterfaces;
        private int runningPort;
        private bool firewallReady;
        private string activeProxyTun;
        private string lastHostError;
        private int preferredEncoderIndex;
        private bool updatingVideo;
        private bool updatingAddresses;
        private bool setupExpanded;
        private bool pairingExpanded;
        private readonly Button addPhone = ActionButton("添加手机", false);
        private readonly Button manage = ActionButton("已配对设备", false);
        private readonly CheckBox virtualScreen = new CheckBox { AutoSize = true, Text = "停用实体屏 · 仅保留虚拟显示器" };
        private readonly CheckBox systemDesktopMode = new CheckBox { AutoSize = true, Text = "支持锁屏输 PIN 与 UAC（系统服务）" };
        private bool loginBindingPending;
        private bool loginVerified;
        private bool IsHostRunning { get { return host != null || serviceHost != null; } }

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

        private static string ServiceStatusText()
        {
            try
            {
                using (var service = new System.ServiceProcess.ServiceController(SystemServiceName))
                {
                    switch (service.Status)
                    {
                        case System.ServiceProcess.ServiceControllerStatus.Running: return "后台服务运行中";
                        case System.ServiceProcess.ServiceControllerStatus.Stopped: return "后台服务已停止";
                        case System.ServiceProcess.ServiceControllerStatus.Paused: return "后台服务已暂停";
                        default: return "后台服务状态切换中";
                    }
                }
            }
            catch (InvalidOperationException) { return "无法确认后台服务状态"; }
            catch (System.ComponentModel.Win32Exception) { return "无法确认后台服务状态"; }
        }

        private static bool HasServiceInstallation()
        {
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "RemoteInput", "Service");
            return File.Exists(Path.Combine(root, "configured")) || Directory.Exists(Path.Combine(root, "Runtime"));
        }

        private int BaseClientHeight()
        {
            return SystemServiceConfigured() ? 414 : 383;
        }

        private bool UseSystemServiceMode()
        {
            return systemDesktopMode.Checked && SystemServiceConfigured() && !demo.Checked;
        }

        private void UpdatePermissionLabel()
        {
            if (serviceHost != null || (UseSystemServiceMode() && administrator))
            {
                permissions.Text = "系统服务模式 · 支持锁屏输 PIN / UAC";
                permissions.ForeColor = Green;
            }
            else if (UseSystemServiceMode())
            {
                permissions.Text = "系统服务模式（启动时需管理员确认）";
                permissions.ForeColor = Amber;
            }
            else if (administrator)
            {
                permissions.Text = "管理员模式";
                permissions.ForeColor = Amber;
            }
            else
            {
                permissions.Text = "普通模式 · 桌面控制";
                permissions.ForeColor = Muted;
            }
        }

        private string mobilePin;
        private bool quickMesh;
        private static readonly string Devices = Path.Combine(Path.GetDirectoryName(MeshConfigPath()), "devices");

        internal Launcher(string[] args)
        {
            Text = "远程互联 · Windows 主机";
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(694, BaseClientHeight());
            MinimumSize = new Size(642, 390);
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
            permissions.Anchor = AnchorStyles.Right;
            UpdatePermissionLabel();
            AddRow(identity, permissions, 0);
            header.Controls.Add(identity, 1, 0);
            AddRow(body, header, 14);

            var setup = StackPanel(Panel, new Padding(14, 12, 14, 12));
            AddRow(setup, SectionTitle("连接与画质"), 7);
            lanMode.Checked = true;
            var modes = Row(lanMode, meshMode, remoteMode);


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

            meshName.AccessibleName = "EasyTier 网络名称";
            meshName.MaxLength = 64;
            meshSecret.AccessibleName = "EasyTier 网络密钥";
            meshSecret.UseSystemPasswordChar = true;
            meshSecret.MaxLength = 64;
            meshPeers.AccessibleName = "EasyTier 公共节点";
            meshPeers.MaxLength = 512;
            meshPeers.Text = DefaultEasyTierPeer;
            meshStatus.MaximumSize = new Size(560, 0);
            meshFields = StackPanel(Panel, new Padding(0, 2, 0, 2));
            var meshInputs = Grid(3, Panel);
            meshInputs.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            meshInputs.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            meshInputs.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var meshNameLabel = Caption("网络名");
            var meshSecretLabel = Caption("网络密钥");
            var meshPeersLabel = Caption("公共节点");
            meshNameLabel.Anchor = meshSecretLabel.Anchor = meshPeersLabel.Anchor = AnchorStyles.Left;
            meshInputs.Controls.Add(meshNameLabel, 0, 0);
            meshInputs.Controls.Add(meshName, 1, 0);
            meshInputs.Controls.Add(randomMesh, 2, 0);
            meshInputs.Controls.Add(meshSecretLabel, 0, 1);
            meshInputs.Controls.Add(meshSecret, 1, 1);
            meshInputs.Controls.Add(showMeshSecret, 2, 1);
            meshInputs.Controls.Add(meshPeersLabel, 0, 2);
            meshInputs.Controls.Add(meshPeers, 1, 2);
            meshInputs.SetColumnSpan(meshPeers, 2);
            AddRow(meshFields, meshInputs, 4);
            AddRow(meshFields, WrappingRow(toggleEasyTier, copyMeshParams, chooseEasyTier), 4);
            AddRow(meshFields, meshStatus, 2);
            AddRow(setup, meshFields, 5);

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
            modeTip.MaximumSize = new Size(560, 0);
            AddRow(setup, modeTip, 4);

            ConfigureVideoChoice(videoProfile, "画面档位", new[]
            {
                "流畅 · 720p / 60帧", "清晰 · 1080p / 60帧",
                "省流 · 720p / 30帧", "兼容 · 720p / 30帧",
            });
            ConfigureVideoChoice(videoEncoder, "视频编码方式", new[] { "自动选择", "软件编码", "VP8 兼容" });
            var videoFields = VideoRow("编码", videoEncoder);
            var quality = VideoRow("画面", videoProfile);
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

            speakerMute.AutoSize = true;
            speakerMute.ForeColor = Ink;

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
            var advanced = ActionButton("高级设置", false);
            var temporary = ActionButton("临时连接", false);
            var systemSettings = ActionButton("显示与登录", false);
            systemSettings.Click += delegate { ManageSystemFeatures(); };
            var tools = WrappingRow(allowFirewall, openHotspot, meshGuide, elevate, systemSettings);
            AddRow(setup, tools, 5);
            var summary = StackPanel(Panel, new Padding(14,12,14,12));
            AddRow(summary, modes, 10);
            AddRow(summary, quality, 10);
            AddRow(summary, Row(audio, privacy, speakerMute), 6);
            AddRow(summary, virtualScreen, 4);
            systemDesktopMode.ForeColor = Ink;
            bool serviceReady = SystemServiceConfigured();
            systemDesktopMode.Visible = serviceReady;
            systemDesktopMode.Checked = false;
            systemDesktopMode.CheckedChanged += delegate { UpdatePermissionLabel(); UpdateButtons(); };
            AddRow(summary, systemDesktopMode, 0);
            virtualScreen.Visible = false;
            privacy.CheckedChanged += delegate {
                virtualScreen.Visible = privacy.Checked && !remoteMode.Checked;
                virtualScreen.Checked = privacy.Checked && !remoteMode.Checked;
            };
            virtualScreen.Click += delegate {
                if (!virtualScreen.Checked)
                    note.Text = "已选择普通遮罩，系统光标和菜单可能露出。";
            };
            AddRow(body, summary, 12);
            setup.Visible = false;
            advanced.Click += delegate {
                setup.Visible = !setup.Visible;
                setupExpanded = setup.Visible;
                advanced.Text = setup.Visible ? "收起设置" : "高级设置";
                if (setup.Visible) {
                    ClientSize = new Size(ClientSize.Width, Math.Min(Screen.FromControl(this).WorkingArea.Height - 80, 785));
                    body.ScrollControlIntoView(setup);
                } else ClientSize = new Size(ClientSize.Width, pairingExpanded ? (BaseClientHeight() + 225) : BaseClientHeight());
            };
            remoteMode.CheckedChanged += delegate {
                if (remoteMode.Checked && !setup.Visible) advanced.PerformClick();
            };
            addPhone.Click += delegate { AddDevice(); };
            manage.Click += delegate { ManageDevices(); };
            AddRow(body, WrappingRow(start, stop, addPhone, manage, temporary, advanced), 12);

            var pairing = StackPanel(Panel, new Padding(14, 12, 14, 12));
            AddRow(pairing, SectionTitle("临时连接  ·  浏览器或旧版 App"), 7);
            var pairingBody = Grid(2, Panel);
            pairingBody.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            pairingBody.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var pairingLeft = StackPanel(Panel, Padding.Empty);
            pairCode.ReadOnly = true;
            pairCode.Font = new Font("Consolas", 18, FontStyle.Bold);
            pairCode.ForeColor = Amber;
            pairCode.AccessibleName = "配对码";
            AddRow(pairingLeft, FieldRow(pairCode, copyCode), 7);
            pageUrl.ReadOnly = true;
            pageUrl.Font = new Font("Consolas", 10);
            pageUrl.AccessibleName = "控制页面地址";
            AddRow(pairingLeft, FieldRow(pageUrl, copyUrl, open), 6);
            qrCaption.MaximumSize = new Size(410, 0);
            qrCaption.Text = "将页面地址和配对码交给你允许控制这台电脑的人。";
            AddRow(pairingLeft, qrCaption, 0);
            qrBox.Size = new Size(124, 124);
            qrBox.MinimumSize = new Size(124, 124);
            qrBox.MaximumSize = new Size(124, 124);
            qrBox.BackColor = Color.White;
            qrBox.BorderStyle = BorderStyle.FixedSingle;
            qrBox.SizeMode = PictureBoxSizeMode.Zoom;
            qrBox.Cursor = Cursors.Hand;
            qrBox.Margin = new Padding(12, 0, 0, 0);
            qrBox.AccessibleName = "扫码连接二维码（点击放大）";
            pairingBody.Controls.Add(pairingLeft, 0, 0);
            pairingBody.Controls.Add(qrBox, 1, 0);
            AddRow(pairing, pairingBody, 0);
            pairing.Visible = false;
            temporary.Click += delegate {
                pairing.Visible = !pairing.Visible;
                pairingExpanded = pairing.Visible;
                temporary.Text = pairing.Visible ? "收起临时码" : "临时连接";
                if (!setupExpanded) ClientSize = new Size(ClientSize.Width, pairing.Visible ? (BaseClientHeight() + 225) : BaseClientHeight());
            };
            remoteMode.CheckedChanged += delegate { if (remoteMode.Checked && !pairing.Visible) temporary.PerformClick(); };
            AddRow(body, pairing, 12);

            elevate.Visible = !administrator;
            note.MaximumSize = new Size(560, 0);
            AddRow(body, note, 10);
            AddRow(body, setup, 0);
            SetState("● 等待启动", Muted);
            note.Text = "校园网设备无法互访时，选择「异地组网」。启动后点「添加手机」扫码记住设备。";
            AcceptButton = start;

            lanMode.CheckedChanged += delegate { UpdateMode(); };
            meshMode.CheckedChanged += delegate { UpdateMode(); };
            remoteMode.CheckedChanged += delegate { UpdateMode(); };
            addresses.SelectedIndexChanged += delegate { HandleAddressSelectionChanged(); };
            port.ValueChanged += delegate { UpdateQrCode(); };
            meshName.TextChanged += delegate { UpdateQrCode(); };
            meshSecret.TextChanged += delegate { UpdateQrCode(); };
            meshPeers.TextChanged += delegate { UpdateQrCode(); };
            qrBox.Click += delegate { ShowEnlargedQr(); };
            refresh.Click += delegate { RefreshAddresses(); };
            allowFirewall.Click += delegate { ConfigureFirewallInteractive(); };
            openHotspot.Click += delegate { OpenHotspotSettings(); };
            meshGuide.Click += delegate { OpenMeshGuide(); };
            demo.CheckedChanged += delegate { UpdatePermissionLabel(); UpdateButtons(); };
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
            randomMesh.Click += delegate { GenerateRandomMeshCredentials(); };
            showMeshSecret.Click += delegate
            {
                meshSecret.UseSystemPasswordChar = !meshSecret.UseSystemPasswordChar;
                showMeshSecret.Text = meshSecret.UseSystemPasswordChar ? "显示" : "隐藏";
            };
            toggleEasyTier.Click += delegate { quickMesh = false; ToggleEasyTier(); };
            copyMeshParams.Click += delegate { CopyMeshParameters(); };
            chooseEasyTier.Click += delegate { ChooseEasyTierCore(); };
            start.Click += delegate {
                if (NeedsBuiltInMesh()) {
                    if (meshName.TextLength == 0 && meshSecret.TextLength == 0) GenerateRandomMeshCredentials();
                    quickMesh = true;
                    StartEasyTier();
                } else StartHost();
            };
            stop.Click += delegate { StopHost(); };
            elevate.Click += delegate { RestartElevated(false); };
            copyCode.Click += delegate { Copy(pairCode.Text, "已复制配对码。"); };
            copyUrl.Click += delegate { Copy(pageUrl.Text, "已复制页面地址。"); };
            open.Click += delegate { OpenPage(); };
            FormClosing += HandleClosing;

            LoadMeshConfig();
            detectedEasyTierPath = FindEasyTierCore(customEasyTierPath);
            detectedEasyTierGuiPath = FindEasyTierGui();
            RefreshAddresses();
            RefreshFirewallStatus();
            if (MeshLoginConfigured()) meshMode.Checked = true;
            if (RestoreSettings(args))
                note.Text = remoteMode.Checked ? "已保留连接设置，请重新填写主机登记密钥后启动。"
                    : "已保留连接设置。确认后启动主机，并让手机重新连接。";
            UpdateMode();
            UpdateVideoSettings();
            UpdatePermissionLabel();
            UpdateButtons();
            UpdateQrCode();
            if (autoStartEasyTierPending && administrator && meshMode.Checked)
            {
                autoStartEasyTierPending = false;
                Shown += delegate { StartEasyTier(); };
            }
            else if (autoStartHostPending && administrator)
            {
                autoStartHostPending = false;
                Shown += delegate { StartHost(); };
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
            // elevation command. Never add the enrollment key or game path.
            string modeValue = remoteMode.Checked ? "1" : meshMode.Checked ? "2" : "0";
            string payload = String.Join("\n", new[]
            {
                "5", modeValue,
                (address == null || address.IP == null) ? "" : address.IP.ToString(),
                port.Value.ToString(CultureInfo.InvariantCulture), origin,
                demo.Checked ? "1" : "0", audio.Checked ? "1" : "0",
                privacy.Checked ? "1" : "0", speakerMute.Checked ? "1" : "0",
                VideoProfileIds[Math.Max(0, videoProfile.SelectedIndex)],
                VideoEncoderIds[preferredEncoderIndex],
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
            bool version5 = values.Length == 15 && values[0] == "5";
            bool version4 = version5 || (values.Length == 13 && values[0] == "4");
            bool version3 = version4 || (values.Length == 12 && values[0] == "3");
            if ((!version1 && !version2 && !version3) || (values[1] != "0" && values[1] != "1" && values[1] != "2"))
                return false;
            for (int i = 5; i < 9; i++)
                if (values[i] != "0" && values[i] != "1")
                    return false;
            if (version4 && values[12] != "0" && values[12] != "1") return false;
            if (version5 && ((values[13] != "0" && values[13] != "1") || (values[14] != "0" && values[14] != "1")))
                return false;
            if (version3 && values[11] != "0" && values[11] != "1" && !(version4 && values[11] == "2"))
                return false;
            bool hasVideo = version2 || version3;
            int restoredProfile = hasVideo ? Array.IndexOf(VideoProfileIds, values[9]) : 0;
            int restoredEncoder = hasVideo ? Array.IndexOf(VideoEncoderIds, values[10]) : 0;
            if (restoredProfile < 0 || restoredEncoder < 0)
                return false;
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
            meshMode.Checked = values[1] == "2";
            lanMode.Checked = values[1] == "0";
            quickMesh = version4 && values[11] == "2";
            virtualScreen.Checked = version4 && values[12] == "1";
            if (version5)
            {
                systemDesktopMode.Checked = values[13] == "1" && SystemServiceConfigured();
                autoStartHostPending = values[14] == "1";
            }
            autoStartEasyTierPending = version3 && values[11] != "0";
            PopulateAddressList(ip);
            return true;
        }

        private void RestartElevated(bool autoStartEasyTier, bool autoStartHost = false)
        {
            if (administrator || IsHostRunning || stopping)
                return;
            SaveMeshConfig();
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
                    Arguments = RestoreArguments(autoStartEasyTier, autoStartHost),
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
                MessageBox.Show(this, "请先停止主机和内置 EasyTier。");
                return;
            }
            bool configured = MeshLoginConfigured();
            bool serviceInstalled = HasServiceInstallation();
            string loginText = configured ? "关闭专用 Windows 登录" : "启用专用 Windows 登录";
            string serviceText = serviceInstalled ? "卸载锁屏输 PIN 服务" : "安装锁屏输 PIN 服务";
            string operation = null;
            using (var dialog = new Form
            {
                Text = serviceInstalled ? "显示与登录 · " + ServiceStatusText() : "显示与登录",
                Font = Font,
                ClientSize = new Size(496, 296),
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false,
                MinimizeBox = false,
                StartPosition = FormStartPosition.CenterParent,
            })
            {
                var text = new Label
                {
                    Left = 18,
                    Top = 16,
                    Width = 460,
                    Height = 160,
                    Text = "锁屏输 PIN 与 UAC（系统服务）：\r\n启用 LocalSystem 系统服务后，可在原手机 App 内直接看锁屏画面、输入 Windows Hello PIN 解锁并点击 UAC，随时可一键卸载。\r\n\r\n" +
                           "虚拟屏：用于停用实体显示输出。安装驱动可能使画面短暂闪烁。\r\n\r\n" +
                           "专用登录：只向内置 EasyTier 网段开放 TCP 3389，需使用 Windows 账户登录。撤销手机配对不会撤销系统账户。"
                };
                var serviceBtn = new Button { Text = serviceText, Left = 18, Top = 184, Width = 460, Height = 42 };
                var display = new Button { Text = "安装虚拟屏", Left = 18, Top = 236, Width = 176, Height = 42 };
                var login = new Button { Text = loginText, Left = 206, Top = 236, Width = 272, Height = 42 };
                serviceBtn.Click += delegate { operation = serviceInstalled ? "undo-service" : "service"; dialog.DialogResult = DialogResult.OK; dialog.Close(); };
                display.Click += delegate { operation = "display"; dialog.DialogResult = DialogResult.OK; dialog.Close(); };
                login.Click += delegate { operation = configured ? "undo-login" : "login"; dialog.DialogResult = DialogResult.OK; dialog.Close(); };
                dialog.Controls.AddRange(new Control[] { text, serviceBtn, display, login });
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
                        if (!setupExpanded && !pairingExpanded)
                            ClientSize = new Size(ClientSize.Width, BaseClientHeight());
                    }
                    RefreshAddresses();
                    UpdatePermissionLabel();
                    if (result == 0 && operation == "service")
                        note.Text = "安装完成，" + ServiceStatusText() + "。主机未勾选服务模式。";
                    else if (result == 0 && operation == "undo-service")
                        note.Text = "已卸载锁屏输 PIN 服务。";
                    else if (result == -2)
                        note.Text = "未找到 remote-input-setup.exe，请确认程序来自完整的 Windows 发行包。";
                    else
                        note.Text = result == 0 ? "系统配置完成。请重新启动主机。" :
                            result == 3010 ? "Windows 要求重启以完成驱动安装。" : "配置未完成，请检查 Program Files 下 RemoteInput 的安装日志。";
                }
                catch (System.ComponentModel.Win32Exception error)
                {
                    if (!IsDisposed)
                        note.Text = error.NativeErrorCode == 1223 ? "已取消管理员授权。" : error.Message;
                }
                catch (Exception error) { if (!IsDisposed) ShowError(error.Message); }
                finally { loginBindingPending = false; if (!IsDisposed) { UpdatePermissionLabel(); UpdateButtons(); } }
            }
        }

        private bool ValidateVirtualScreen()
        {
            try {
                var check = new ProcessStartInfo(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"remote-input-privacy.exe"),"--check-virtual") {
                    CreateNoWindow = true, UseShellExecute = false
                };
                using (var proc = Process.Start(check))
                {
                    if (proc != null && proc.WaitForExit(5000))
                    {
                        if(proc.ExitCode==0) return true;
                        if(proc.ExitCode==5) {
                            ShowError("Windows 拒绝切换显示器。请在电脑的高级设置中以管理员身份重开后再启动。");
                            return false;
                        }
                    }
                }
            } catch (Exception) { }
            ShowError("虚拟屏未就绪或无法保持主屏分辨率。请检查显示设置和驱动。已取消切换。");
            return false;
        }

        private void StartHost()
        {
            if (IsHostRunning)
                return;

            string directory = AppDomain.CurrentDomain.BaseDirectory;
            string executable = Path.Combine(directory, "remote-input-host.exe");
            if (!File.Exists(executable) || !File.Exists(Path.Combine(directory, "remote-input-bridge.exe")))
            {
                ShowError("请把主机程序和输入组件与启动器放在同一个文件夹。");
                return;
            }
            if (privacy.Checked && virtualScreen.Checked && !demo.Checked && !ValidateVirtualScreen()) return;

            bool useSystemService = UseSystemServiceMode();
            int profileIdx = Math.Max(0, videoProfile.SelectedIndex);
            int encoderIdx = profileIdx == 3 ? 2 : preferredEncoderIndex;
            var argList = new List<string>
            {
                "--stop-on-stdin",
                "--profile", VideoProfileIds[profileIdx],
                "--encoder", VideoEncoderIds[encoderIdx],
            };
            string arguments = "--stop-on-stdin" + VideoArguments();
            bool remote = remoteMode.Checked;
            bool allInterfaces = false;
            int selectedPort = (int)port.Value;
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
                argList.Add("--relay");
                argList.Add(origin);
            }
            else
            {
                var address = addresses.SelectedItem as AddressChoice;
                if (address == null || address.IP == null)
                {
                    ShowError(meshMode.Checked
                        ? "未检测到异地组网网卡。请先启动 EasyTier / Tailscale / ZeroTier 后点击「刷新」。"
                        : "请选择用于连接的网络地址。");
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
                    if (administrator && !firewallReady)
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
                if (File.Exists(Path.Combine(directory, "ffmpeg.exe")))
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
            if (speakerMute.Checked && !demo.Checked)
            {
                arguments += " --allow-speaker-mute";
                argList.Add("--allow-speaker-mute");
            }
            if (privacy.Checked && !demo.Checked)
            {
                if (!File.Exists(Path.Combine(directory, "remote-input-privacy.exe")))
                {
                    ShowError("请把隐私屏组件放到启动器同一文件夹。");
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
                        ? "系统服务模式需要管理员权限，正在以管理员身份重开（重开后请重新填写主机登记密钥并启动）…"
                        : "系统服务模式需要管理员权限，正在以管理员身份重开并自动启动…";
                    RestartElevated(false, !remote);
                    return;
                }
                try
                {
                    Directory.CreateDirectory(Devices);
                }
                catch (Exception ex)
                {
                    ShowError("无法准备设备目录：" + ex.Message);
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
            runningAllInterfaces = allInterfaces;
            runningPort = selectedPort;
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

        private async void StartServiceHost(List<string> argList, string enrollmentKey, bool remote, bool allInterfaces, int selectedPort)
        {
            var session = new ServiceHostSession();
            serviceHost = session;
            runningAllInterfaces = allInterfaces;
            runningPort = selectedPort;
            lastHostError = null;
            pairCode.Clear();
            pageUrl.Clear();
            SetState("● 正在启动", Amber);
            note.Text = remote
                ? "正在通过系统服务向配对服务申请一次性配对码。"
                : "正在通过系统服务启动主机（支持锁屏输 PIN / UAC）。";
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
                SetState("● 已停止", Muted);
                note.Text = "主机已停止。";
            }
            else
            {
                ShowError(lastHostError ?? "系统服务主机异常退出。请检查 Program Files\\RemoteInput\\Service\\service.log 后重试。");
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
            if (line == "控制已连接") { SetState("● 控制中", Green); return; }
            if (line == "控制已暂停") { SetState("● 等待 Windows 确认", Amber); return; }
            if (line == "控制已结束") { SetState("● 等待连接", Green); return; }
            if (line == "手机服务不可用") { mobilePin = null; note.Text = "手机服务不可用，请重新启动主机。"; }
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
                SetState("● 配对码已使用", Green);
                note.Text = "本次连接结束后，主机会生成新的配对码。";
            }
            UpdateButtons();
            UpdateQrCode();
        }

        private void ShowPairCode(string code, bool oneTime)
        {
            pairCode.Text = code;
            lastHostError = null;
            SetState("● 等待连接", Green);
            if (mobilePin == null && !oneTime && !demo.Checked && runningAllInterfaces) {
                note.Text = "仅临时连接可用。请在高级设置中换一个端口，确保下一号端口可用。";
                return;
            }
            if (mobilePin != null)
            {
                if (loginVerified && meshMode.Checked) {
                    note.Text = "专用组网已就绪 · 安卓可选择「连接并控屏」或「Windows 登录与管理」。首次使用点「添加手机」。";
                    return;
                }
                note.Text = "已配对的手机可直接连接。首次使用请点「添加手机」，浏览器请点「临时连接」。";
                return;
            }
            if (oneTime)
            {
                note.Text = "用手机打开页面，输入这次的一次性配对码。";
            }
            else if (meshMode.Checked)
            {
                note.Text = firewallReady
                    ? "让已连入同一异地组网（EasyTier / Tailscale / ZeroTier）的手机打开页面并输入配对码。"
                    : "已启动异地组网主机。若手机连接超时，请先点「放行防火墙」，并确保手机已连入同一组网。";
            }
            else
            {
                var selected = addresses.SelectedItem as AddressChoice;
                if (selected != null && selected.IP != null && !IPAddress.IsLoopback(selected.IP) && !selected.Hotspot)
                {
                    note.Text = firewallReady
                        ? "让手机打开页面并输入配对码。若校园网开启了 AP 客户端隔离导致 IPv4 超时，请优先切换下拉框中的 IPv6 地址（无需重启），或点「开启热点」后刷新。"
                        : "若手机在校园网/公用 Wi-Fi 下打不开页面，请先点「放行防火墙」；若仍超时，通常是校园网开启了 AP 客户端隔离，请优先试 IPv6 地址或点「开启热点」后刷新。";
                }
                else
                {
                    note.Text = "让手机和电脑连同一网络，打开页面后输入配对码。";
                }
            }
            if (demo.Checked)
                note.Text += " 当前是演练模式。";
            else if (!administrator)
                note.Text += " 普通模式遇到管理员游戏时，键鼠会暂停。";
        }

        private static string KnownError(string line)
        {
            if (line.IndexOf("mobile unavailable", StringComparison.OrdinalIgnoreCase) >= 0)
                return "手机配对服务未启动。请检查端口的下一号端口是否被占用。";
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
            if (line.IndexOf("requires running under LocalSystem", StringComparison.OrdinalIgnoreCase) >= 0)
                return "安全桌面模式需要通过系统服务运行，请在「显示与登录」中重新安装锁屏输 PIN 服务。";
            if (line.IndexOf("host-dir.txt", StringComparison.OrdinalIgnoreCase) >= 0 ||
                line.IndexOf("Trusted host directory", StringComparison.OrdinalIgnoreCase) >= 0)
                return "系统服务配置缺失或路径无效，请在「显示与登录」中重新安装锁屏输 PIN 服务。";
            if (line.IndexOf("No active console session", StringComparison.OrdinalIgnoreCase) >= 0)
                return "未检测到活动控制台会话，请确认电脑已进入本地桌面或锁屏界面。";
            if (line.IndexOf("CreateProcessAsUserW", StringComparison.OrdinalIgnoreCase) >= 0)
                return "系统服务无法启动主机进程，请检查 Program Files\\RemoteInput\\Service\\service.log。";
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
                SetState("● 已停止", Muted);
                note.Text = "主机已停止。";
            }
            else
            {
                ShowError(lastHostError ?? "主机异常退出。请检查地址、网络和主机组件后重试。");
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
                SetState("● 正在停止", Amber);
                note.Text = "正在结束连接并释放键鼠。";
                UpdateButtons();
                await Task.Run(delegate { svc.RequestStop(); });
                await Task.Delay(TimeSpan.FromSeconds(10));
                if (!IsDisposed && serviceHost == svc)
                {
                    note.Text = "系统服务响应超时，正在断开连接…";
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
            if (!IsHostRunning)
            {
                StopEasyTier(false);
                return;
            }
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                closeWhenStopped = true;
            }
            StopHost();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                var svc = serviceHost;
                if (svc != null)
                {
                    svc.RequestStop();
                    svc.ForceClose();
                }
                StopEasyTier(false);
            }
            base.Dispose(disposing);
        }

        private void UpdateMode()
        {
            bool remote = remoteMode.Checked;
            bool mesh = meshMode.Checked;
            bool lan = lanMode.Checked;
            lanFields.Visible = !remote;
            meshFields.Visible = mesh;
            remoteFields.Visible = remote;
            if (remote)
            {
                modeTip.Text = "填写自建配对服务的 HTTPS 地址和管理员提供的登记密钥。适合有公网服务器的跨网部署。";
                modeTip.ForeColor = Muted;
            }
            else
            {
                enrollment.Clear();
                var current = addresses.SelectedItem as AddressChoice;
                PopulateAddressList(current == null ? null : current.IP);
                if (mesh)
                    UpdateMeshStatus();
                UpdateLanTip();
            }
            lanMode.BackColor = lan ? Amber : Field;
            lanMode.ForeColor = lan ? Background : Ink;
            meshMode.BackColor = mesh ? Amber : Field;
            meshMode.ForeColor = mesh ? Background : Ink;
            remoteMode.BackColor = remote ? Amber : Field;
            remoteMode.ForeColor = remote ? Background : Ink;
            UpdateButtons();
            UpdateQrCode();
        }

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
                    note.Text = "已切换显示地址（无需重启主机），请用手机打开新地址。";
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
                    modeTip.Text = "未检测到异地组网网卡。不同网络直连推荐：① 电脑与手机安装 EasyTier（国内直连/校园网友好）或 Tailscale 并加入同一网络；② 点上方「刷新」自动识别组网 IP；③ 启动后用手机打开地址即可。点下方「组网教程」查看步骤。";
                    modeTip.ForeColor = Amber;
                }
                else if (!String.IsNullOrEmpty(activeProxyTun))
                {
                    modeTip.Text = "已识别组网地址（" + selected.Name + "）。检测到代理 TUN（" + activeProxyTun + "）正在运行：若手机无法访问，请在代理中放行组网网段或关闭 TUN。";
                    modeTip.ForeColor = Amber;
                }
                else if (!firewallReady)
                {
                    modeTip.Text = "已识别组网地址。请先点下方「放行防火墙」（允许所有网络配置），避免虚拟组网网卡被 Windows 防火墙拦截。";
                    modeTip.ForeColor = Amber;
                }
                else
                {
                    modeTip.Text = "异地组网已就绪：双方无需在同一局域网，只要电脑和手机连入同一组网（EasyTier / Tailscale / ZeroTier），启动后手机打开地址即可低延迟远程控制。";
                    modeTip.ForeColor = Green;
                }
                return;
            }

            if (selected == null || selected.IP == null || IPAddress.IsLoopback(selected.IP))
            {
                modeTip.Text = "仅本机地址，适合先在当前电脑浏览器查看效果。手机连接请选择 Wi-Fi、热点、IPv6 或切换「异地组网」。";
                modeTip.ForeColor = Muted;
            }
            else if (selected.Hotspot)
            {
                modeTip.Text = "已选热点地址（可绕过校园网客户端隔离）。手机连上此热点后即可打开控制页面。";
                modeTip.ForeColor = Green;
            }
            else if (selected.IP.AddressFamily == AddressFamily.InterNetworkV6)
            {
                modeTip.Text = "已选 IPv6 地址。若校园网隔离了 IPv4，可尝试用手机直接打开此 IPv6 地址。";
                modeTip.ForeColor = Muted;
            }
            else if (!String.IsNullOrEmpty(activeProxyTun))
            {
                modeTip.Text = "检测到代理 TUN 模式（" + activeProxyTun + "）正在接管默认路由，可能拦截校园网跨网段访问。建议关闭代理 TUN；若校园网开启了 AP 客户端隔离，请优先试列表中的 IPv6 地址，或点「开启热点」/ 切换「异地组网」。";
                modeTip.ForeColor = Amber;
            }
            else if (!firewallReady)
            {
                modeTip.Text = "校园网/公用 Wi-Fi 可能被防火墙拦截：请先点「放行防火墙」。若仍超时，通常是校园网开启了 AP 客户端隔离，建议优先试 IPv6 地址、点「开启热点」（共享校园网直连），或切换「异地组网」。";
                modeTip.ForeColor = Amber;
            }
            else
            {
                modeTip.Text = "校园网常开启 AP 客户端隔离（学校网络层直接阻断电脑与手机的 IPv4 直连）。若打开超时，请优先试 IPv6 地址、点「开启热点」（电脑热点仍共享校园网，低延迟直连），或切换「异地组网」。";
                modeTip.ForeColor = Muted;
            }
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
                                string tag = hotspot ? "  （热点 · 推荐）" :
                                    isWifi ? "  （Wi-Fi）" :
                                    isEthernet ? "  （有线）" : "";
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
                            "  （IPv6 · 校园网备选）", false, false));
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
                        addresses.Items.Add(new AddressChoice(null, "启动内置 EasyTier（支持 Windows 登录）", 0, "", false, true));
                    foreach (var choice in meshChoices
                        .OrderByDescending(DedicatedAddress)
                        .ThenBy(item => item.Rank)
                        .ThenBy(item => item.Name))
                        addresses.Items.Add(choice);
                    if (addresses.Items.Count == 0)
                        addresses.Items.Add(new AddressChoice(null, "未检测到组网网卡（请先启动 EasyTier / Tailscale 后点刷新）", 99, "", false, true));
                }
                else
                {
                    foreach (var choice in lanChoices
                        .OrderBy(item => item.Rank)
                        .ThenBy(item => item.Name))
                        addresses.Items.Add(choice);
                    addresses.Items.Add(new AddressChoice(IPAddress.Loopback, "仅本机", 5, "", false, false));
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

        private void ConfigureFirewallInteractive()
        {
            string executable = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "remote-input-host.exe");
            if (!File.Exists(executable))
            {
                ShowError("未找到 remote-input-host.exe，无法配置防火墙规则。");
                return;
            }
            if (EnsureFirewallRule(executable, !administrator))
            {
                RefreshFirewallStatus();
                if (!firewallReady)
                    firewallReady = true;
                note.Text = "已添加 Windows 防火墙放行规则（专用/公用网络）。请重新在手机上打开页面。";
                UpdateLanTip();
                UpdateButtons();
            }
            else
            {
                note.Text = "未能添加防火墙规则（可能已取消权限确认）。也可以在 Windows 防火墙中手动允许 remote-input-host.exe 访问公用和专用网络。";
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
                note.Text = "已打开 Windows 移动热点设置。开启热点并让手机连上后，点击地址栏旁的“刷新”即可切换。";
            }
            catch (System.ComponentModel.Win32Exception)
            {
                note.Text = "无法打开热点设置。请在 Windows 设置 -> 网络和 Internet -> 移动热点 中手动开启。";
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
                        note.Text = "已打开异地组网教程（docs\\mesh-vpn.md）。";
                        return;
                    }
                    catch (System.ComponentModel.Win32Exception)
                    {
                        break;
                    }
                }
            }
            MessageBox.Show(this,
                "异地组网快速上手（无需公网服务器）：\r\n\r\n" +
                "推荐方案 A · EasyTier（国内直连 / 校园网友好）：\r\n" +
                "1. 电脑和手机分别安装 EasyTier（easytier.cn）\r\n" +
                "2. 两端输入相同的网络名称和密钥并启动\r\n" +
                "3. 回到本启动器选「异地组网」点「刷新」，启动后手机打开地址即可\r\n\r\n" +
                "推荐方案 B · Tailscale（省心稳定）：\r\n" +
                "1. 电脑和手机安装 Tailscale（tailscale.com）并登录同一账号\r\n" +
                "2. 回到本启动器选「异地组网」点「刷新」即可自动识别 100.x.y.z 地址",
                "异地组网教程",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }

        private static string MeshConfigPath()
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "RemoteInput", "mesh.cfg");
        }

        private void LoadMeshConfig()
        {
            string path = MeshConfigPath();
            if (!File.Exists(path))
                return;
            try
            {
                foreach (string rawLine in File.ReadAllLines(path, Encoding.UTF8))
                {
                    int sep = rawLine.IndexOf('=');
                    if (sep <= 0)
                        continue;
                    string key = rawLine.Substring(0, sep).Trim();
                    string value = rawLine.Substring(sep + 1).Trim();
                    if (key == "network_name")
                        meshName.Text = value;
                    else if (key == "network_secret")
                        meshSecret.Text = value;
                    else if (key == "peers" && value.Length > 0)
                    {
                        if (IsLegacyDeadPeer(value))
                            meshPeers.Text = DefaultEasyTierPeer;
                        else
                            meshPeers.Text = value;
                    }
                    else if (key == "core_path")
                        customEasyTierPath = value;
                }
            }
            catch (IOException)
            {
                // Ignore unreadable config; user can re-enter values.
            }
            catch (UnauthorizedAccessException)
            {
                // Ignore permission errors on local config.
            }
        }

        private static bool IsLegacyDeadPeer(string value)
        {
            string trimmed = (value ?? "").Trim();
            return trimmed.Equals("tcp://public.easytier.top:11010", StringComparison.OrdinalIgnoreCase) ||
                trimmed.Equals("tcp://public.easytier.cn:11010", StringComparison.OrdinalIgnoreCase) ||
                trimmed.Equals("tcp://39.108.52.138:11010", StringComparison.OrdinalIgnoreCase);
        }

        private void SaveMeshConfig()
        {
            try
            {
                string path = MeshConfigPath();
                string dir = Path.GetDirectoryName(path);
                if (!String.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                string[] lines =
                {
                    "network_name=" + meshName.Text.Trim(),
                    "network_secret=" + meshSecret.Text.Trim(),
                    "peers=" + meshPeers.Text.Trim(),
                    "core_path=" + (customEasyTierPath ?? "").Trim(),
                };
                File.WriteAllLines(path, lines, new UTF8Encoding(false));
            }
            catch (IOException)
            {
                // Non-fatal if settings file cannot be persisted.
            }
            catch (UnauthorizedAccessException)
            {
                // Non-fatal if settings file cannot be persisted.
            }
        }

        private static string FindEasyTierCore(string customPath)
        {
            var candidates = new List<string>();
            if (!String.IsNullOrEmpty(customPath))
                candidates.Add(customPath.Trim());
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            candidates.Add(Path.Combine(baseDir, "easytier-core.exe"));
            candidates.Add(Path.Combine(baseDir, "easytier", "easytier-core.exe"));
            string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!String.IsNullOrEmpty(programFiles))
            {
                candidates.Add(Path.Combine(programFiles, "EasyTier", "easytier-core.exe"));
                candidates.Add(Path.Combine(programFiles, "EasyTier GUI", "easytier-core.exe"));
            }
            if (!String.IsNullOrEmpty(programFilesX86))
                candidates.Add(Path.Combine(programFilesX86, "EasyTier", "easytier-core.exe"));
            if (!String.IsNullOrEmpty(localAppData))
            {
                candidates.Add(Path.Combine(localAppData, "Programs", "easytier-gui", "easytier-core.exe"));
                candidates.Add(Path.Combine(localAppData, "Programs", "EasyTier", "easytier-core.exe"));
                candidates.Add(Path.Combine(localAppData, "EasyTier", "easytier-core.exe"));
            }

            foreach (string regDir in FindEasyTierInstallDirsFromRegistry())
                candidates.Add(Path.Combine(regDir, "easytier-core.exe"));

            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string entry in pathEnv.Split(';'))
            {
                string trimmed = entry.Trim().Trim('"');
                if (trimmed.Length > 0)
                    candidates.Add(Path.Combine(trimmed, "easytier-core.exe"));
            }

            for (int i = 0; i < candidates.Count; i++)
            {
                try
                {
                    if (!String.IsNullOrEmpty(candidates[i]) && File.Exists(candidates[i]))
                        return Path.GetFullPath(candidates[i]);
                }
                catch (ArgumentException) { }
                catch (PathTooLongException) { }
            }
            return null;
        }

        private static List<string> FindEasyTierInstallDirsFromRegistry()
        {
            var dirs = new List<string>();
            string[] subKeys =
            {
                @"Software\Microsoft\Windows\CurrentVersion\Uninstall",
                @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall",
            };
            RegistryKey[] roots = { Registry.CurrentUser, Registry.LocalMachine };
            for (int r = 0; r < roots.Length; r++)
            {
                for (int k = 0; k < subKeys.Length; k++)
                {
                    try
                    {
                        using (var parent = roots[r].OpenSubKey(subKeys[k]))
                        {
                            if (parent == null)
                                continue;
                            foreach (string name in parent.GetSubKeyNames())
                            {
                                using (var sub = parent.OpenSubKey(name))
                                {
                                    if (sub == null)
                                        continue;
                                    string displayName = sub.GetValue("DisplayName") as string;
                                    if (String.IsNullOrEmpty(displayName) ||
                                        displayName.IndexOf("easytier", StringComparison.OrdinalIgnoreCase) < 0)
                                        continue;
                                    string loc = sub.GetValue("InstallLocation") as string;
                                    if (!String.IsNullOrEmpty(loc))
                                        dirs.Add(loc.Trim().Trim('"'));
                                    string icon = sub.GetValue("DisplayIcon") as string;
                                    if (!String.IsNullOrEmpty(icon))
                                    {
                                        string iconPath = icon.Trim().Trim('"');
                                        string iconDir = Path.GetDirectoryName(iconPath);
                                        if (!String.IsNullOrEmpty(iconDir))
                                            dirs.Add(iconDir);
                                    }
                                }
                            }
                        }
                    }
                    catch
                    {
                        // Ignore registry access errors.
                    }
                }
            }
            return dirs;
        }

        private static string RandomToken(int length)
        {
            const string alphabet = "abcdefghjkmnpqrstuvwxyz23456789";
            byte[] bytes = new byte[length];
            using (var rng = new RNGCryptoServiceProvider())
                rng.GetBytes(bytes);
            var sb = new StringBuilder(length);
            for (int i = 0; i < length; i++)
                sb.Append(alphabet[bytes[i] % alphabet.Length]);
            return sb.ToString();
        }

        private void GenerateRandomMeshCredentials()
        {
            if (easyTierProcess != null)
                return;
            meshName.Text = "ri-" + RandomToken(6);
            meshSecret.Text = RandomToken(26);
            if (meshPeers.Text.Trim().Length == 0)
                meshPeers.Text = DefaultEasyTierPeer;
            SaveMeshConfig();
            note.Text = "已随机生成 EasyTier 网络名和密钥，点击「复制手机组网参数」可发给手机端填写。";
            UpdateButtons();
        }

        private void ChooseEasyTierCore()
        {
            if (easyTierProcess != null)
                return;
            using (var dialog = new OpenFileDialog
            {
                Title = "选择 easytier-core.exe",
                Filter = "EasyTier 核心程序 (easytier-core.exe)|easytier-core.exe|Windows 程序 (*.exe)|*.exe",
                CheckFileExists = true,
            })
            {
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    customEasyTierPath = dialog.FileName;
                    detectedEasyTierPath = FindEasyTierCore(customEasyTierPath);
                    SaveMeshConfig();
                    UpdateMeshStatus();
                    UpdateButtons();
                    note.Text = "已选定 easytier-core.exe，可以点击「启动内置 EasyTier」。";
                }
            }
        }

        private static string FindEasyTierGui()
        {
            var candidates = new List<string>();
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            candidates.Add(Path.Combine(baseDir, "easytier-gui.exe"));
            string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!String.IsNullOrEmpty(programFiles))
            {
                candidates.Add(Path.Combine(programFiles, "EasyTier GUI", "easytier-gui.exe"));
                candidates.Add(Path.Combine(programFiles, "EasyTier", "easytier-gui.exe"));
            }
            if (!String.IsNullOrEmpty(localAppData))
            {
                candidates.Add(Path.Combine(localAppData, "Programs", "easytier-gui", "easytier-gui.exe"));
                candidates.Add(Path.Combine(localAppData, "EasyTier", "easytier-gui.exe"));
            }
            foreach (string regDir in FindEasyTierInstallDirsFromRegistry())
                candidates.Add(Path.Combine(regDir, "easytier-gui.exe"));

            for (int i = 0; i < candidates.Count; i++)
            {
                try
                {
                    if (!String.IsNullOrEmpty(candidates[i]) && File.Exists(candidates[i]))
                        return Path.GetFullPath(candidates[i]);
                }
                catch (ArgumentException) { }
                catch (PathTooLongException) { }
            }
            return null;
        }

        private bool NeedsBuiltInMesh()
        {
            var selected = addresses.SelectedItem as AddressChoice;
            return meshMode.Checked && easyTierProcess == null && (selected == null || selected.IP == null);
        }

        private static bool DedicatedAddress(AddressChoice choice)
        {
            return choice.Name == "RemoteInput-EasyTier" && choice.IP != null && choice.IP.ToString() == "10.126.126.1";
        }

        private AddressChoice FindActiveEasyTierChoice()
        {
            var dedicated = meshChoices.FirstOrDefault(DedicatedAddress);
            if (dedicated != null) return dedicated;
            for (int i = 0; i < meshChoices.Count; i++)
            {
                if (meshChoices[i].Provider == "EasyTier" && meshChoices[i].IP != null)
                    return meshChoices[i];
            }
            return null;
        }

        private string BuildMeshImportUri(out string hostNote)
        {
            hostNote = null;
            string name = meshName.Text.Trim();
            string secret = meshSecret.Text.Trim();
            string peers = meshPeers.Text.Trim();
            if (name.Length == 0 || secret.Length == 0)
                return null;

            string hostUrl = "";
            var easyTierChoice = FindActiveEasyTierChoice();
            var selected = addresses.SelectedItem as AddressChoice;
            int activePort = IsHostRunning && runningAllInterfaces ? runningPort : (int)port.Value;
            if (easyTierChoice != null)
            {
                hostUrl = "http://" + FormatHostPort(easyTierChoice.IP, activePort);
            }
            else if (pageUrl.TextLength > 0 && meshMode.Checked)
            {
                hostUrl = pageUrl.Text.Trim().TrimEnd('/');
            }
            else if (selected != null && selected.IP != null)
            {
                hostUrl = "http://" + FormatHostPort(selected.IP, activePort);
                if (selected.Provider != "EasyTier")
                    hostNote = "当前未检测到 EasyTier 虚拟 IP，地址暂用 " + selected.Name + "（" + selected.IP + "）。";
            }

            var uri = new StringBuilder("remoteinput://mesh?");
            bool first = true;
            if (hostUrl.Length > 0)
            {
                uri.Append("host=").Append(Uri.EscapeDataString(hostUrl));
                first = false;
            }
            uri.Append(first ? "" : "&").Append("net=").Append(Uri.EscapeDataString(name));
            uri.Append("&sec=").Append(Uri.EscapeDataString(secret));
            if (peers.Length > 0)
                uri.Append("&peer=").Append(Uri.EscapeDataString(peers));
            if (pairCode.TextLength > 0)
                uri.Append("&code=").Append(Uri.EscapeDataString(pairCode.Text.Trim()));
            return uri.ToString();
        }

        private void CopyMeshParameters()
        {
            string hostNote;
            string payload = BuildMeshImportUri(out hostNote);
            if (String.IsNullOrEmpty(payload))
            {
                note.Text = "请先填写 EasyTier 网络名和网络密钥（或点「随机生成」）。";
                return;
            }
            SaveMeshConfig();
            string msg = "已复制一键配置链接（remoteinput://mesh?...），在手机端 App 点「粘贴一键配置」即可。";
            if (!String.IsNullOrEmpty(hostNote))
                msg += " " + hostNote;
            Copy(payload, msg);
        }

        private void ToggleEasyTier()
        {
            if (easyTierProcess != null)
            {
                StopEasyTier(true);
                return;
            }
            detectedEasyTierPath = FindEasyTierCore(customEasyTierPath);
            detectedEasyTierGuiPath = FindEasyTierGui();
            if (String.IsNullOrEmpty(detectedEasyTierPath) && !String.IsNullOrEmpty(detectedEasyTierGuiPath))
            {
                try
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = detectedEasyTierGuiPath,
                        WorkingDirectory = Path.GetDirectoryName(detectedEasyTierGuiPath),
                        UseShellExecute = true,
                    });
                    note.Text = "已打开本机 EasyTier GUI。加入网络后回到本窗口点「刷新」即可自动识别虚拟 IP。";
                    meshStatus.Text = "● 已打开外部 EasyTier GUI，入网后请点上方「刷新」。";
                    meshStatus.ForeColor = Amber;
                }
                catch (System.ComponentModel.Win32Exception)
                {
                    note.Text = "无法打开 EasyTier GUI（" + detectedEasyTierGuiPath + "），请手动启动或点「选择程序」指定 easytier-core.exe。";
                }
                return;
            }
            StartEasyTier();
        }

        private static bool ParseEasyTierPeers(string raw, out List<string> peers)
        {
            peers = new List<string>();
            if (String.IsNullOrEmpty(raw))
                return true;
            string[] parts = raw.Split(new[] { ',', ';', ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string item = parts[i].Trim();
                if (!Regex.IsMatch(item, @"\A(tcp|udp|wg|ws|wss|http|https)://[^\s""'\\]+\z", RegexOptions.IgnoreCase))
                    return false;
                peers.Add(item);
            }
            return true;
        }

        private void ShowMeshError(string message)
        {
            meshStatus.Text = "● " + message;
            meshStatus.ForeColor = Red;
            note.Text = message;
        }

        private void StartEasyTier()
        {
            if (easyTierProcess != null)
                return;
            detectedEasyTierPath = FindEasyTierCore(customEasyTierPath);
            if (String.IsNullOrEmpty(detectedEasyTierPath))
            {
                ShowMeshError("未找到独立 easytier-core.exe：请点「选择程序」指定，或直接使用 EasyTier GUI 入网后点「刷新」。");
                return;
            }
            string name = meshName.Text.Trim();
            string secret = meshSecret.Text.Trim();
            if (name.Length == 0 || secret.Length == 0)
            {
                ShowMeshError("请先填写 EasyTier 网络名和网络密钥（或点「随机生成」一键生成）。");
                return;
            }
            if (!Regex.IsMatch(name, @"\A[A-Za-z0-9._-]{1,64}\z") ||
                !Regex.IsMatch(secret, @"\A[A-Za-z0-9._-]{1,64}\z"))
            {
                ShowMeshError("网络名和网络密钥仅支持字母、数字、点、下划线和短横线（1-64位）。");
                return;
            }
            List<string> peers;
            if (!ParseEasyTierPeers(meshPeers.Text.Trim(), out peers))
            {
                ShowMeshError("公共节点格式无效，例如 " + DefaultEasyTierPeer + "（多个节点用逗号分隔）。");
                return;
            }
            SaveMeshConfig();

            if (!administrator)
            {
                if (IsHostRunning)
                {
                    ShowMeshError("内置 EasyTier 需要管理员权限创建虚拟网卡。请先停止主机，再点「启动内置 EasyTier」。");
                    return;
                }
                note.Text = "内置 EasyTier 需要管理员权限创建虚拟网卡，正在以管理员身份重开并自动启动…";
                RestartElevated(true);
                return;
            }

            var args = new StringBuilder();
            if (MeshLoginConfigured())
            {
                if (NetworkInterface.GetAllNetworkInterfaces().Any(n => n.OperationalStatus == OperationalStatus.Up &&
                    n.GetIPProperties().UnicastAddresses.Any(a => IsEasyTierDefaultV4(a.Address)))) {
                    ShowMeshError("专用组网地址 10.126.126.0/24 与活动网卡冲突，未启动远程登录。");
                    return;
                }
                args.Append("--dev-name RemoteInput-EasyTier --ipv4 10.126.126.1/24 --disable-upnp true ");
            }
            else args.Append("-d ");
            args.Append("--network-name ").Append(name);
            for (int i = 0; i < peers.Count; i++)
                args.Append(" -p ").Append(peers[i]);

            string workDir = Path.GetDirectoryName(detectedEasyTierPath);
            var info = new ProcessStartInfo(detectedEasyTierPath, args.ToString())
            {
                WorkingDirectory = String.IsNullOrEmpty(workDir) ? AppDomain.CurrentDomain.BaseDirectory : workDir,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            info.EnvironmentVariables["ET_NETWORK_SECRET"] = secret;
            lastEasyTierError = null;
            var proc = new Process { StartInfo = info };
            proc.OutputDataReceived += delegate { };
            proc.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e)
            {
                if (!String.IsNullOrEmpty(e.Data))
                    lastEasyTierError = e.Data.Trim();
            };
            try
            {
                if (!proc.Start())
                    throw new InvalidOperationException("easytier-core did not start.");
            }
            catch (Exception ex)
            {
                proc.Dispose();
                ShowMeshError("无法启动 easytier-core.exe：" + ex.Message);
                return;
            }

            loginBindingPending = MeshLoginConfigured();
            loginVerified = false;
            easyTierProcess = proc;
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();
            WatchEasyTier(proc);
            meshStatus.Text = "● 正在启动内置 EasyTier 并等待分配虚拟 IP…";
            meshStatus.ForeColor = Amber;
            note.Text = "已启动内置 EasyTier（网络：" + name + "），正在等待虚拟网卡就绪…";
            UpdateButtons();
            PollEasyTierAddress(proc);
        }

        private async void PollEasyTierAddress(Process proc)
        {
            for (int i = 0; i < 24; i++)
            {
                await Task.Delay(500);
                if (IsDisposed || easyTierProcess != proc)
                    return;
                RefreshAddresses();
                var et = FindActiveEasyTierChoice();
                if (et != null)
                {
                    if (MeshLoginConfigured() && !DedicatedAddress(et)) continue;
                    for (int j = 0; j < addresses.Items.Count; j++)
                    {
                        var item = addresses.Items[j] as AddressChoice;
                        if (item != null && item.IP != null && item.IP.Equals(et.IP))
                        {
                            addresses.SelectedIndex = j;
                            break;
                        }
                    }
                    if (MeshLoginConfigured())
                    {
                        note.Text = "正在核对专用 Windows 登录网卡和防火墙…";
                        int result;
                        try { result = await Task.Run(() => RunSystemSetup("refresh")); }
                        catch (Exception) { result = -1; }
                        if (IsDisposed || easyTierProcess != proc) return;
                        loginBindingPending = false;
                        loginVerified = result == 0;
                        if (!loginVerified)
                        {
                            quickMesh = false;
                            UpdateButtons();
                            ShowMeshError("专用登录检查失败。可再次点启动主机仅使用串流，请检查系统配置日志。");
                            return;
                        }
                    }
                    meshStatus.Text = "● 内置 EasyTier 已就绪 · " + et.IP;
                    meshStatus.ForeColor = Green;
                    note.Text = "EasyTier 已就绪 · " + et.IP;
                    if (quickMesh && meshMode.Checked && !IsHostRunning) { quickMesh = false; StartHost(); }
                    UpdateButtons();
                    UpdateQrCode();
                    return;
                }
            }
            if (!IsDisposed && easyTierProcess == proc)
            {
                loginBindingPending = false;
                UpdateButtons();
                quickMesh = false;
                note.Text = "组网地址尚未就绪，请打开高级设置检查节点并刷新。";
                meshStatus.Text = "● 内置 EasyTier 运行中，暂未检测到 EasyTier 虚拟 IP（请检查公共节点是否可达后点「刷新」）。";
                meshStatus.ForeColor = Amber;
            }
        }

        private async void WatchEasyTier(Process proc)
        {
            int code = await Task.Run(delegate
            {
                try
                {
                    proc.WaitForExit();
                    return proc.ExitCode;
                }
                catch
                {
                    return -1;
                }
            });
            if (IsDisposed)
            {
                try { proc.Dispose(); } catch { }
                return;
            }
            if (easyTierProcess == proc)
            {
                easyTierProcess = null;
                loginBindingPending = loginVerified = false;
                try { proc.Dispose(); } catch { }
                RefreshAddresses();
                if (code != 0)
                {
                    string detail = String.IsNullOrEmpty(lastEasyTierError)
                        ? ("内置 EasyTier 异常退出（退出码 " + code + "），请确认 wintun.dll 与参数正确。")
                        : ("内置 EasyTier 退出：" + lastEasyTierError);
                    ShowMeshError(detail);
                }
                else
                {
                    UpdateMeshStatus();
                }
                UpdateButtons();
                UpdateQrCode();
            }
        }

        private void StopEasyTier(bool updateUi)
        {
            var proc = easyTierProcess;
            easyTierProcess = null;
            loginBindingPending = loginVerified = false;
            if (proc != null)
            {
                try
                {
                    if (!proc.HasExited)
                    {
                        proc.Kill();
                        proc.WaitForExit(2000);
                    }
                }
                catch
                {
                    // Ignore already-exited or inaccessible process errors.
                }
                finally
                {
                    try { proc.Dispose(); } catch { }
                }
            }
            if (updateUi && !IsDisposed)
            {
                RefreshAddresses();
                UpdateMeshStatus();
                UpdateButtons();
                UpdateQrCode();
                note.Text = "已停止内置 EasyTier。";
            }
        }

        private void UpdateMeshStatus()
        {
            if (easyTierProcess != null)
            {
                var et = FindActiveEasyTierChoice();
                if (et != null)
                {
                    meshStatus.Text = "● 内置 EasyTier 运行中 · " + et.IP;
                    meshStatus.ForeColor = Green;
                }
                else
                {
                    meshStatus.Text = "● 内置 EasyTier 正在连接并等待分配虚拟 IP…";
                    meshStatus.ForeColor = Amber;
                }
                return;
            }
            var activeEasyTier = FindActiveEasyTierChoice();
            if (activeEasyTier != null)
            {
                meshStatus.Text = "● 检测到外部 EasyTier 已运行（" + activeEasyTier.IP + "），可直接启动主机；若改用内置 EasyTier 请先关闭外部 GUI。";
                meshStatus.ForeColor = Green;
                return;
            }
            detectedEasyTierPath = FindEasyTierCore(customEasyTierPath);
            detectedEasyTierGuiPath = FindEasyTierGui();
            if (!String.IsNullOrEmpty(detectedEasyTierPath))
            {
                meshStatus.Text = "已找到 easytier-core.exe，填写网络名/密钥后点「启动内置 EasyTier」即可一键组网。";
                meshStatus.ForeColor = Muted;
            }
            else if (!String.IsNullOrEmpty(detectedEasyTierGuiPath))
            {
                meshStatus.Text = "本机安装的是 EasyTier GUI（不含独立 easytier-core.exe）。请点「打开 EasyTier GUI」入网后点刷新，或点「选择程序」指定 easytier-core.exe。";
                meshStatus.ForeColor = Amber;
            }
            else
            {
                meshStatus.Text = "未找到 easytier-core.exe：可点「选择程序」指定路径，或先启动外部 EasyTier GUI / Tailscale 后点「刷新」。";
                meshStatus.ForeColor = Muted;
            }
        }

        private void UpdateQrCode()
        {
            string payload = "";
            string caption = "将页面地址和配对码交给你允许控制这台电脑的人。";
            if (remoteMode.Checked)
            {
                if (pageUrl.TextLength > 0)
                {
                    payload = pageUrl.Text.Trim();
                    caption = "手机扫描右侧二维码打开跨网配对页面（点击二维码可放大）。";
                }
            }
            else if (meshMode.Checked)
            {
                string hostNote;
                string meshUri = BuildMeshImportUri(out hostNote);
                if (!String.IsNullOrEmpty(meshUri))
                {
                    payload = meshUri;
                    caption = "用手机「远程互联」App 点「扫码导入」扫右侧二维码即可一键配置（点击放大）。";
                    if (!String.IsNullOrEmpty(hostNote))
                        caption = hostNote + "（点击二维码可放大）";
                }
                else if (pageUrl.TextLength > 0)
                {
                    payload = pageUrl.Text.Trim();
                    caption = "填写上方 EasyTier 网络名/密钥后，右侧二维码将升级为一键组网导入码（点击放大）。";
                }
                else
                {
                    caption = "填写上方网络名与密钥（或点「随机生成」）后，右侧将自动生成手机 App 扫码导入二维码。";
                }
            }
            else
            {
                string url = pageUrl.Text.Trim();
                if (url.Length == 0)
                {
                    var selected = addresses.SelectedItem as AddressChoice;
                    if (selected != null && selected.IP != null && !IPAddress.IsLoopback(selected.IP))
                        url = "http://" + FormatHostPort(selected.IP, (int)port.Value) + "/";
                }
                if (url.Length > 0)
                {
                    payload = url;
                    caption = "手机浏览器或「远程互联」App 扫右侧二维码即可打开控制页（点击二维码可放大）。";
                }
            }

            qrCaption.Text = caption;
            if (payload == currentQrPayload)
                return;
            currentQrPayload = payload;
            var oldImage = qrBox.Image;
            qrBox.Image = null;
            if (oldImage != null)
                oldImage.Dispose();
            if (payload.Length == 0)
                return;
            try
            {
                qrBox.Image = QrCode.RenderBitmap(payload, 4, 4);
            }
            catch
            {
                // Payload exceeded max supported QR version.
            }
        }

        private void AddDevice()
        {
            if (mobilePin == null || runningPort >= 65535) return;
            string path = null;
            try
            {
                RefreshAddresses();
                var selected = addresses.SelectedItem as AddressChoice;
                if (selected == null || selected.IP == null) { ShowError("主机网卡已变化，请检查组网状态。"); return; }
                var mesh = meshMode.Checked ? FindActiveEasyTierChoice() : null;
                var lan = lanChoices.OrderBy(c => c.Rank).FirstOrDefault(c => c.IP != null && c.IP.AddressFamily == AddressFamily.InterNetwork && !c.Virtual && !IPAddress.IsLoopback(c.IP));
                var target = (mesh == null ? selected : mesh).IP;
                byte[] raw = new byte[32];
                using (var rng = new RNGCryptoServiceProvider()) rng.GetBytes(raw);
                string invite = Convert.ToBase64String(raw).TrimEnd('=').Replace('+','-').Replace('/','_');
                using (var hash = SHA256.Create())
                    path = Path.Combine(Devices, BitConverter.ToString(hash.ComputeHash(Encoding.ASCII.GetBytes(invite))).Replace("-", "").ToLowerInvariant() + ".invite");
                string payload = "remoteinput://mesh?host=" + Uri.EscapeDataString("http://" + FormatHostPort(target, runningPort))
                    + "&pin=" + mobilePin + "&invite=" + invite;
                if (mesh != null && meshName.TextLength > 0 && meshSecret.TextLength > 0)
                {
                    payload += "&net=" + Uri.EscapeDataString(meshName.Text.Trim()) + "&sec=" + Uri.EscapeDataString(meshSecret.Text.Trim());
                    if (meshPeers.Text.Trim() != DefaultEasyTierPeer) payload += "&peer=" + Uri.EscapeDataString(meshPeers.Text.Trim());
                    if (lan != null && !lan.IP.Equals(mesh.IP)) payload += "&lan=" + lan.IP;
                }
                File.WriteAllText(path, "安卓手机 · " + DateTime.Now.ToString("MM-dd HH:mm:ss"));
                try { ShowEnlargedQr(payload, path); }
                finally { File.Delete(path); }
            }
            catch (Exception e) { ShowError("无法添加手机：" + e.Message); }
        }

        private void ManageDevices()
        {
            try
            {
                Directory.CreateDirectory(Devices);
                using (var dialog = new Form { Text = "已配对设备", ClientSize = new Size(410,260), StartPosition = FormStartPosition.CenterParent, Font = Font })
                using (var list = new ListBox { Dock = DockStyle.Fill })
                using (var revoke = new Button { Dock = DockStyle.Bottom, Height = 44, Text = "撤销所选手机的控制权限" })
                {
                    var files = Directory.GetFiles(Devices, "*.device");
                    foreach (var file in files) list.Items.Add(File.ReadAllText(file) + "  ·  " + Path.GetFileName(file).Substring(0,6));
                    if (files.Length == 0) { list.Items.Add("暂无设备。启动主机后点「添加手机」。"); revoke.Enabled = false; }
                    revoke.Click += delegate {
                        if (list.SelectedIndex < 0 || MessageBox.Show(dialog, "撤销后需要重新扫码。继续吗？", "撤销授权", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                        try { File.Delete(files[list.SelectedIndex]); dialog.Close(); }
                        catch (Exception e) { MessageBox.Show(dialog,e.Message); }
                    };
                    dialog.Controls.Add(list);
                    dialog.Controls.Add(revoke);
                    dialog.ShowDialog(this);
                }
            }
            catch (Exception e) { ShowError(e.Message); }
        }

        private void ShowEnlargedQr() { ShowEnlargedQr(currentQrPayload, null); }

        private void ShowEnlargedQr(string currentQrPayload, string pending)
        {
            if (String.IsNullOrEmpty(currentQrPayload))
                return;
            Bitmap large;
            try
            {
                large = QrCode.RenderBitmap(currentQrPayload, 7, 4);
            }
            catch
            {
                ShowError("二维码内容过长，请缩短自定义节点列表。");
                return;
            }
            using (large)
            using (var dialog = new Form
            {
                Text = "扫码连接 · 远程互联",
                StartPosition = FormStartPosition.CenterParent,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false,
                MinimizeBox = false,
                BackColor = Background,
                ForeColor = Ink,
                ClientSize = new Size(400, 445),
                Font = Font,
            })
            {
                var pic = new PictureBox
                {
                    Image = large,
                    SizeMode = PictureBoxSizeMode.Zoom,
                    BackColor = Color.White,
                    Location = new Point(20, 16),
                    Size = new Size(360, 360),
                };
                var tip = new Label
                {
                    Text = pending != null ? "用安卓 App 扫码并连接，授权长期控制。两分钟内有效，请勿分享。" : meshMode.Checked
                        ? "请用手机「远程互联」App 点「扫码导入」扫描此二维码。"
                        : "请用手机浏览器或「远程互联」App 扫描此二维码。",
                    ForeColor = Muted,
                    Location = new Point(20, 386),
                    Size = new Size(360, 48),
                    TextAlign = ContentAlignment.MiddleCenter,
                };
                dialog.Controls.Add(pic);
                dialog.Controls.Add(tip);
                using (var timer = new Timer { Interval = 500 })
                {
                    DateTime expires = DateTime.UtcNow.AddMinutes(2);
                    if (pending != null)
                    {
                        timer.Tick += delegate {
                            if (!File.Exists(pending) || DateTime.UtcNow >= expires || !IsHostRunning) dialog.Close();
                        };
                        timer.Start();
                    }
                    dialog.ShowDialog(this);
                }
            }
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
            bool isIp = IPAddress.TryParse(uri.DnsSafeHost, out ip);
            bool loopback = isIp ? IPAddress.IsLoopback(ip) :
                String.Equals(uri.DnsSafeHost, "localhost", StringComparison.OrdinalIgnoreCase);
            if (uri.Scheme != Uri.UriSchemeHttps &&
                !(uri.Scheme == Uri.UriSchemeHttp && allowLocalHttp &&
                  (loopback || (allowPrivateHttp && isIp && IsAllowedLanHttpIP(ip)))))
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
            bool idle = !IsHostRunning;
            bool meshRunning = easyTierProcess != null;
            bool serviceReady = SystemServiceConfigured();
            bool canSwitchAddress = idle || (!stopping && runningAllInterfaces);
            var selected = addresses.SelectedItem as AddressChoice;
            bool hasValidAddress = remoteMode.Checked || (selected != null && selected.IP != null);
            if (!serviceReady && systemDesktopMode.Checked)
                systemDesktopMode.Checked = false;
            systemDesktopMode.Visible = serviceReady;
            systemDesktopMode.Enabled = idle && serviceReady && !demo.Checked;
            start.Visible = idle;
            stop.Visible = !idle;
            addPhone.Visible = !idle && !remoteMode.Checked && !demo.Checked;
            start.Enabled = idle && !loginBindingPending && (hasValidAddress || (meshMode.Checked && !meshRunning));
            start.Text = NeedsBuiltInMesh() ? "组网并启动" : "启动主机";
            addPhone.Enabled = !idle && !stopping && mobilePin != null && runningAllInterfaces;
            virtualScreen.Enabled = idle && !demo.Checked && !remoteMode.Checked;
            virtualScreen.Visible = privacy.Checked && !remoteMode.Checked;
            if (remoteMode.Checked && virtualScreen.Checked) { virtualScreen.Checked = false; privacy.Checked = false; }
            stop.Enabled = !idle && !stopping;
            allowFirewall.Visible = !remoteMode.Checked && !firewallReady;
            allowFirewall.Enabled = !stopping;
            openHotspot.Visible = lanMode.Checked && !HasHotspotCandidate();
            openHotspot.Enabled = !stopping;
            meshGuide.Visible = meshMode.Checked;
            meshGuide.Enabled = !stopping;
            toggleEasyTier.Text = meshRunning ? "停止 EasyTier" :
                (String.IsNullOrEmpty(detectedEasyTierPath) && !String.IsNullOrEmpty(detectedEasyTierGuiPath))
                    ? "打开 EasyTier GUI"
                    : "启动内置 EasyTier";
            toggleEasyTier.Enabled = !stopping && !loginBindingPending;
            meshName.Enabled = meshSecret.Enabled = meshPeers.Enabled = randomMesh.Enabled = chooseEasyTier.Enabled = !meshRunning;
            copyMeshParams.Enabled = !stopping;
            elevate.Enabled = idle && !administrator;
            lanMode.Enabled = meshMode.Enabled = remoteMode.Enabled = port.Enabled =
                relay.Enabled = enrollment.Enabled = demo.Enabled = idle;
            addresses.Enabled = refresh.Enabled = canSwitchAddress;
            audio.Enabled = idle;
            videoProfile.Enabled = idle;
            videoEncoder.Enabled = idle && videoProfile.SelectedIndex != 3;
            privacy.Enabled = speakerMute.Enabled = idle && !demo.Checked;
            chooseGame.Enabled = clearGame.Enabled = idle && !demo.Checked && !UseSystemServiceMode();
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

        private static TableLayoutPanel VideoRow(string caption, ComboBox choice)
        {
            var row = Grid(2, Panel);
            row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            var label = Caption(caption);
            label.Anchor = AnchorStyles.Left;
            row.Controls.Add(label, 0, 0);
            row.Controls.Add(choice, 1, 0);
            return row;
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

        private static FlowLayoutPanel WrappingRow(params Control[] items)
        {
            var row = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Dock = DockStyle.Top,
                WrapContents = true,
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

        private struct ServiceExitResult
        {
            internal int ExitCode;
            internal string StartupError;
        }

        private sealed class ServiceHostSession : IDisposable
        {
            private readonly object _pipeLock = new object();
            private readonly object _writeLock = new object();
            private NamedPipeClientStream _pipe;
            private int _stopRequested;
            private int _disposed;

            internal ServiceExitResult Run(List<string> args, string enrollmentKey, Action<string, bool> onLine)
            {
                string serviceError;
                if (!EnsureServiceRunning(out serviceError))
                    return new ServiceExitResult { ExitCode = 1, StartupError = serviceError };

                if (System.Threading.Volatile.Read(ref _stopRequested) != 0)
                    return new ServiceExitResult { ExitCode = 0 };

                NamedPipeClientStream pipe = null;
                string connectError;
                if (!ConnectPipeWithRetry(out pipe, out connectError))
                    return new ServiceExitResult { ExitCode = 1, StartupError = connectError };

                lock (_pipeLock)
                {
                    if (System.Threading.Volatile.Read(ref _disposed) != 0 || System.Threading.Volatile.Read(ref _stopRequested) != 0)
                    {
                        try { pipe.Dispose(); } catch { }
                        return new ServiceExitResult { ExitCode = 0 };
                    }
                    _pipe = pipe;
                }

                var utf8 = new UTF8Encoding(false);
                try
                {
                    if (!String.IsNullOrEmpty(enrollmentKey))
                    {
                        string envLine = "ENV_ENROLLMENT " + Convert.ToBase64String(utf8.GetBytes(enrollmentKey));
                        SendRawLine(pipe, utf8, envLine);
                    }
                    string argsPayload = Convert.ToBase64String(utf8.GetBytes(String.Join("\n", args.ToArray())));
                    SendRawLine(pipe, utf8, "START " + argsPayload);
                }
                catch (Exception ex)
                {
                    return new ServiceExitResult { ExitCode = 1, StartupError = "向系统服务发送启动指令失败：" + ex.Message };
                }

                int exitCode = -1;
                bool receivedExit = false;
                try
                {
                    using (var reader = new StreamReader(pipe, utf8, false, 4096, true))
                    {
                        while (true)
                        {
                            string line = reader.ReadLineAsync().GetAwaiter().GetResult();
                            if (line == null)
                                break;
                            if (line.StartsWith("OUT ", StringComparison.Ordinal))
                            {
                                onLine(line.Substring(4), false);
                            }
                            else if (line.StartsWith("ERR ", StringComparison.Ordinal))
                            {
                                onLine(line.Substring(4), true);
                            }
                            else if (line.StartsWith("EXIT ", StringComparison.Ordinal))
                            {
                                int parsed;
                                if (Int32.TryParse(line.Substring(5).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                                    exitCode = parsed;
                                else
                                    exitCode = 1;
                                receivedExit = true;
                                break;
                            }
                        }
                    }
                }
                catch (Exception)
                {
                    if (System.Threading.Volatile.Read(ref _stopRequested) != 0)
                        return new ServiceExitResult { ExitCode = 0 };
                    return new ServiceExitResult { ExitCode = -1 };
                }

                if (!receivedExit && System.Threading.Volatile.Read(ref _stopRequested) != 0)
                    exitCode = 0;

                return new ServiceExitResult { ExitCode = exitCode };
            }

            private bool EnsureServiceRunning(out string error)
            {
                error = null;
                try
                {
                    using (var sc = new System.ServiceProcess.ServiceController(SystemServiceName))
                    {
                        var status = sc.Status;
                        if (status == System.ServiceProcess.ServiceControllerStatus.StopPending)
                        {
                            sc.WaitForStatus(System.ServiceProcess.ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(8));
                            status = sc.Status;
                        }
                        if (status == System.ServiceProcess.ServiceControllerStatus.Stopped)
                        {
                            sc.Start();
                            sc.WaitForStatus(System.ServiceProcess.ServiceControllerStatus.Running, TimeSpan.FromSeconds(10));
                        }
                        else if (status == System.ServiceProcess.ServiceControllerStatus.StartPending)
                        {
                            sc.WaitForStatus(System.ServiceProcess.ServiceControllerStatus.Running, TimeSpan.FromSeconds(10));
                        }
                        sc.Refresh();
                        if (sc.Status != System.ServiceProcess.ServiceControllerStatus.Running)
                        {
                            error = "系统服务 RemoteInputHostService 未能进入运行状态（当前：" + sc.Status + "）。";
                            return false;
                        }
                        return true;
                    }
                }
                catch (InvalidOperationException)
                {
                    error = "未找到系统服务 RemoteInputHostService，请在「显示与登录」中重新安装锁屏输 PIN 服务。";
                    return false;
                }
                catch (System.ServiceProcess.TimeoutException)
                {
                    error = "启动系统服务 RemoteInputHostService 超时，请检查系统事件日志或重新安装服务。";
                    return false;
                }
                catch (Exception ex)
                {
                    error = "无法启动系统服务：" + ex.Message;
                    return false;
                }
            }

            private bool ConnectPipeWithRetry(out NamedPipeClientStream pipe, out string error)
            {
                pipe = null;
                error = null;
                var sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < 4000 && System.Threading.Volatile.Read(ref _stopRequested) == 0)
                {
                    var candidate = new NamedPipeClientStream(".", SystemServicePipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
                    try
                    {
                        candidate.Connect(1000);
                        pipe = candidate;
                        return true;
                    }
                    catch (UnauthorizedAccessException)
                    {
                        candidate.Dispose();
                        error = "无权连接系统服务管道，请以管理员身份运行启动器。";
                        return false;
                    }
                    catch (TimeoutException)
                    {
                        candidate.Dispose();
                        System.Threading.Thread.Sleep(200);
                    }
                    catch (IOException)
                    {
                        candidate.Dispose();
                        System.Threading.Thread.Sleep(200);
                    }
                    catch (Exception ex)
                    {
                        candidate.Dispose();
                        error = "连接系统服务失败：" + ex.Message;
                        return false;
                    }
                }
                if (System.Threading.Volatile.Read(ref _stopRequested) != 0)
                    return false;
                error = "连接系统服务超时（可能已有另一个主机实例正在运行）。";
                return false;
            }

            private void SendRawLine(NamedPipeClientStream pipe, Encoding utf8, string line)
            {
                lock (_writeLock)
                {
                    byte[] bytes = utf8.GetBytes(line + "\n");
                    pipe.WriteAsync(bytes, 0, bytes.Length).GetAwaiter().GetResult();
                    pipe.FlushAsync().GetAwaiter().GetResult();
                }
            }

            internal void RequestStop()
            {
                System.Threading.Interlocked.Exchange(ref _stopRequested, 1);
                NamedPipeClientStream pipe;
                lock (_pipeLock)
                    pipe = _pipe;
                if (pipe == null)
                    return;
                try
                {
                    if (pipe.IsConnected)
                        SendRawLine(pipe, new UTF8Encoding(false), "STOP");
                }
                catch
                {
                    // Pipe may already be closed.
                }
            }

            internal void ForceClose()
            {
                System.Threading.Interlocked.Exchange(ref _stopRequested, 1);
                NamedPipeClientStream pipe;
                lock (_pipeLock)
                {
                    pipe = _pipe;
                    _pipe = null;
                }
                if (pipe != null)
                {
                    try { pipe.Dispose(); } catch { }
                }
            }

            public void Dispose()
            {
                if (System.Threading.Interlocked.Exchange(ref _disposed, 1) != 0)
                    return;
                ForceClose();
            }
        }
    }

    // Pure C# ISO/IEC 18004 QR Code encoder (Byte mode UTF-8, ECC Level L, Versions 1-14).
    internal static class QrCode
    {
        private struct VersionSpec
        {
            internal int DataBytes;
            internal int EcPerBlock;
            internal int Group1Blocks;
            internal int Group1Data;
            internal int Group2Blocks;
            internal int Group2Data;
            internal int[] Alignments;

            internal VersionSpec(int dataBytes, int ecPerBlock, int g1Blocks, int g1Data, int g2Blocks, int g2Data, int[] alignments)
            {
                DataBytes = dataBytes;
                EcPerBlock = ecPerBlock;
                Group1Blocks = g1Blocks;
                Group1Data = g1Data;
                Group2Blocks = g2Blocks;
                Group2Data = g2Data;
                Alignments = alignments;
            }
        }

        private static readonly VersionSpec[] Specs =
        {
            new VersionSpec(0, 0, 0, 0, 0, 0, new int[0]),
            new VersionSpec(19, 7, 1, 19, 0, 0, new int[0]),
            new VersionSpec(34, 10, 1, 34, 0, 0, new[] { 6, 18 }),
            new VersionSpec(55, 15, 1, 55, 0, 0, new[] { 6, 22 }),
            new VersionSpec(80, 20, 1, 80, 0, 0, new[] { 6, 26 }),
            new VersionSpec(108, 26, 1, 108, 0, 0, new[] { 6, 30 }),
            new VersionSpec(136, 18, 2, 68, 0, 0, new[] { 6, 34 }),
            new VersionSpec(156, 20, 2, 78, 0, 0, new[] { 6, 22, 38 }),
            new VersionSpec(194, 24, 2, 97, 0, 0, new[] { 6, 24, 42 }),
            new VersionSpec(232, 30, 2, 116, 0, 0, new[] { 6, 26, 46 }),
            new VersionSpec(274, 18, 2, 68, 2, 69, new[] { 6, 28, 50 }),
            new VersionSpec(324, 20, 4, 81, 0, 0, new[] { 6, 30, 54 }),
            new VersionSpec(370, 24, 2, 92, 2, 93, new[] { 6, 32, 58 }),
            new VersionSpec(428, 26, 4, 107, 0, 0, new[] { 6, 34, 62 }),
            new VersionSpec(461, 30, 3, 115, 1, 116, new[] { 6, 26, 46, 66 }),
        };

        internal static Bitmap RenderBitmap(string text, int scale, int quietZone)
        {
            bool[,] modules = Encode(text);
            int size = modules.GetLength(0);
            int total = (size + quietZone * 2) * scale;
            var bmp = new Bitmap(total, total);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.White);
                using (var brush = new SolidBrush(Color.Black))
                {
                    for (int r = 0; r < size; r++)
                    {
                        for (int c = 0; c < size; c++)
                        {
                            if (modules[r, c])
                                g.FillRectangle(brush, (c + quietZone) * scale, (r + quietZone) * scale, scale, scale);
                        }
                    }
                }
            }
            return bmp;
        }

        internal static bool[,] Encode(string text)
        {
            byte[] data = Encoding.UTF8.GetBytes(text ?? "");
            int version = SelectVersion(data.Length);
            VersionSpec spec = Specs[version];
            byte[] codewords = BuildCodewords(data, version, spec);

            int size = version * 4 + 17;
            bool[,] isFunction = new bool[size, size];
            bool[,] baseModules = new bool[size, size];
            DrawFunctionPatterns(baseModules, isFunction, version, spec);
            PlaceDataBits(baseModules, isFunction, codewords);

            int bestPenalty = Int32.MaxValue;
            bool[,] bestMatrix = null;
            for (int mask = 0; mask < 8; mask++)
            {
                bool[,] candidate = (bool[,])baseModules.Clone();
                ApplyMask(candidate, isFunction, mask);
                DrawFormatInfo(candidate, mask);
                if (version >= 7)
                    DrawVersionInfo(candidate, version);
                int penalty = ComputePenalty(candidate);
                if (penalty < bestPenalty)
                {
                    bestPenalty = penalty;
                    bestMatrix = candidate;
                }
            }
            return bestMatrix ?? baseModules;
        }

        private static int SelectVersion(int byteLength)
        {
            for (int v = 1; v < Specs.Length; v++)
            {
                int countBits = v <= 9 ? 8 : 16;
                int capacityBits = Specs[v].DataBytes * 8;
                if (4 + countBits + byteLength * 8 <= capacityBits)
                    return v;
            }
            throw new InvalidOperationException("QR payload too long.");
        }

        private static byte[] BuildCodewords(byte[] data, int version, VersionSpec spec)
        {
            var bits = new List<bool>(spec.DataBytes * 8);
            AppendBits(bits, 0x4, 4); // Byte mode
            AppendBits(bits, data.Length, version <= 9 ? 8 : 16);
            for (int i = 0; i < data.Length; i++)
                AppendBits(bits, data[i], 8);
            int capacityBits = spec.DataBytes * 8;
            int terminator = Math.Min(4, capacityBits - bits.Count);
            AppendBits(bits, 0, terminator);
            while (bits.Count % 8 != 0)
                bits.Add(false);

            byte[] raw = new byte[spec.DataBytes];
            int idx = 0;
            for (int i = 0; i < bits.Count; i += 8)
            {
                int b = 0;
                for (int j = 0; j < 8; j++)
                    b = (b << 1) | (bits[i + j] ? 1 : 0);
                raw[idx++] = (byte)b;
            }
            byte pad = 0xEC;
            while (idx < raw.Length)
            {
                raw[idx++] = pad;
                pad = pad == 0xEC ? (byte)0x11 : (byte)0xEC;
            }

            int totalBlocks = spec.Group1Blocks + spec.Group2Blocks;
            var dataBlocks = new byte[totalBlocks][];
            var ecBlocks = new byte[totalBlocks][];
            byte[] gen = ReedSolomonGenerator(spec.EcPerBlock);
            int offset = 0;
            for (int b = 0; b < totalBlocks; b++)
            {
                int len = b < spec.Group1Blocks ? spec.Group1Data : spec.Group2Data;
                byte[] block = new byte[len];
                Buffer.BlockCopy(raw, offset, block, 0, len);
                offset += len;
                dataBlocks[b] = block;
                ecBlocks[b] = ReedSolomonRemainder(block, gen);
            }

            var result = new List<byte>(spec.DataBytes + totalBlocks * spec.EcPerBlock);
            int maxDataLen = Math.Max(spec.Group1Data, spec.Group2Data);
            for (int i = 0; i < maxDataLen; i++)
            {
                for (int b = 0; b < totalBlocks; b++)
                {
                    if (i < dataBlocks[b].Length)
                        result.Add(dataBlocks[b][i]);
                }
            }
            for (int i = 0; i < spec.EcPerBlock; i++)
            {
                for (int b = 0; b < totalBlocks; b++)
                    result.Add(ecBlocks[b][i]);
            }
            return result.ToArray();
        }

        private static void AppendBits(List<bool> bits, int value, int count)
        {
            for (int i = count - 1; i >= 0; i--)
                bits.Add(((value >> i) & 1) != 0);
        }

        private static byte GfMultiply(byte x, byte y)
        {
            int z = 0;
            for (int i = 7; i >= 0; i--)
            {
                z = (z << 1) ^ ((z >> 7) * 0x11D);
                z ^= ((y >> i) & 1) * x;
            }
            return (byte)z;
        }

        private static byte[] ReedSolomonGenerator(int degree)
        {
            byte[] poly = new byte[degree];
            poly[degree - 1] = 1;
            byte root = 1;
            for (int i = 0; i < degree; i++)
            {
                for (int j = 0; j < degree; j++)
                {
                    poly[j] = GfMultiply(poly[j], root);
                    if (j + 1 < degree)
                        poly[j] ^= poly[j + 1];
                }
                root = GfMultiply(root, 0x02);
            }
            return poly;
        }

        private static byte[] ReedSolomonRemainder(byte[] data, byte[] generator)
        {
            byte[] rem = new byte[generator.Length];
            for (int i = 0; i < data.Length; i++)
            {
                byte factor = (byte)(data[i] ^ rem[0]);
                Buffer.BlockCopy(rem, 1, rem, 0, rem.Length - 1);
                rem[rem.Length - 1] = 0;
                for (int j = 0; j < generator.Length; j++)
                    rem[j] ^= GfMultiply(generator[j], factor);
            }
            return rem;
        }

        private static void SetFunction(bool[,] m, bool[,] fn, int r, int c, bool dark)
        {
            m[r, c] = dark;
            fn[r, c] = true;
        }

        private static void DrawFunctionPatterns(bool[,] m, bool[,] fn, int version, VersionSpec spec)
        {
            int size = m.GetLength(0);
            for (int i = 0; i < size; i++)
            {
                SetFunction(m, fn, 6, i, i % 2 == 0);
                SetFunction(m, fn, i, 6, i % 2 == 0);
            }
            DrawFinder(m, fn, 3, 3);
            DrawFinder(m, fn, 3, size - 4);
            DrawFinder(m, fn, size - 4, 3);

            int[] align = spec.Alignments;
            for (int i = 0; i < align.Length; i++)
            {
                for (int j = 0; j < align.Length; j++)
                {
                    if ((i == 0 && j == 0) || (i == 0 && j == align.Length - 1) || (i == align.Length - 1 && j == 0))
                        continue;
                    DrawAlignment(m, fn, align[i], align[j]);
                }
            }

            // Reserve format info & dark module.
            for (int i = 0; i <= 8; i++)
            {
                if (i != 6)
                {
                    fn[8, i] = true;
                    fn[i, 8] = true;
                }
            }
            for (int i = 0; i < 8; i++)
            {
                fn[8, size - 1 - i] = true;
                fn[size - 1 - i, 8] = true;
            }
            SetFunction(m, fn, 4 * version + 9, 8, true);

            if (version >= 7)
            {
                for (int i = 0; i < 6; i++)
                {
                    for (int j = 0; j < 3; j++)
                    {
                        fn[i, size - 11 + j] = true;
                        fn[size - 11 + j, i] = true;
                    }
                }
            }
        }

        private static void DrawFinder(bool[,] m, bool[,] fn, int cr, int cc)
        {
            int size = m.GetLength(0);
            for (int dr = -4; dr <= 4; dr++)
            {
                for (int dc = -4; dc <= 4; dc++)
                {
                    int r = cr + dr;
                    int c = cc + dc;
                    if (r < 0 || r >= size || c < 0 || c >= size)
                        continue;
                    int dist = Math.Max(Math.Abs(dr), Math.Abs(dc));
                    SetFunction(m, fn, r, c, dist != 2 && dist != 4);
                }
            }
        }

        private static void DrawAlignment(bool[,] m, bool[,] fn, int cr, int cc)
        {
            for (int dr = -2; dr <= 2; dr++)
            {
                for (int dc = -2; dc <= 2; dc++)
                {
                    int dist = Math.Max(Math.Abs(dr), Math.Abs(dc));
                    SetFunction(m, fn, cr + dr, cc + dc, dist != 1);
                }
            }
        }

        private static void PlaceDataBits(bool[,] m, bool[,] fn, byte[] codewords)
        {
            int size = m.GetLength(0);
            int bitIndex = 0;
            int totalBits = codewords.Length * 8;
            bool upward = true;
            for (int right = size - 1; right >= 1; right -= 2)
            {
                if (right == 6)
                    right = 5;
                for (int vert = 0; vert < size; vert++)
                {
                    int r = upward ? (size - 1 - vert) : vert;
                    for (int j = 0; j < 2; j++)
                    {
                        int c = right - j;
                        if (fn[r, c])
                            continue;
                        bool dark = false;
                        if (bitIndex < totalBits)
                            dark = ((codewords[bitIndex >> 3] >> (7 - (bitIndex & 7))) & 1) != 0;
                        m[r, c] = dark;
                        bitIndex++;
                    }
                }
                upward = !upward;
            }
        }

        private static void ApplyMask(bool[,] m, bool[,] fn, int mask)
        {
            int size = m.GetLength(0);
            for (int r = 0; r < size; r++)
            {
                for (int c = 0; c < size; c++)
                {
                    if (fn[r, c])
                        continue;
                    bool invert = false;
                    switch (mask)
                    {
                        case 0: invert = (r + c) % 2 == 0; break;
                        case 1: invert = r % 2 == 0; break;
                        case 2: invert = c % 3 == 0; break;
                        case 3: invert = (r + c) % 3 == 0; break;
                        case 4: invert = (r / 2 + c / 3) % 2 == 0; break;
                        case 5: invert = (r * c) % 2 + (r * c) % 3 == 0; break;
                        case 6: invert = ((r * c) % 2 + (r * c) % 3) % 2 == 0; break;
                        case 7: invert = ((r + c) % 2 + (r * c) % 3) % 2 == 0; break;
                    }
                    if (invert)
                        m[r, c] = !m[r, c];
                }
            }
        }

        private static void DrawFormatInfo(bool[,] m, int mask)
        {
            int size = m.GetLength(0);
            int data = (1 << 3) | mask; // ECC Level L = 01
            int rem = data;
            for (int i = 0; i < 10; i++)
                rem = (rem << 1) ^ ((rem >> 9) * 0x537);
            int bits = ((data << 10) | rem) ^ 0x5412;

            for (int i = 0; i <= 5; i++)
                m[8, i] = ((bits >> (14 - i)) & 1) != 0;
            m[8, 7] = ((bits >> 8) & 1) != 0;
            m[8, 8] = ((bits >> 7) & 1) != 0;
            m[7, 8] = ((bits >> 6) & 1) != 0;
            for (int i = 9; i < 15; i++)
                m[14 - i, 8] = ((bits >> (14 - i)) & 1) != 0;

            for (int i = 0; i < 7; i++)
                m[size - 1 - i, 8] = ((bits >> (14 - i)) & 1) != 0;
            for (int i = 7; i < 15; i++)
                m[8, size - 15 + i] = ((bits >> (14 - i)) & 1) != 0;
        }

        private static void DrawVersionInfo(bool[,] m, int version)
        {
            int size = m.GetLength(0);
            int rem = version;
            for (int i = 0; i < 12; i++)
                rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
            int bits = (version << 12) | rem;
            for (int i = 0; i < 18; i++)
            {
                bool dark = ((bits >> i) & 1) != 0;
                int a = size - 11 + (i % 3);
                int b = i / 3;
                m[a, b] = dark;
                m[b, a] = dark;
            }
        }

        private static int ComputePenalty(bool[,] m)
        {
            int size = m.GetLength(0);
            int penalty = 0;
            int darkCount = 0;
            for (int r = 0; r < size; r++)
            {
                bool prev = m[r, 0];
                int run = 1;
                if (prev) darkCount++;
                for (int c = 1; c < size; c++)
                {
                    if (m[r, c]) darkCount++;
                    if (m[r, c] == prev)
                    {
                        run++;
                        if (run == 5) penalty += 3;
                        else if (run > 5) penalty += 1;
                    }
                    else
                    {
                        prev = m[r, c];
                        run = 1;
                    }
                }
            }
            for (int c = 0; c < size; c++)
            {
                bool prev = m[0, c];
                int run = 1;
                for (int r = 1; r < size; r++)
                {
                    if (m[r, c] == prev)
                    {
                        run++;
                        if (run == 5) penalty += 3;
                        else if (run > 5) penalty += 1;
                    }
                    else
                    {
                        prev = m[r, c];
                        run = 1;
                    }
                }
            }
            for (int r = 0; r < size - 1; r++)
            {
                for (int c = 0; c < size - 1; c++)
                {
                    bool v = m[r, c];
                    if (v == m[r, c + 1] && v == m[r + 1, c] && v == m[r + 1, c + 1])
                        penalty += 3;
                }
            }
            int total = size * size;
            int k = Math.Abs(darkCount * 20 - total * 10) / total;
            penalty += k * 10;
            return penalty;
        }
    }
}
