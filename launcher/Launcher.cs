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
        private readonly ComboBox videoResolution = new ComboBox();
        private readonly ComboBox videoFps = new ComboBox();
        private readonly ComboBox videoBitrate = new ComboBox();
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
        private readonly Button fetchEasyTier = ActionButton("一键获取", false);
        private readonly Button copyMeshParams = ActionButton("复制手机组网参数", false);
        private readonly Button chooseEasyTier = ActionButton("选择程序", false);
        private readonly Button componentManager = ActionButton("组件管理", false);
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
        private readonly Button addPhone = ActionButton("添加手机", false);
        private readonly Button manage = ActionButton("已配对设备", false);
        private readonly CheckBox virtualScreen = new CheckBox { AutoSize = true, Text = "停用实体屏 · 仅保留虚拟显示器（可选）" };
        private readonly LinkLabel installServiceHint = new LinkLabel { AutoSize = true, Visible = false };
        private readonly CheckBox systemDesktopMode = new CheckBox { AutoSize = true, Text = "支持锁屏输 PIN 与 UAC（系统服务）" };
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
            Text = "星渡 AstraFerry " + Application.ProductVersion + " · Windows 主机";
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
            var title = Caption("星渡");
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
            AddRow(meshFields, WrappingRow(toggleEasyTier, fetchEasyTier, chooseEasyTier, copyMeshParams), 4);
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

            InitializeVideoControls();
            var videoGrid = Grid(4, Panel);
            videoGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            videoGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            videoGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            videoGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            var resLabel = Caption("分辨率");
            var fpsLabel = Caption("帧率");
            var bitrateLabel = Caption("码率");
            var encoderLabel = Caption("编码");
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
            var quality = VideoRow("画面", videoProfile);
            AddRow(setup, videoGrid, 5);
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
            componentManager.Click += delegate { ManageComponents(null); };
            var tools = WrappingRow(allowFirewall, openHotspot, meshGuide, elevate, componentManager, systemSettings);
            AddRow(setup, tools, 5);
            var summary = StackPanel(Panel, new Padding(14,12,14,12));
            AddRow(summary, SectionTitle("连接方式"), 6);
            AddRow(summary, modes, 14);
            AddRow(summary, quality, 10);
            AddRow(summary, Row(audio, privacy, speakerMute), 6);
            AddRow(summary, virtualScreen, 4);
            installServiceHint.Text = "提示：安装后台系统服务后，黑屏遮罩可同步覆盖开始菜单、锁屏与 UAC（点此配置）";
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
                        ? "已选择黑屏遮罩（不改分辨率与多屏布局，隐藏本地鼠标；启用系统服务可同步覆盖开始菜单、UAC 与锁屏）。"
                        : "已选择黑屏遮罩（不改分辨率与多屏布局，隐藏本地鼠标；在「显示与登录」安装后台服务可覆盖开始菜单、UAC 与锁屏）。";
                }
                UpdateButtons();
                FitClientHeight();
            };
            virtualScreen.Click += delegate {
                note.Text = virtualScreen.Checked
                    ? "已选择虚拟显示器模式：将停用实体屏输出，可能影响多屏窗口布局或独占全屏游戏。"
                    : (SystemServiceConfigured()
                        ? "已选择黑屏遮罩（不改分辨率与多屏布局，隐藏本地鼠标；启用系统服务可同步覆盖开始菜单、UAC 与锁屏）。"
                        : "已选择黑屏遮罩（不改分辨率与多屏布局，隐藏本地鼠标；在「显示与登录」安装后台服务可覆盖开始菜单、UAC 与锁屏）。");
            };
            AddRow(body, summary, 12);
            setup.Visible = false;
            advanced.Click += delegate {
                setup.Visible = !setup.Visible;
                advanced.Text = setup.Visible ? "收起设置" : "高级设置";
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
            AddRow(devices, SectionTitle("手机与浏览器"), 5);
            AddRow(devices, Row(addPhone, manage, temporary), 0);
            AddRow(body, devices, 12);

            var pairing = StackPanel(Panel, new Padding(14, 12, 14, 12));
            AddRow(pairing, SectionTitle("临时连接  ·  浏览器或旧版 App"), 7);
            var pairingBody = Grid(2, Panel);
            pairingBody.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            pairingBody.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var pairingLeft = StackPanel(Panel, Padding.Empty);
            pairCode.ReadOnly = true;
            pairCode.Font = new Font("Consolas", 18, FontStyle.Bold);
            pairCode.ForeColor = Accent;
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
                temporary.Text = pairing.Visible ? "收起临时码" : "临时连接";
                FitClientHeight();
            };
            remoteMode.CheckedChanged += delegate { if (remoteMode.Checked && !pairing.Visible) temporary.PerformClick(); };
            AddRow(body, pairing, 12);

            elevate.Visible = !administrator;
            note.MaximumSize = new Size(560, 0);
            AddRow(body, note, 10);
            AddRow(body, setup, 0);
            SetState("● 等待启动", Muted);
            note.Text = "校园网设备无法互访时，选择「异地组网」。等待连接后点「添加手机」扫码记住设备。";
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
            LoadLauncherPrefs();
            if (RestoreSettings(args))
                note.Text = remoteMode.Checked ? "已保留连接设置，请重新填写主机登记密钥后启动。"
                    : "已保留连接设置。确认后启动主机，并让手机重新连接。";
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
            start.Text = NeedsBuiltInMesh() ? "组网并启动" : "启动主机";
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
            toggleEasyTier.Text = meshRunning ? "停止 EasyTier" :
                (String.IsNullOrEmpty(detectedEasyTierPath) && !String.IsNullOrEmpty(detectedEasyTierGuiPath))
                    ? "打开 EasyTier GUI"
                    : "启动内置 EasyTier";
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
    }
}
