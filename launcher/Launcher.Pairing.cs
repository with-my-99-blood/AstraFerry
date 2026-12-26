using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

namespace RemoteInput
{
    internal sealed partial class Launcher
    {
        private void UpdateQrCode()
        {
            string payload = "";
            string caption = Ui("将页面地址和配对码交给你允许控制这台电脑的人。", "Only share the URL and code with someone authorized to control this PC.");
            if (remoteMode.Checked)
            {
                if (pageUrl.TextLength > 0)
                {
                    payload = pageUrl.Text.Trim();
                    caption = Ui("手机扫描右侧二维码打开跨网配对页面（点击二维码可放大）。", "Scan on your phone to open the pairing page. Click the QR code to enlarge.");
                }
            }
            else if (meshMode.Checked)
            {
                string hostNote;
                string meshUri = BuildMeshImportUri(out hostNote);
                if (!String.IsNullOrEmpty(meshUri))
                {
                    payload = meshUri;
                    caption = Ui("用手机「星渡」App 点「扫码导入」扫右侧二维码即可一键配置（点击放大）。", "Choose Scan QR in AstraFerry on your phone to import settings.");
                    if (!String.IsNullOrEmpty(hostNote))
                        caption = hostNote + Ui("（点击二维码可放大）", " (click to enlarge)");
                }
                else if (pageUrl.TextLength > 0)
                {
                    payload = pageUrl.Text.Trim();
                    caption = Ui("填写上方 EasyTier 网络名/密钥后，右侧二维码将升级为一键组网导入码（点击放大）。", "Enter the EasyTier name and secret to generate a VPN setup code.");
                }
                else
                {
                    caption = Ui("填写上方网络名与密钥（或点「随机生成」）后，右侧将自动生成手机 App 扫码导入二维码。", "Enter a network name and secret or choose Generate. Then scan with the phone app.");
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
                    caption = Ui("手机浏览器或「星渡」App 扫右侧二维码即可打开控制页（点击二维码可放大）。", "Scan with a phone browser or AstraFerry. Click the QR code to enlarge.");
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
                if (selected == null || selected.IP == null) { ShowError(Ui("主机网卡已变化，请检查组网状态。", "Network adapter changed. Check your VPN and restart the host.")); return; }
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
                File.WriteAllText(path, Ui("安卓手机 · ", "Android · ") + DateTime.Now.ToString("MM-dd HH:mm:ss"));
                try { ShowEnlargedQr(payload, path); }
                finally { File.Delete(path); }
            }
            catch (Exception e) { ShowError(Ui("无法添加手机：", "Cannot add phone: ") + e.Message); }
        }

        private void ManageDevices()
        {
            try
            {
                Directory.CreateDirectory(Devices);
                using (var dialog = new Form
                {
                    Text = Ui("已配对设备 · 星渡", "Paired devices · AstraFerry"),
                    ClientSize = new Size(440, 300),
                    StartPosition = FormStartPosition.CenterParent,
                    FormBorderStyle = FormBorderStyle.FixedDialog,
                    MaximizeBox = false,
                    MinimizeBox = false,
                    BackColor = Background,
                    ForeColor = Ink,
                    AutoScaleMode = AutoScaleMode.Dpi,
                    Font = Font,
                })
                using (var list = new ListBox
                {
                    Dock = DockStyle.Fill,
                    BackColor = Field,
                    ForeColor = Ink,
                    BorderStyle = BorderStyle.FixedSingle,
                    IntegralHeight = false,
                })
                {
                    var layout = Grid(1, Background);
                    layout.Dock = DockStyle.Fill;
                    layout.Padding = new Padding(16, 14, 16, 14);
                    layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                    layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                    layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                    layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

                    var title = SectionTitle(Ui("已授权的移动设备", "Authorized devices"));
                    title.Margin = new Padding(0, 0, 0, 8);
                    list.Margin = new Padding(0, 0, 0, 10);

                    var revoke = ActionButton(Ui("撤销所选手机的控制权限", "Revoke selected device"), false);
                    revoke.Dock = DockStyle.Fill;
                    revoke.MinimumSize = new Size(0, 42);
                    revoke.ForeColor = Red;

                    var files = Directory.GetFiles(Devices, "*.device");
                    foreach (var file in files) list.Items.Add(File.ReadAllText(file) + "  ·  " + Path.GetFileName(file).Substring(0, 6));
                    if (files.Length == 0) { list.Items.Add(Ui("暂无设备。启动主机后点「添加手机」扫码授权。", "No devices. Start the host and choose Add phone.")); revoke.Enabled = false; }
                    revoke.Click += delegate {
                        if (list.SelectedIndex < 0 || MessageBox.Show(dialog, Ui("撤销后需要重新扫码。继续吗？", "This device will have to pair again. Continue?"), Ui("撤销授权", "Revoke access"), MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                        try { File.Delete(files[list.SelectedIndex]); dialog.Close(); }
                        catch (Exception e) { MessageBox.Show(dialog, e.Message); }
                    };

                    layout.Controls.Add(title, 0, 0);
                    layout.Controls.Add(list, 0, 1);
                    layout.Controls.Add(revoke, 0, 2);
                    dialog.Controls.Add(layout);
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
                ShowError(Ui("二维码内容过长，请缩短自定义节点列表。", "QR data too long. Shorten the custom address."));
                return;
            }
            using (large)
            using (var dialog = new Form
            {
                Text = Ui("扫码连接 · 星渡", "Pair · AstraFerry"),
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
                    Text = pending != null ? Ui("用安卓 App 扫码并连接，授权长期控制。两分钟内有效，请勿分享。", "Scan in the Android app for lasting access. Expires in two minutes. Keep private.") : meshMode.Checked
                        ? Ui("请用手机「星渡」App 点「扫码导入」扫描此二维码。", "Choose Scan QR in AstraFerry on your phone.")
                        : Ui("请用手机浏览器或「星渡」App 扫描此二维码。", "Scan with your browser or AstraFerry app."),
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
    }
}
