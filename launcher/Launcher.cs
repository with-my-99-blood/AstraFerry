using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;
using System.Windows.Forms;

[assembly: System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]

namespace RemoteInput
{
    internal sealed partial class Launcher : Form
    {
        // Read the saved choice once, before any static preset labels or instance controls are built.
        // Do not change the process culture used by the host protocol or number parsing.
        private static class DisplayLanguage
        {
            internal static readonly string Choice = ReadChoice();
            internal static readonly bool English = Choice == "en" ||
                (Choice == "auto" && System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "en");

            private static string ReadChoice()
            {
                try
                {
                    foreach (string line in File.ReadLines(LauncherPrefsPath(), System.Text.Encoding.UTF8))
                    {
                        if (line == "ui_language=en") return "en";
                        if (line == "ui_language=zh") return "zh";
                        if (line == "ui_language=auto") return "auto";
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                return "auto";
            }
        }

        private readonly ComboBox languageChoice = new ComboBox();

        private static string Ui(string chinese, string english)
        {
            return DisplayLanguage.English ? english : chinese;
        }

        private static readonly Color Background = Color.FromArgb(9, 14, 32);
        private static readonly Color Panel = Color.FromArgb(18, 27, 50);
        private static readonly Color Field = Color.FromArgb(32, 45, 77);
        private static readonly Color Line = Color.FromArgb(48, 67, 102);
        private static readonly Color Ink = Color.FromArgb(241, 245, 255);
        private static readonly Color Muted = Color.FromArgb(176, 192, 222);
        private static readonly Color Accent = Color.FromArgb(100, 227, 250);
        private static readonly Color Amber = Color.FromArgb(255, 193, 112);
        private static readonly Color Green = Color.FromArgb(104, 230, 181);
        private static readonly Color Red = Color.FromArgb(255, 147, 143);
        private const string EnrollmentVariable = "REMOTE_INPUT_ENROLLMENT_KEY";
        private const string GameVariable = "REMOTE_INPUT_GAME";
        private const string FirewallRuleName = "Remote Input Host";
        internal const string SystemServiceName = "RemoteInputHostService";
        internal const string SystemServicePipeName = "RemoteInputHostService";
        private const string DefaultEasyTierPeer = "tcp://183.230.36.171:11010,tcp://easytier.weiai.org.cn:11010";
        private const string PagePrefix = "控制页面  ";
        private const string LanCodePrefix = "配对令牌  ";
        private const string InvitePrefix = "跨网配对码  ";
        private const string RestorePrefix = "--restore-settings=";

        private readonly RadioButton lanMode = ModeButton(Ui("局域网", "LAN"));
        private readonly RadioButton meshMode = ModeButton(Ui("异地组网 · 自动选路", "Mesh VPN · Auto"));
        private readonly RadioButton remoteMode = ModeButton(Ui("自建跨网", "Self-hosted"));
        private readonly ComboBox addresses = new ComboBox();
        private readonly NumericUpDown port = new NumericUpDown();
        private readonly TextBox relay = TextField();
        private readonly TextBox enrollment = TextField();
        private readonly CheckBox demo = new CheckBox();
        private readonly CheckBox audio = new CheckBox();
        private readonly CheckBox privacy = new CheckBox();
        private readonly CheckBox speakerMute = new CheckBox();
        private readonly ComboBox videoProfile = new ComboBox();
        private readonly ComboBox videoResolution = new ComboBox();
        private readonly ComboBox videoFps = new ComboBox();
        private readonly ComboBox videoBitrate = new ComboBox();
        private readonly ComboBox videoEncoder = new ComboBox();
        private readonly Label videoTip = Caption("");
        private readonly TextBox game = TextField();
        private readonly Button chooseGame = ActionButton(Ui("选择游戏", "Choose game"), false);
        private readonly Button clearGame = ActionButton(Ui("清除", "Clear"), false);
        private readonly Label modeTip = Caption("");
        private readonly Label state = Caption("");
        private readonly Label permissions = Caption("");
        private readonly Label note = Caption("");
        private readonly TextBox pairCode = TextField();
        private readonly TextBox pageUrl = TextField();
        private readonly Button refresh = ActionButton(Ui("刷新", "Refresh"), false);
        private readonly Button start = ActionButton(Ui("启动主机", "Start host"), true);
        private readonly Button stop = ActionButton(Ui("停止主机", "Stop host"), false);
        private readonly Button allowFirewall = ActionButton(Ui("放行防火墙", "Allow firewall"), false);
        private readonly Button openHotspot = ActionButton(Ui("开启热点", "Hotspot"), false);
        private readonly Button meshGuide = ActionButton(Ui("组网教程", "VPN guide"), false);
        private readonly Button elevate = ActionButton(Ui("以管理员身份重开", "Run as admin"), false);
        private readonly Button copyCode = ActionButton(Ui("复制配对码", "Copy code"), false);
        private readonly Button copyUrl = ActionButton(Ui("复制地址", "Copy URL"), false);
        private readonly Button open = ActionButton(Ui("打开页面", "Open page"), false);
        private readonly TableLayoutPanel lanFields;
        private readonly TableLayoutPanel meshFields;
        private readonly TableLayoutPanel remoteFields;
        private readonly TextBox meshName = TextField();
        private readonly TextBox meshSecret = TextField();
        private readonly TextBox meshPeers = TextField();
        private readonly Button randomMesh = ActionButton(Ui("随机生成", "Generate"), false);
        private readonly Button showMeshSecret = ActionButton(Ui("显示", "Show"), false);
        private readonly Button toggleEasyTier = ActionButton(Ui("启动内置 EasyTier", "Start EasyTier"), false);
        private readonly Button fetchEasyTier = ActionButton(Ui("一键获取", "Download"), false);
        private readonly Button copyMeshParams = ActionButton(Ui("复制手机组网参数", "Copy phone settings"), false);
        private readonly Button chooseEasyTier = ActionButton(Ui("选择程序", "Browse"), false);
        private readonly Button componentManager = ActionButton(Ui("组件管理", "Components"), false);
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
        private bool updatingVideo;
        private bool updatingAddresses;
        private readonly Button addPhone = ActionButton(Ui("添加手机", "Add phone"), false);
        private readonly Button manage = ActionButton(Ui("已配对设备", "Paired devices"), false);
        private readonly CheckBox virtualScreen = new CheckBox { AutoSize = true, Text = Ui("停用实体屏 · 仅保留虚拟显示器（可选）", "Disable physical displays · virtual only") };
        private readonly LinkLabel installServiceHint = new LinkLabel { AutoSize = true, Visible = false };
        private readonly CheckBox systemDesktopMode = new CheckBox { AutoSize = true, Text = Ui("支持锁屏输 PIN 与 UAC（系统服务）", "Lock screen PIN and UAC (system service)") };
        private readonly TableLayoutPanel body;
        private bool loginBindingPending;
        private bool loginVerified;
        private bool IsHostRunning { get { return host != null || serviceHost != null; } }

        private void FitClientHeight()
        {
            if (body == null || IsDisposed)
                return;
            body.PerformLayout();
            int desired = body.PreferredSize.Height + 16;
            int maxHeight = Screen.FromControl(this).WorkingArea.Height - 72;
            int clamped = Math.Max(450, Math.Min(desired, Math.Max(450, maxHeight)));
            if (Math.Abs(ClientSize.Height - clamped) > 4)
                ClientSize = new Size(ClientSize.Width, clamped);
        }

        private string mobilePin;
        private bool quickMesh;
        private static readonly string Devices = Path.Combine(Path.GetDirectoryName(MeshConfigPath()), "devices");

        internal Launcher(string[] args)
        {
            Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            Text = Ui("星渡 AstraFerry ", "AstraFerry ") + Application.ProductVersion + Ui(" · Windows 主机", " · Windows host");
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(694, 520);
            MinimumSize = new Size(642, 420);
            BackColor = Background;
            ForeColor = Ink;
            Font = new Font("Microsoft YaHei UI", 10);
            AutoScaleMode = AutoScaleMode.Dpi;

            body = StackPanel(Background, new Padding(24, 16, 24, 16));
            body.Dock = DockStyle.Fill;
            body.AutoScroll = true;
            Controls.Add(body);

            var header = Grid(2, Background);
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var brand = StackPanel(Background, Padding.Empty);
            var kicker = Caption("ASTRAFERRY   /   WINDOWS");
            kicker.ForeColor = Accent;
            kicker.Font = new Font("Consolas", 9, FontStyle.Bold);
            AddRow(brand, kicker, 1);
            var title = Caption(Ui("星渡", "AstraFerry"));
            title.ForeColor = Ink;
            title.Font = new Font(Font.FontFamily, 24, FontStyle.Bold);
            AddRow(brand, title, 0);
            var logo = new PictureBox {
                Size = new Size(60, 60), SizeMode = PictureBoxSizeMode.Zoom,
                Margin = new Padding(0, 4, 14, 0), AccessibleName = "AstraFerry"
            };
            using (var stream = typeof(Launcher).Assembly.GetManifestResourceStream("Stars.png"))
            using (var source = Image.FromStream(stream)) logo.Image = new Bitmap(source, 120, 120);
            logo.Disposed += delegate { logo.Image.Dispose(); };
            header.Controls.Add(Row(logo, brand), 0, 0);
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
            AddRow(setup, SectionTitle(Ui("连接与画质", "Connection and video")), 7);
            lanMode.Checked = true;
            var modes = Row(lanMode, meshMode, remoteMode);


            addresses.DropDownStyle = ComboBoxStyle.DropDownList;
            addresses.BackColor = Field;
            addresses.ForeColor = Ink;
            addresses.FlatStyle = FlatStyle.Flat;
            addresses.DrawMode = DrawMode.OwnerDrawFixed;
            addresses.DrawItem += DrawAddress;
            addresses.Dock = DockStyle.Fill;
            addresses.AccessibleName = Ui("主机网络地址", "Host address");
            port.Minimum = 1;
            port.Maximum = 65535;
            port.Value = 8766;
            port.Width = 72;
            port.BackColor = Field;
            port.ForeColor = Ink;
            port.BorderStyle = BorderStyle.FixedSingle;
            port.AccessibleName = Ui("局域网端口", "LAN port");
            lanFields = Grid(4, Panel);
            lanFields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int i = 0; i < 3; i++)
                lanFields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            lanFields.Controls.Add(addresses, 0, 0);
            lanFields.Controls.Add(refresh, 1, 0);
            var portLabel = Caption(Ui("端口", "Port"));
            portLabel.Anchor = AnchorStyles.Left;
            lanFields.Controls.Add(portLabel, 2, 0);
            lanFields.Controls.Add(port, 3, 0);
            AddRow(setup, lanFields, 5);

            meshName.AccessibleName = Ui("EasyTier 网络名称", "EasyTier network");
            meshName.MaxLength = 64;
            meshSecret.AccessibleName = Ui("EasyTier 网络密钥", "EasyTier secret");
            meshSecret.UseSystemPasswordChar = true;
            meshSecret.MaxLength = 64;
            meshPeers.AccessibleName = Ui("EasyTier 公共节点", "EasyTier peers");
            meshPeers.MaxLength = 512;
            meshPeers.Text = DefaultEasyTierPeer;
            meshStatus.MaximumSize = new Size(560, 0);
            meshFields = StackPanel(Panel, new Padding(0, 2, 0, 2));
            var meshInputs = Grid(3, Panel);
            meshInputs.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            meshInputs.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            meshInputs.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var meshNameLabel = Caption(Ui("网络名", "Network"));
            var meshSecretLabel = Caption(Ui("网络密钥", "Secret"));
            var meshPeersLabel = Caption(Ui("公共节点", "Peers"));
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
            AddRow(meshFields, WrappingRow(toggleEasyTier, fetchEasyTier, chooseEasyTier, copyMeshParams), 4);
            AddRow(meshFields, meshStatus, 2);
            AddRow(setup, meshFields, 5);

            relay.AccessibleName = Ui("配对服务地址", "Pairing URL");
            relay.MaxLength = 512;
            enrollment.AccessibleName = Ui("主机登记密钥", "Enrollment key");
            enrollment.UseSystemPasswordChar = true;
            enrollment.MaxLength = 512;
            remoteFields = Grid(2, Panel);
            remoteFields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            remoteFields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            var serviceLabel = Caption(Ui("配对服务", "Pairing service"));
            var keyLabel = Caption(Ui("主机登记密钥", "Enrollment key"));
            serviceLabel.Anchor = AnchorStyles.Left;
            keyLabel.Anchor = AnchorStyles.Left;
            remoteFields.Controls.Add(serviceLabel, 0, 0);
            remoteFields.Controls.Add(relay, 1, 0);
            remoteFields.Controls.Add(keyLabel, 0, 1);
            remoteFields.Controls.Add(enrollment, 1, 1);
            AddRow(setup, remoteFields, 5);
            modeTip.MaximumSize = new Size(560, 0);
            AddRow(setup, modeTip, 4);

            InitializeVideoControls();
            var videoGrid = Grid(4, Panel);
            videoGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            videoGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            videoGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            videoGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            var resLabel = Caption(Ui("分辨率", "Resolution"));
            var fpsLabel = Caption(Ui("帧率", "FPS"));
            var bitrateLabel = Caption(Ui("码率", "Bitrate"));
            var encoderLabel = Caption(Ui("编码", "Encoder"));
            resLabel.Anchor = fpsLabel.Anchor = bitrateLabel.Anchor = encoderLabel.Anchor = AnchorStyles.Left;
            fpsLabel.Margin = new Padding(10, 2, 5, 2);
            encoderLabel.Margin = new Padding(10, 2, 5, 2);
            videoResolution.Margin = new Padding(0, 0, 0, 4);
            videoFps.Margin = new Padding(0, 0, 0, 4);
            videoBitrate.Margin = Padding.Empty;
            videoEncoder.Margin = Padding.Empty;
            videoGrid.Controls.Add(resLabel, 0, 0);
            videoGrid.Controls.Add(videoResolution, 1, 0);
            videoGrid.Controls.Add(fpsLabel, 2, 0);
            videoGrid.Controls.Add(videoFps, 3, 0);
            videoGrid.Controls.Add(bitrateLabel, 0, 1);
            videoGrid.Controls.Add(videoBitrate, 1, 1);
            videoGrid.Controls.Add(encoderLabel, 2, 1);
            videoGrid.Controls.Add(videoEncoder, 3, 1);
            var quality = VideoRow(Ui("画面", "Video"), videoProfile);
            AddRow(setup, videoGrid, 5);
            videoTip.MaximumSize = new Size(550, 0);
            AddRow(setup, videoTip, 8);

            demo.Text = Ui("演练模式", "Simulation");
            demo.AutoSize = true;
            demo.ForeColor = Ink;
            AddRow(setup, Row(demo, Caption(Ui("使用模拟键鼠，装有 FFmpeg 时显示测试画面。", "Simulate input and show a test pattern with FFmpeg."))), 0);
            audio.Text = Ui("同传电脑声音", "Stream PC audio");
            privacy.Text = Ui("允许开启隐私屏", "Allow privacy screen");
            speakerMute.Text = Ui("允许手机静音电脑扬声器", "Allow remote speaker mute");
            audio.AutoSize = privacy.AutoSize = true;
            audio.ForeColor = privacy.ForeColor = Ink;

            speakerMute.AutoSize = true;
            speakerMute.ForeColor = Ink;

            var permissionTip = Caption(administrator
                ? Ui("管理员模式可控制管理员游戏。新的 Windows 权限确认仍需在电脑上完成。", "Admin mode can control elevated games. Approve new Windows prompts locally.")
                : Ui("普通模式可控制普通桌面；切到管理员游戏时，键鼠会暂停。\r\n准备玩游戏时，请先用下方按钮以管理员身份重开，再启动主机。", "Input pauses in elevated games.\r\nTo control them, reopen as administrator before starting the host."));
            permissionTip.MaximumSize = new Size(550, 0);
            permissionTip.ForeColor = administrator ? Muted : Amber;
            AddRow(setup, permissionTip, 5);
            if (administrator)
            {
                game.ReadOnly = true;
                game.AccessibleName = Ui("本机已授权的游戏程序", "Approved game");
                AddRow(setup, FieldRow(game, chooseGame, clearGame), 4);
                AddRow(setup, Caption(Ui("选定游戏后，已配对的手机可以确认启动这个程序。", "A paired phone can launch the selected program after confirmation.")), 0);
            }
            var advanced = ActionButton(Ui("高级设置", "Advanced"), false);
            var temporary = ActionButton(Ui("临时连接", "Temporary connection"), false);
            var systemSettings = ActionButton(Ui("显示与登录", "Display and sign-in"), false);
            systemSettings.Click += delegate { ManageSystemFeatures(); };
            componentManager.Click += delegate { ManageComponents(null); };
            var tools = WrappingRow(allowFirewall, openHotspot, meshGuide, elevate, componentManager, systemSettings);
            AddRow(setup, tools, 5);
            ConfigureVideoChoice(languageChoice, "语言 / Language",
                new[] { "跟随系统 / System", "简体中文", "English" });
            languageChoice.SelectedIndex = DisplayLanguage.Choice == "zh" ? 1 : DisplayLanguage.Choice == "en" ? 2 : 0;
            AddRow(setup, VideoRow("语言 / Language · 重启生效 / Restart required", languageChoice), 4);
            var summary = StackPanel(Panel, new Padding(14,12,14,12));
            AddRow(summary, SectionTitle(Ui("连接方式", "Connection")), 6);
            AddRow(summary, modes, 14);
            AddRow(summary, quality, 10);
            AddRow(summary, WrappingRow(audio, privacy, speakerMute), 6);
            AddRow(summary, virtualScreen, 4);
            installServiceHint.Text = Ui("提示：安装后台系统服务后，黑屏遮罩可同步覆盖开始菜单、锁屏与 UAC（点此配置）", "Configure the service to cover Start, lock screen and UAC during blackout.");
            installServiceHint.LinkColor = Accent;
            installServiceHint.ActiveLinkColor = Ink;
            installServiceHint.VisitedLinkColor = Accent;
            installServiceHint.LinkBehavior = LinkBehavior.HoverUnderline;
            installServiceHint.MaximumSize = new Size(560, 0);
            installServiceHint.LinkClicked += delegate { ManageSystemFeatures(); };
            AddRow(summary, installServiceHint, 4);
            systemDesktopMode.ForeColor = Ink;
            bool serviceReady = SystemServiceConfigured();
            systemDesktopMode.Visible = serviceReady;
            systemDesktopMode.Checked = false;
            systemDesktopMode.CheckedChanged += delegate { UpdatePermissionLabel(); UpdateButtons(); };
            AddRow(summary, systemDesktopMode, 0);
            virtualScreen.Visible = false;
            privacy.CheckedChanged += delegate {
                virtualScreen.Visible = privacy.Checked && !remoteMode.Checked;
                if (!privacy.Checked || remoteMode.Checked)
                    virtualScreen.Checked = false;
                if (privacy.Checked && !virtualScreen.Checked)
                {
                    note.Text = SystemServiceConfigured()
                        ? Ui("已选择黑屏遮罩（不改分辨率与多屏布局，隐藏本地鼠标；启用系统服务可同步覆盖开始菜单、UAC 与锁屏）。", "Blackout keeps your display settings and hides the local pointer. Enable the service to cover Start, UAC and lock screens.")
                        : Ui("已选择黑屏遮罩（不改分辨率与多屏布局，隐藏本地鼠标；在「显示与登录」安装后台服务可覆盖开始菜单、UAC 与锁屏）。", "Blackout keeps your display settings and hides the pointer. Install the service under Display and sign-in for Start, UAC and lock screens.");
                }
                UpdateButtons();
                FitClientHeight();
            };
            virtualScreen.Click += delegate {
                note.Text = virtualScreen.Checked
                    ? Ui("已选择虚拟显示器模式：将停用实体屏输出，可能影响多屏窗口布局或独占全屏游戏。", "Virtual display mode turns off physical outputs. This can move windows or affect exclusive full-screen games.")
                    : (SystemServiceConfigured()
                        ? Ui("已选择黑屏遮罩（不改分辨率与多屏布局，隐藏本地鼠标；启用系统服务可同步覆盖开始菜单、UAC 与锁屏）。", "Blackout keeps your display settings and hides the local pointer. Enable the service to cover Start, UAC and lock screens.")
                        : Ui("已选择黑屏遮罩（不改分辨率与多屏布局，隐藏本地鼠标；在「显示与登录」安装后台服务可覆盖开始菜单、UAC 与锁屏）。", "Blackout keeps your display settings and hides the pointer. Install the service under Display and sign-in for Start, UAC and lock screens."));
            };
            AddRow(body, summary, 12);
            setup.Visible = false;
            advanced.Click += delegate {
                setup.Visible = !setup.Visible;
                advanced.Text = setup.Visible ? Ui("收起设置", "Hide settings") : Ui("高级设置", "Advanced");
                FitClientHeight();
                if (setup.Visible) body.ScrollControlIntoView(setup);
            };
            remoteMode.CheckedChanged += delegate {
                if (remoteMode.Checked && !setup.Visible) advanced.PerformClick();
            };
            addPhone.Click += delegate { AddDevice(); };
            manage.Click += delegate { ManageDevices(); };
            var actions = Grid(2, Background);
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            actions.Controls.Add(Row(start, stop), 0, 0);
            actions.Controls.Add(advanced, 1, 0);
            AddRow(body, actions, 12);
            var devices = StackPanel(Panel, new Padding(14, 10, 14, 10));
            AddRow(devices, SectionTitle(Ui("手机与浏览器", "Phones and browsers")), 5);
            AddRow(devices, WrappingRow(addPhone, manage, temporary), 0);
            AddRow(body, devices, 12);

            var pairing = StackPanel(Panel, new Padding(14, 12, 14, 12));
            AddRow(pairing, SectionTitle(Ui("临时连接  ·  浏览器或旧版 App", "Temporary access · browser or older app")), 7);
            var pairingBody = Grid(2, Panel);
            pairingBody.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            pairingBody.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var pairingLeft = StackPanel(Panel, Padding.Empty);
            pairCode.ReadOnly = true;
            pairCode.Font = new Font("Consolas", 18, FontStyle.Bold);
            pairCode.ForeColor = Accent;
            pairCode.AccessibleName = Ui("配对码", "Pairing code");
            AddRow(pairingLeft, FieldRow(pairCode, copyCode), 7);
            pageUrl.ReadOnly = true;
            pageUrl.Font = new Font("Consolas", 10);
            pageUrl.AccessibleName = Ui("控制页面地址", "Controller URL");
            AddRow(pairingLeft, FieldRow(pageUrl, copyUrl, open), 6);
            qrCaption.MaximumSize = new Size(410, 0);
            qrCaption.Text = Ui("将页面地址和配对码交给你允许控制这台电脑的人。", "Only share the URL and code with someone authorized to control this PC.");
            AddRow(pairingLeft, qrCaption, 0);
            qrBox.Size = new Size(124, 124);
            qrBox.MinimumSize = new Size(124, 124);
            qrBox.MaximumSize = new Size(124, 124);
            qrBox.BackColor = Color.White;
            qrBox.BorderStyle = BorderStyle.FixedSingle;
            qrBox.SizeMode = PictureBoxSizeMode.Zoom;
            qrBox.Cursor = Cursors.Hand;
            qrBox.Margin = new Padding(12, 0, 0, 0);
            qrBox.AccessibleName = Ui("扫码连接二维码（点击放大）", "Pairing QR code (click to enlarge)");
            pairingBody.Controls.Add(pairingLeft, 0, 0);
            pairingBody.Controls.Add(qrBox, 1, 0);
            AddRow(pairing, pairingBody, 0);
            pairing.Visible = false;
            temporary.Click += delegate {
                pairing.Visible = !pairing.Visible;
                temporary.Text = pairing.Visible ? Ui("收起临时码", "Hide code") : Ui("临时连接", "Temporary connection");
                FitClientHeight();
            };
            remoteMode.CheckedChanged += delegate { if (remoteMode.Checked && !pairing.Visible) temporary.PerformClick(); };
            AddRow(body, pairing, 12);

            elevate.Visible = !administrator;
            note.MaximumSize = new Size(560, 0);
            AddRow(body, note, 10);
            AddRow(body, setup, 0);
            SetState(Ui("● 等待启动", "● Ready"), Muted);
            note.Text = Ui("校园网设备无法互访时，选择「异地组网」。等待连接后点「添加手机」扫码记住设备。", "Choose Mesh VPN on isolated networks. Once ready, use Add phone to pair.");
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
            videoProfile.SelectedIndexChanged += delegate { HandleVideoPresetChanged(); };
            videoResolution.SelectedIndexChanged += delegate { HandleVideoDetailChanged(); };
            videoFps.SelectedIndexChanged += delegate { HandleVideoDetailChanged(); };
            videoBitrate.SelectedIndexChanged += delegate { HandleVideoDetailChanged(); };
            videoEncoder.SelectedIndexChanged += delegate { HandleVideoDetailChanged(); };
            chooseGame.Click += delegate
            {
                using (var dialog = new OpenFileDialog
                {
                    Title = Ui("选择要授权远程启动的游戏", "Choose a game to allow remote launch"),
                    Filter = Ui("Windows 程序 (*.exe)|*.exe", "Windows programs (*.exe)|*.exe"),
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
                showMeshSecret.Text = meshSecret.UseSystemPasswordChar ? Ui("显示", "Show") : Ui("隐藏", "Hide");
            };
            toggleEasyTier.Click += delegate { quickMesh = false; ToggleEasyTier(); };
            fetchEasyTier.Click += delegate { ManageComponents("easytier"); };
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
            copyCode.Click += delegate { Copy(pairCode.Text, Ui("已复制配对码。", "Pairing code copied.")); };
            copyUrl.Click += delegate { Copy(pageUrl.Text, Ui("已复制页面地址。", "URL copied.")); };
            open.Click += delegate { OpenPage(); };
            FormClosing += HandleClosing;

            LoadMeshConfig();
            detectedEasyTierPath = FindEasyTierCore(customEasyTierPath);
            detectedEasyTierGuiPath = FindEasyTierGui();
            RefreshAddresses();
            RefreshFirewallStatus();
            if (MeshLoginConfigured()) meshMode.Checked = true;
            LoadLauncherPrefs();
            if (RestoreSettings(args))
                note.Text = remoteMode.Checked ? Ui("已保留连接设置，请重新填写主机登记密钥后启动。", "Settings restored. Enter the enrollment key to start.")
                    : Ui("已保留连接设置。确认后启动主机，并让手机重新连接。", "Settings restored. Start the host and reconnect your phone.");
            UpdateMode();
            UpdateVideoTip();
            UpdatePermissionLabel();
            UpdateButtons();
            UpdateQrCode();
            FitClientHeight();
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

        private static string LauncherPrefsPath()
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "RemoteInput", "launcher.cfg");
        }

        private void LoadLauncherPrefs()
        {
            string path = LauncherPrefsPath();
            if (!File.Exists(path))
                return;
            try
            {
                int width = 0, fps = 0, bitrate = 0;
                string encoder = null;
                foreach (string rawLine in File.ReadAllLines(path, System.Text.Encoding.UTF8))
                {
                    int sep = rawLine.IndexOf('=');
                    if (sep <= 0) continue;
                    string key = rawLine.Substring(0, sep).Trim();
                    string value = rawLine.Substring(sep + 1).Trim();
                    if (key == "mode")
                    {
                        if (value == "mesh") meshMode.Checked = true;
                        else if (value == "remote") remoteMode.Checked = true;
                        else if (value == "lan") lanMode.Checked = true;
                    }
                    else if (key == "port")
                    {
                        int p;
                        if (Int32.TryParse(value, System.Globalization.NumberStyles.None,
                            System.Globalization.CultureInfo.InvariantCulture, out p) && p >= 1 && p <= 65535)
                            port.Value = p;
                    }
                    else if (key == "video_width") Int32.TryParse(value, out width);
                    else if (key == "video_fps") Int32.TryParse(value, out fps);
                    else if (key == "video_bitrate") Int32.TryParse(value, out bitrate);
                    else if (key == "video_encoder") encoder = value;
                    else if (key == "audio") audio.Checked = value == "1";
                    else if (key == "privacy") privacy.Checked = value == "1";
                    else if (key == "virtual_screen") virtualScreen.Checked = value == "1" && privacy.Checked;
                    else if (key == "speaker_mute") speakerMute.Checked = value == "1";
                    else if (key == "system_desktop") systemDesktopMode.Checked = value == "1" && SystemServiceConfigured();
                    else if (key == "ffmpeg_path") customFFmpegPath = value;
                    else if (key == "mirror_prefix")
                    {
                        string normalizedMirror;
                        if (TryNormalizeMirrorPrefix(value, out normalizedMirror))
                            downloadMirrorPrefix = normalizedMirror;
                    }
                }
                if (width > 0 && fps > 0 && bitrate > 0 && !String.IsNullOrEmpty(encoder))
                    ApplyVideoSettings(width, fps, bitrate, encoder);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private void SaveLauncherPrefs()
        {
            try
            {
                string path = LauncherPrefsPath();
                string dir = Path.GetDirectoryName(path);
                if (!String.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                var video = CurrentVideoSettings();
                string mode = remoteMode.Checked ? "remote" : meshMode.Checked ? "mesh" : "lan";
                string[] lines =
                {
                    "ui_language=" + (languageChoice.SelectedIndex == 1 ? "zh" : languageChoice.SelectedIndex == 2 ? "en" : "auto"),
                    "mode=" + mode,
                    "port=" + ((int)port.Value).ToString(System.Globalization.CultureInfo.InvariantCulture),
                    "video_width=" + video.Width.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    "video_fps=" + video.Fps.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    "video_bitrate=" + video.BitrateKbps.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    "video_encoder=" + video.Encoder,
                    "audio=" + (audio.Checked ? "1" : "0"),
                    "privacy=" + (privacy.Checked ? "1" : "0"),
                    "virtual_screen=" + (virtualScreen.Checked ? "1" : "0"),
                    "speaker_mute=" + (speakerMute.Checked ? "1" : "0"),
                    "system_desktop=" + (systemDesktopMode.Checked ? "1" : "0"),
                    "ffmpeg_path=" + (customFFmpegPath ?? "").Trim(),
                    "mirror_prefix=" + (downloadMirrorPrefix ?? "").Trim(),
                };
                File.WriteAllLines(path, lines, new System.Text.UTF8Encoding(false));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private void HandleClosing(object sender, FormClosingEventArgs e)
        {
            SaveLauncherPrefs();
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
                modeTip.Text = Ui("填写自建配对服务的 HTTPS 地址和管理员提供的登记密钥。适合有公网服务器的跨网部署。", "Enter the HTTPS address of your pairing service and the enrollment key.");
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
            lanMode.BackColor = lan ? Accent : Field;
            lanMode.ForeColor = lan ? Background : Ink;
            meshMode.BackColor = mesh ? Accent : Field;
            meshMode.ForeColor = mesh ? Background : Ink;
            remoteMode.BackColor = remote ? Accent : Field;
            remoteMode.ForeColor = remote ? Background : Ink;
            UpdateButtons();
            UpdateQrCode();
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
            addPhone.Visible = !remoteMode.Checked && !demo.Checked;
            start.Enabled = idle && !loginBindingPending && (hasValidAddress || (meshMode.Checked && !meshRunning));
            start.Text = NeedsBuiltInMesh() ? Ui("组网并启动", "Connect and start") : Ui("启动主机", "Start host");
            addPhone.Enabled = !idle && !stopping && mobilePin != null && runningAllInterfaces;
            addPhone.BackColor = addPhone.Enabled ? Accent : Field;
            addPhone.ForeColor = addPhone.Enabled ? Background : Ink;
            addPhone.FlatAppearance.BorderColor = addPhone.Enabled ? Accent : Line;
            virtualScreen.Enabled = idle && !demo.Checked && !remoteMode.Checked;
            virtualScreen.Visible = privacy.Checked && !remoteMode.Checked;
            installServiceHint.Visible = idle && privacy.Checked && !virtualScreen.Checked && !serviceReady && !demo.Checked;
            if (remoteMode.Checked && virtualScreen.Checked) { virtualScreen.Checked = false; }
            stop.Enabled = !idle && !stopping;
            allowFirewall.Visible = !remoteMode.Checked && !firewallReady;
            allowFirewall.Enabled = !stopping;
            openHotspot.Visible = lanMode.Checked && !HasHotspotCandidate();
            openHotspot.Enabled = !stopping;
            meshGuide.Visible = meshMode.Checked;
            meshGuide.Enabled = !stopping;
            toggleEasyTier.Text = meshRunning ? Ui("停止 EasyTier", "Stop EasyTier") :
                (String.IsNullOrEmpty(detectedEasyTierPath) && !String.IsNullOrEmpty(detectedEasyTierGuiPath))
                    ? Ui("打开 EasyTier GUI", "Open EasyTier GUI")
                    : Ui("启动内置 EasyTier", "Start EasyTier");
            toggleEasyTier.Enabled = !stopping && !loginBindingPending;
            meshName.Enabled = meshSecret.Enabled = meshPeers.Enabled = randomMesh.Enabled = chooseEasyTier.Enabled = !meshRunning;
            fetchEasyTier.Enabled = !meshRunning && idle && !loginBindingPending;
            componentManager.Enabled = !meshRunning && idle && !loginBindingPending;
            copyMeshParams.Enabled = !stopping;
            elevate.Enabled = idle && !administrator;
            lanMode.Enabled = meshMode.Enabled = remoteMode.Enabled = port.Enabled =
                relay.Enabled = enrollment.Enabled = demo.Enabled = idle;
            addresses.Enabled = refresh.Enabled = canSwitchAddress;
            audio.Enabled = idle;
            videoProfile.Enabled = idle;
            videoResolution.Enabled = idle;
            videoFps.Enabled = idle;
            videoBitrate.Enabled = idle;
            videoEncoder.Enabled = idle;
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
            SetState(Ui("● 请检查设置", "● Check settings"), Red);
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
                note.Text = Ui("剪贴板暂不可用。可以选中内容后手动复制。", "Clipboard unavailable. Select the text and copy it manually.");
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
                note.Text = Ui("无法打开默认浏览器。请复制地址后手动打开。", "Cannot open the default browser. Copy the URL manually.");
            }
        }
    }
}
