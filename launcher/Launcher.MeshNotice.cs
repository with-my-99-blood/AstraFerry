using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace RemoteInput
{
    internal sealed partial class Launcher
    {
        // Keep in sync with the public presets on Android, including previously
        // distributed addresses. A public IP alone doesn't imply a shared node.
        private static readonly HashSet<string> PublicMeshHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "183.230.36.171", "easytier.weiai.org.cn", "et-cn-02.kivotos.online", "161.33.207.13",
            "public.easytier.top", "public.easytier.cn", "public2.easytier.top", "public2.easytier.cn",
            "easytier.public.kkrainbow.top", "39.108.52.138",
        };

        private static string PublicPeerId(string address)
        {
            Uri uri;
            if (!Uri.TryCreate(address, UriKind.Absolute, out uri)) return null;
            string host = uri.DnsSafeHost.TrimEnd('.').ToLowerInvariant();
            if (!PublicMeshHosts.Contains(host)) return null;
            // Never show or save user info, paths, query parameters or fragments.
            return uri.Scheme + "://" + host + (uri.Port < 0 ? "" : ":" + uri.Port);
        }

        private static bool ConfirmMeshPeers(IEnumerable<string> peers, string path, Func<string[], bool> ask)
        {
            var pending = peers.Select(PublicPeerId).Where(id => id != null).Distinct().ToList();
            if (pending.Count == 0) return true;
            try
            {
                if (File.Exists(path))
                    foreach (string line in File.ReadLines(path, Encoding.UTF8))
                        pending.Remove(line.Trim());
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            if (pending.Count == 0) return true;
            if (!ask(pending.ToArray())) return false;

            // Save immediately, independently of mesh.cfg and its network secret.
            // Failure to persist means the next launch will ask again.
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.AppendAllLines(path, pending, new UTF8Encoding(false));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return true;
        }

        private static LinkLabel MeshPrivacyLink(bool english)
        {
            var link = new LinkLabel {
                Text = english ? "Privacy details" : "隐私说明", AutoSize = true,
                Font = new Font("Microsoft YaHei UI", 9), LinkColor = Muted,
                ActiveLinkColor = Accent, VisitedLinkColor = Muted,
                LinkBehavior = LinkBehavior.HoverUnderline, Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 5, 0, 5)
            };
            link.LinkClicked += delegate {
                string file = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "PRIVACY.md");
                string text = null;
                try { text = File.ReadAllText(file, Encoding.UTF8); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                if (text == null)
                {
                    MessageBox.Show(link.FindForm(), english ? "Extract PRIVACY.md next to the launcher to read it here."
                        : "请将发行包中的 PRIVACY.md 解压到启动器所在目录后再查看。", link.Text);
                    return;
                }
                using (var viewer = new Form {
                    Text = link.Text + " · PRIVACY.md", StartPosition = FormStartPosition.CenterParent,
                    Font = new Font("Microsoft YaHei UI", 10), BackColor = Background, Padding = new Padding(14),
                    ClientSize = new Size(610, 440), MinimumSize = new Size(340, 260), ShowInTaskbar = false,
                    AutoScaleMode = AutoScaleMode.Dpi
                })
                {
                    var body = TextField();
                    body.Multiline = body.ReadOnly = true;
                    body.AccessibleName = link.Text;
                    body.ScrollBars = ScrollBars.Vertical;
                    body.Text = text.Replace("\r\n", "\n").Replace("\n", Environment.NewLine);
                    var close = ActionButton(english ? "Close" : "关闭", false);
                    close.DialogResult = DialogResult.Cancel;
                    viewer.CancelButton = close;
                    var actions = Row(close);
                    actions.Dock = DockStyle.Bottom;
                    actions.FlowDirection = FlowDirection.RightToLeft;
                    viewer.Controls.Add(body);
                    viewer.Controls.Add(actions);
                    viewer.Shown += delegate {
                        int start = english ? body.Text.IndexOf("## English summary", StringComparison.Ordinal) : 0;
                        body.Select(Math.Max(0, start), 0);
                        body.ScrollToCaret();
                    };
                    viewer.ShowDialog(link.FindForm());
                }
            };
            return link;
        }

        private static Form MeshNotice(string[] pending, bool english)
        {
            var dialog = new Form {
                Text = english ? "AstraFerry · Mesh VPN" : "星渡 · 异地组网",
                BackColor = Panel, ForeColor = Ink, Font = new Font("Microsoft YaHei UI", 10),
                FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent,
                MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false,
                AutoScaleMode = AutoScaleMode.Dpi, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink
            };
            var content = StackPanel(Panel, new Padding(24, 20, 24, 16));
            content.Dock = DockStyle.None;
            content.ColumnStyles[0] = new ColumnStyle(SizeType.Absolute, 484);
            var title = Caption(english ? "Connecting to public EasyTier peers" : "即将连接 EasyTier 公共节点");
            title.ForeColor = Ink;
            title.Font = new Font(dialog.Font.FontFamily, 14, FontStyle.Bold);
            AddRow(content, title, 12);

            var protection = SectionTitle(english ?
                "Public peers can’t see your screen, hear your audio or read your keystrokes." :
                "公共节点看不到你的电脑画面，听不到声音，也不知道你按了什么键。");
            AddRow(content, protection, 8);
            var relay = Caption(english ?
                "Your devices encrypt the stream and controls end to end. Peers help them connect and may relay traffic. Operators may see your IP address, connection times and traffic volume." :
                "手机和电脑之间的画面、声音和操作都经过端到端加密。公共节点帮你连上电脑，有时也会转发数据。它可能看到你的 IP 地址、连接时间和流量大小。");
            relay.ForeColor = Ink;
            AddRow(content, relay, 10);
            AddRow(content, Caption(english ?
                "EasyTier creates a virtual network adapter. You can use your own peers under Advanced or connect over LAN." :
                "EasyTier 会创建虚拟网卡。\r\n不想用公共节点？可以在「高级设置」换成自己的节点，或用局域网直连。"), 14);
            var list = Caption((english ? "New peers · " : "首次使用 · ") + String.Join("  ·  ", pending));
            list.Font = new Font(dialog.Font.FontFamily, 9);
            list.UseMnemonic = false;
            AddRow(content, list, 4);
            var remember = Caption(english ? "This PC will remember these peers when you continue." :
                "继续后，本机会记住这些节点，下次直接启动。");
            remember.Font = list.Font;
            AddRow(content, remember, 15);

            var start = ActionButton(english ? "Continue" : "继续启动", true);
            var cancel = ActionButton(english ? "Cancel" : "暂不连接", false);
            start.DialogResult = DialogResult.OK;
            cancel.DialogResult = DialogResult.Cancel;
            start.TabIndex = 0;
            cancel.TabIndex = 1;
            var privacy = MeshPrivacyLink(english);
            privacy.TabIndex = 2;
            var footer = Grid(3, Panel);
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            footer.Controls.Add(privacy, 0, 0);
            footer.Controls.Add(cancel, 1, 0);
            footer.Controls.Add(start, 2, 0);
            AddRow(content, footer, 0);
            dialog.Controls.Add(content);
            dialog.AcceptButton = start;
            dialog.CancelButton = cancel;
            dialog.Shown += delegate { start.Focus(); };
            return dialog;
        }

        private bool AskAboutPublicPeers(string[] pending)
        {
            using (var dialog = MeshNotice(pending, DisplayLanguage.English))
                return dialog.ShowDialog(this) == DialogResult.OK;
        }
    }
}
