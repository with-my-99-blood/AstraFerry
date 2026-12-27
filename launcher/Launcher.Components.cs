using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RemoteInput
{
    internal sealed partial class Launcher
    {
        private const string EasyTierVersion = "2.6.4";
        private const string EasyTierOfficialZipUrl = "https://github.com/EasyTier/EasyTier/releases/download/v2.6.4/easytier-windows-x86_64-v2.6.4.zip";
        private const string EasyTierCoreSha256 = "DA7EB2D24B5416F3D3407636949E964A0750E3F9DC53A828CB6799A57EAD445D";
        private const string EasyTierWintunSha256 = "E5DA8447DC2C320EDC0FC52FA01885C103DE8C118481F683643CACC3220DAFCE";
        private const string EasyTierPacketSha256 = "C7C03A87EAC7243CCBE331554624B18803010B740E311FC8CFDDB573096EACAC";

        private const string FFmpegVersion = "9.0.2";
        private static readonly string[] FFmpegOfficialZipUrls =
        {
            "https://github.com/GyanD/codexffmpeg/releases/download/9.0.2/ffmpeg-9.0.2-essentials_build.zip",
            "https://www.gyan.dev/ffmpeg/builds/packages/ffmpeg-9.0.2-essentials_build.zip",
        };
        private const string FFmpegExeSha256 = "3256173F3F8BFFD7DF12227C68ADF68025EDB1832273A9530688A7BB1ED8EDEC";

        private const long MaxComponentDownloadBytes = 256L * 1024 * 1024;
        private const long MaxExtractedEntryBytes = 200L * 1024 * 1024;

        private string customFFmpegPath = "";
        private string downloadMirrorPrefix = "";

        private static string ComponentsRoot()
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "RemoteInput", "components");
        }

        private static string ManagedEasyTierDir()
        {
            return Path.Combine(ComponentsRoot(), "easytier-" + EasyTierVersion);
        }

        private static string ManagedFFmpegDir()
        {
            return Path.Combine(ComponentsRoot(), "ffmpeg-" + FFmpegVersion);
        }

        private static bool IsSafeExecutablePath(string path)
        {
            if (String.IsNullOrWhiteSpace(path))
                return false;
            string trimmed = path.Trim();
            if (trimmed.IndexOfAny(new[] { '"', '\r', '\n', '\t', '\0' }) >= 0)
                return false;
            try
            {
                string full = Path.GetFullPath(trimmed);
                if (!full.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(full))
                    return false;
                return (File.GetAttributes(full) & FileAttributes.ReparsePoint) == 0;
            }
            catch (ArgumentException) { return false; }
            catch (PathTooLongException) { return false; }
            catch (NotSupportedException) { return false; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        private static bool IsPrivateOrSpecialIPv4(byte a, byte b)
        {
            if (a == 10 || a == 127 || a == 0) return true;
            if (a == 169 && b == 254) return true;
            if (a == 192 && b == 168) return true;
            if (a == 172 && b >= 16 && b <= 31) return true;
            if (a == 100 && b >= 64 && b <= 127) return true;
            return false;
        }

        private static bool IsDisallowedDownloadHost(string host)
        {
            if (String.IsNullOrWhiteSpace(host))
                return true;
            if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
                return true;
            IPAddress ip;
            if (IPAddress.TryParse(host, out ip))
            {
                if (IPAddress.IsLoopback(ip) || IPAddress.Any.Equals(ip) || IPAddress.IPv6Any.Equals(ip))
                    return true;
                byte[] b = ip.GetAddressBytes();
                if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && b.Length == 4)
                {
                    return IsPrivateOrSpecialIPv4(b[0], b[1]);
                }
                if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 && b.Length == 16)
                {
                    if (ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || (b[0] & 0xFE) == 0xFC)
                        return true;
                    bool isV4Mapped = true;
                    for (int i = 0; i < 10; i++)
                    {
                        if (b[i] != 0) { isV4Mapped = false; break; }
                    }
                    if (isV4Mapped && b[10] == 0xFF && b[11] == 0xFF)
                        return IsPrivateOrSpecialIPv4(b[12], b[13]);
                }
            }
            return false;
        }

        private static void AssertPlainLocalPath(string path)
        {
            if (Directory.Exists(path) || File.Exists(path))
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException(Ui("拒绝写入符号链接或重定向目录：", "Refusing a link or redirected directory: ") + path);
            }
        }

        private static string FindFFmpegExecutable(string customPath, out string sourceLabel)
        {
            sourceLabel = null;
            string bundled = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ffmpeg.exe");
            if (IsSafeExecutablePath(bundled))
            {
                sourceLabel = Ui("随包内置", "Bundled");
                return Path.GetFullPath(bundled);
            }
            if (IsSafeExecutablePath(customPath))
            {
                sourceLabel = Ui("手动指定", "Manual");
                return Path.GetFullPath(customPath.Trim());
            }
            string[] managedCandidates =
            {
                Path.Combine(ManagedFFmpegDir(), "ffmpeg.exe"),
                Path.Combine(ComponentsRoot(), "ffmpeg", "ffmpeg.exe"),
            };
            for (int i = 0; i < managedCandidates.Length; i++)
            {
                if (IsSafeExecutablePath(managedCandidates[i]))
                {
                    sourceLabel = Ui("用户组件目录", "User components");
                    return Path.GetFullPath(managedCandidates[i]);
                }
            }
            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string entry in pathEnv.Split(';'))
            {
                string trimmed = entry.Trim().Trim('"');
                if (trimmed.Length == 0)
                    continue;
                string candidate = Path.Combine(trimmed, "ffmpeg.exe");
                if (IsSafeExecutablePath(candidate))
                {
                    sourceLabel = Ui("系统 PATH", "System PATH");
                    return Path.GetFullPath(candidate);
                }
            }
            return null;
        }

        private static bool TryNormalizeMirrorPrefix(string raw, out string normalized)
        {
            normalized = "";
            string trimmed = (raw ?? "").Trim();
            if (trimmed.Length == 0)
                return true;
            Uri uri;
            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out uri) ||
                uri.Scheme != Uri.UriSchemeHttps ||
                IsDisallowedDownloadHost(uri.DnsSafeHost) ||
                uri.UserInfo.Length != 0 ||
                trimmed.IndexOfAny(new[] { ' ', '\r', '\n', '\t', '"', '\'', '\0' }) >= 0)
                return false;
            normalized = trimmed.EndsWith("/", StringComparison.Ordinal) ? trimmed : trimmed + "/";
            return true;
        }

        private static string ApplyMirrorPrefix(string url, string mirrorPrefix)
        {
            if (String.IsNullOrEmpty(mirrorPrefix))
                return url;
            if (url.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase))
                return mirrorPrefix + url;
            return url;
        }

        private static string ComputeFileSha256(string path)
        {
            using (var stream = File.OpenRead(path))
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
        }

        private static async Task DownloadFileWithProgressAsync(
            string url,
            string destinationPath,
            IProgress<string> progress,
            CancellationToken token)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            Uri currentUri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out currentUri) ||
                currentUri.Scheme != Uri.UriSchemeHttps ||
                currentUri.UserInfo.Length != 0 ||
                IsDisallowedDownloadHost(currentUri.DnsSafeHost))
                throw new IOException(Ui("仅允许通过公网 HTTPS 下载组件。", "Use a public HTTPS source."));

            const int maxRedirects = 8;
            HttpWebResponse response = null;
            for (int hop = 0; hop <= maxRedirects; hop++)
            {
                token.ThrowIfCancellationRequested();
                var request = (HttpWebRequest)WebRequest.Create(currentUri);
                request.UserAgent = "AstraFerry/" + Application.ProductVersion;
                request.Timeout = 20000;
                request.ReadWriteTimeout = 30000;
                request.AllowAutoRedirect = false;

                using (token.Register(delegate { try { request.Abort(); } catch { } }))
                {
                    HttpWebResponse resp;
                    try
                    {
                        resp = (HttpWebResponse)await request.GetResponseAsync().ConfigureAwait(false);
                    }
                    catch (WebException wex)
                    {
                        var httpErr = wex.Response as HttpWebResponse;
                        if (httpErr == null)
                            throw;
                        resp = httpErr;
                    }

                    int code = (int)resp.StatusCode;
                    if (code == 301 || code == 302 || code == 303 || code == 307 || code == 308)
                    {
                        string loc = resp.Headers["Location"];
                        resp.Dispose();
                        if (hop == maxRedirects || String.IsNullOrWhiteSpace(loc))
                            throw new IOException(Ui("重定向次数过多或缺少跳转目标。", "Too many redirects or missing destination."));
                        Uri nextUri;
                        if (!Uri.TryCreate(currentUri, loc, out nextUri) ||
                            nextUri.Scheme != Uri.UriSchemeHttps ||
                            nextUri.UserInfo.Length != 0 ||
                            IsDisallowedDownloadHost(nextUri.DnsSafeHost))
                            throw new IOException(Ui("拒绝不安全的非 HTTPS 或内网重定向目标。", "Insecure redirect refused."));
                        currentUri = nextUri;
                        continue;
                    }
                    response = resp;
                    break;
                }
            }

            if (response == null)
                throw new IOException(Ui("未能获取有效下载响应。", "Invalid download response."));

            using (response)
            {
                if (response.StatusCode != HttpStatusCode.OK)
                    throw new IOException("HTTP " + (int)response.StatusCode);
                long total = response.ContentLength;
                if (total > MaxComponentDownloadBytes)
                    throw new IOException(Ui("下载文件超过安全上限。", "Download exceeds size limit."));

                using (var input = response.GetResponseStream())
                using (var output = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536, true))
                {
                    byte[] buffer = new byte[65536];
                    long received = 0;
                    int lastReportTick = Environment.TickCount;
                    while (true)
                    {
                        token.ThrowIfCancellationRequested();
                        int read = await input.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false);
                        if (read <= 0)
                            break;
                        received += read;
                        if (received > MaxComponentDownloadBytes)
                            throw new IOException(Ui("下载数据超过安全上限，已中止。", "Download stopped at size limit."));
                        await output.WriteAsync(buffer, 0, read, token).ConfigureAwait(false);

                        int now = Environment.TickCount;
                        if (progress != null && unchecked(now - lastReportTick) >= 180)
                        {
                            lastReportTick = now;
                            double mb = received / (1024.0 * 1024.0);
                            if (total > 0)
                            {
                                double totalMb = total / (1024.0 * 1024.0);
                                int pct = (int)Math.Min(100, (received * 100L) / total);
                                progress.Report(String.Format(Ui("正在下载… {0:0.1} / {1:0.1} MB ({2}%)", "Downloading… {0:0.1} / {1:0.1} MB ({2}%)"), mb, totalMb, pct));
                            }
                            else
                            {
                                progress.Report(String.Format(Ui("正在下载… {0:0.1} MB", "Downloading… {0:0.1} MB"), mb));
                            }
                        }
                    }
                }
            }
        }

        private static void ExtractAndVerifyZipFiles(
            string zipPath,
            string targetDir,
            Dictionary<string, string> expectedHashes,
            CancellationToken token)
        {
            string stageDir = targetDir + ".stage-" + Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(stageDir);
            try
            {
                var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                using (var archive = ZipFile.OpenRead(zipPath))
                {
                    foreach (var entry in archive.Entries)
                    {
                        token.ThrowIfCancellationRequested();
                        if (String.IsNullOrEmpty(entry.Name))
                            continue;
                        string expectedHash;
                        if (!expectedHashes.TryGetValue(entry.Name, out expectedHash))
                            continue;
                        if (found.Contains(entry.Name))
                            continue;
                        if (entry.Length <= 0 || entry.Length > MaxExtractedEntryBytes)
                            throw new IOException(Ui("压缩包内文件体积异常：", "Invalid archive entry size: ") + entry.Name);

                        string destFile = Path.Combine(stageDir, entry.Name);
                        using (var inStream = entry.Open())
                        using (var outStream = new FileStream(destFile, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        {
                            byte[] buf = new byte[65536];
                            long copied = 0;
                            int n;
                            while ((n = inStream.Read(buf, 0, buf.Length)) > 0)
                            {
                                token.ThrowIfCancellationRequested();
                                copied += n;
                                if (copied > MaxExtractedEntryBytes)
                                    throw new IOException(Ui("解压文件超出体积限制：", "Extracted file too large: ") + entry.Name);
                                outStream.Write(buf, 0, n);
                            }
                        }

                        string actualHash = ComputeFileSha256(destFile);
                        if (!String.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase))
                        {
                            throw new InvalidDataException(
                                Ui("SHA-256 校验失败：", "SHA-256 mismatch: ") + entry.Name + Ui("（已拒绝安装并清理临时文件）。", " (installation rejected and temporary files cleared)"));
                        }
                        found.Add(entry.Name);
                    }
                }

                foreach (string required in expectedHashes.Keys)
                {
                    if (!found.Contains(required))
                        throw new InvalidDataException(Ui("压缩包缺少必需文件：", "Required file missing: ") + required);
                }

                AssertPlainLocalPath(ComponentsRoot());
                AssertPlainLocalPath(targetDir);
                Directory.CreateDirectory(targetDir);
                AssertPlainLocalPath(targetDir);
                foreach (string required in expectedHashes.Keys)
                {
                    string src = Path.Combine(stageDir, required);
                    string dst = Path.Combine(targetDir, required);
                    AssertPlainLocalPath(dst);
                    File.Copy(src, dst, true);
                }
            }
            finally
            {
                try
                {
                    if (Directory.Exists(stageDir))
                        Directory.Delete(stageDir, true);
                }
                catch
                {
                    // Best-effort cleanup of temp staging folder.
                }
            }
        }

        private static async Task InstallVerifiedComponentAsync(
            string[] candidateUrls,
            string mirrorPrefix,
            string targetDir,
            Dictionary<string, string> expectedHashes,
            IProgress<string> progress,
            CancellationToken token)
        {
            string root = ComponentsRoot();
            AssertPlainLocalPath(Path.GetDirectoryName(root));
            AssertPlainLocalPath(root);
            Directory.CreateDirectory(root);
            AssertPlainLocalPath(root);
            string tempZip = Path.Combine(root, "download-" + Guid.NewGuid().ToString("N") + ".zip");
            try
            {
                Exception lastError = null;
                bool downloaded = false;
                for (int i = 0; i < candidateUrls.Length; i++)
                {
                    token.ThrowIfCancellationRequested();
                    string url = ApplyMirrorPrefix(candidateUrls[i], mirrorPrefix);
                    if (progress != null)
                        progress.Report(Ui("正在连接下载源 (", "Connecting (") + (i + 1) + "/" + candidateUrls.Length + ")…");
                    try
                    {
                        await DownloadFileWithProgressAsync(url, tempZip, progress, token).ConfigureAwait(false);
                        downloaded = true;
                        break;
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        lastError = ex;
                        try { if (File.Exists(tempZip)) File.Delete(tempZip); } catch { }
                    }
                }
                if (!downloaded)
                    throw lastError ?? new IOException(Ui("所有下载源均不可达。", "All download sources failed."));

                if (progress != null)
                    progress.Report(Ui("正在解压并核对 SHA-256 指纹…", "Extracting and verifying SHA-256…"));
                await Task.Run(delegate
                {
                    ExtractAndVerifyZipFiles(tempZip, targetDir, expectedHashes, token);
                }, token).ConfigureAwait(false);
            }
            finally
            {
                try { if (File.Exists(tempZip)) File.Delete(tempZip); } catch { }
            }
        }

        private bool ManageComponents(string highlightComponent)
        {
            if (IsHostRunning || easyTierProcess != null || loginBindingPending)
            {
                MessageBox.Show(this, Ui("请先停止主机和内置 EasyTier 后再管理组件。", "Stop the host and built-in EasyTier first."),
                    Ui("星渡 · 组件管理", "AstraFerry · Components"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }

            bool componentUpdated = false;
            using (var dialog = new Form
            {
                Text = Ui("组件管理 · 校验下载与路径", "Components · downloads and paths"),
                Font = Font,
                BackColor = Background,
                ForeColor = Ink,
                AutoScaleMode = AutoScaleMode.Dpi,
                ClientSize = new Size(560, 510),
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

                var intro = Caption(Ui("所有下载组件均强制校验固定 SHA-256 指纹后才会写入本地目录，不会执行未经校验的文件。", "Files must match the pinned SHA-256 before installation. Unverified files will not run."));
                intro.MaximumSize = new Size(516, 0);
                AddRow(content, intro, 10);

                // EasyTier card
                var etCard = StackPanel(Panel, new Padding(14, 10, 14, 12));
                var etTitle = SectionTitle(highlightComponent == "easytier"
                    ? Ui("异地组网组件  ·  EasyTier ", "Mesh VPN · EasyTier ") + EasyTierVersion + Ui("（需要补全）", " (incomplete)")
                    : Ui("异地组网组件  ·  EasyTier ", "Mesh VPN · EasyTier ") + EasyTierVersion);
                var etStatus = Caption("");
                etStatus.MaximumSize = new Size(486, 0);
                var etDownload = ActionButton(Ui("一键下载官方包", "Download official package"), highlightComponent == "easytier");
                var etBrowse = ActionButton(Ui("手动选择程序", "Choose program"), false);
                var etRow = Grid(2, Panel);
                etRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55));
                etRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45));
                etDownload.Dock = etBrowse.Dock = DockStyle.Fill;
                etDownload.Margin = new Padding(0, 0, 8, 0);
                etBrowse.Margin = Padding.Empty;
                etRow.Controls.Add(etDownload, 0, 0);
                etRow.Controls.Add(etBrowse, 1, 0);
                AddRow(etCard, etTitle, 4);
                AddRow(etCard, etStatus, 8);
                AddRow(etCard, etRow, 0);
                AddRow(content, etCard, 10);

                // FFmpeg card
                var ffCard = StackPanel(Panel, new Padding(14, 10, 14, 12));
                var ffTitle = SectionTitle(highlightComponent == "ffmpeg"
                    ? Ui("视频与声音编码器  ·  FFmpeg ", "Video and audio · FFmpeg ") + FFmpegVersion + Ui("（需要准备）", " (missing)")
                    : Ui("视频与声音编码器  ·  FFmpeg ", "Video and audio · FFmpeg ") + FFmpegVersion);
                var ffStatus = Caption("");
                ffStatus.MaximumSize = new Size(486, 0);
                var ffDownload = ActionButton(Ui("一键下载校验版", "Download verified build"), highlightComponent == "ffmpeg");
                var ffBrowse = ActionButton(Ui("手动选择 ffmpeg.exe", "Choose ffmpeg.exe"), false);
                var ffRow = Grid(2, Panel);
                ffRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55));
                ffRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45));
                ffDownload.Dock = ffBrowse.Dock = DockStyle.Fill;
                ffDownload.Margin = new Padding(0, 0, 8, 0);
                ffBrowse.Margin = Padding.Empty;
                ffRow.Controls.Add(ffDownload, 0, 0);
                ffRow.Controls.Add(ffBrowse, 1, 0);
                AddRow(ffCard, ffTitle, 4);
                AddRow(ffCard, ffStatus, 8);
                AddRow(ffCard, ffRow, 0);
                AddRow(content, ffCard, 10);

                // Mirror card
                var mirrorCard = StackPanel(Panel, new Padding(14, 10, 14, 12));
                var mirrorTitle = SectionTitle(Ui("可选 GitHub 加速前缀（仅用于下载，仍强校验官方 SHA-256）", "Optional GitHub mirror · SHA-256 still required"));
                var mirrorBox = TextField();
                mirrorBox.Text = downloadMirrorPrefix;
                mirrorBox.AccessibleName = Ui("GitHub 下载加速前缀", "GitHub mirror prefix");
                var mirrorTip = Caption(Ui("留空则直连 GitHub 官方源；如需加速可填 https:// 开头的镜像前缀（例如 https://ghfast.top/）。", "Leave blank for GitHub or enter an HTTPS mirror prefix."));
                mirrorTip.MaximumSize = new Size(486, 0);
                AddRow(mirrorCard, mirrorTitle, 4);
                AddRow(mirrorCard, mirrorBox, 4);
                AddRow(mirrorCard, mirrorTip, 0);
                AddRow(content, mirrorCard, 10);

                // Progress & action bar
                var statusLabel = Caption(Ui("就绪。仅在异地组网或缺少 FFmpeg 时才需要下载。", "Ready. Download only if required for mesh VPN or FFmpeg."));
                statusLabel.MaximumSize = new Size(516, 0);
                var progressBar = new ProgressBar { Dock = DockStyle.Fill, Height = 10, Style = ProgressBarStyle.Marquee, Visible = false };
                var footer = Grid(2, Background);
                footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
                footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
                var cancelBtn = ActionButton(Ui("取消下载", "Cancel download"), false);
                var closeBtn = ActionButton(Ui("完成", "Done"), false);
                cancelBtn.Dock = closeBtn.Dock = DockStyle.Fill;
                cancelBtn.Margin = new Padding(0, 0, 8, 0);
                closeBtn.Margin = Padding.Empty;
                cancelBtn.Enabled = false;
                footer.Controls.Add(cancelBtn, 0, 0);
                footer.Controls.Add(closeBtn, 1, 0);
                AddRow(content, statusLabel, 6);
                AddRow(content, progressBar, 8);
                AddRow(content, footer, 0);

                Action refreshStatus = delegate
                {
                    detectedEasyTierPath = FindEasyTierCore(customEasyTierPath);
                    if (String.IsNullOrEmpty(detectedEasyTierPath))
                    {
                        etStatus.Text = Ui("● 未检测到 easytier-core.exe（局域网直连无需此组件）", "● EasyTier not found. LAN does not require it.");
                        etStatus.ForeColor = Amber;
                    }
                    else if (MissingPacketLibrary(detectedEasyTierPath))
                    {
                        etStatus.Text = Ui("● 检测到 easytier-core.exe，但缺少 Packet.dll（点「一键下载官方包」自动补齐）", "● Packet.dll missing. Download the official package.");
                        etStatus.ForeColor = Amber;
                    }
                    else
                    {
                        etStatus.Text = Ui("● 已就绪：", "● Ready: ") + detectedEasyTierPath;
                        etStatus.ForeColor = Green;
                    }

                    string ffSrc;
                    string ffFound = FindFFmpegExecutable(customFFmpegPath, out ffSrc);
                    if (String.IsNullOrEmpty(ffFound))
                    {
                        ffStatus.Text = Ui("● 未找到 ffmpeg.exe（声音和备用视频编码需要此组件）", "● FFmpeg missing (audio and fallback video)");
                        ffStatus.ForeColor = Red;
                    }
                    else
                    {
                        ffStatus.Text = Ui("● 已就绪（", "● Ready (") + ffSrc + "）：" + ffFound;
                        ffStatus.ForeColor = Green;
                    }
                };
                refreshStatus();

                CancellationTokenSource cts = null;
                bool busy = false;
                var actionButtons = new Button[] { etDownload, etBrowse, ffDownload, ffBrowse, closeBtn };

                Action<bool> setBusy = delegate(bool isBusy)
                {
                    busy = isBusy;
                    progressBar.Visible = isBusy;
                    mirrorBox.Enabled = !isBusy;
                    foreach (Button b in actionButtons) b.Enabled = !isBusy;
                    cancelBtn.Enabled = isBusy;
                };

                dialog.FormClosing += delegate(object sender, FormClosingEventArgs e)
                {
                    if (busy && e.CloseReason == CloseReason.UserClosing)
                    {
                        e.Cancel = true;
                        if (cts != null) cts.Cancel();
                        statusLabel.Text = Ui("正在取消下载…", "Cancelling…");
                        statusLabel.ForeColor = Amber;
                    }
                };

                cancelBtn.Click += delegate
                {
                    if (cts != null)
                    {
                        cts.Cancel();
                        statusLabel.Text = Ui("正在取消下载…", "Cancelling…");
                        statusLabel.ForeColor = Amber;
                    }
                };

                closeBtn.Click += delegate
                {
                    string normalizedMirror;
                    if (TryNormalizeMirrorPrefix(mirrorBox.Text, out normalizedMirror))
                    {
                        downloadMirrorPrefix = normalizedMirror;
                        SaveLauncherPrefs();
                    }
                    dialog.DialogResult = componentUpdated ? DialogResult.OK : DialogResult.Cancel;
                    dialog.Close();
                };

                etBrowse.Click += delegate
                {
                    ChooseEasyTierCore();
                    refreshStatus();
                    if (!String.IsNullOrEmpty(detectedEasyTierPath) && !MissingPacketLibrary(detectedEasyTierPath))
                    {
                        componentUpdated = true;
                        statusLabel.Text = Ui("已选定完整的 EasyTier 目录。", "EasyTier directory selected.");
                        statusLabel.ForeColor = Green;
                    }
                };

                ffBrowse.Click += delegate
                {
                    using (var fileDialog = new OpenFileDialog
                    {
                        Title = Ui("选择 ffmpeg.exe", "Select ffmpeg.exe"),
                        Filter = Ui("FFmpeg 程序 (ffmpeg.exe)|ffmpeg.exe|Windows 程序 (*.exe)|*.exe", "FFmpeg (ffmpeg.exe)|ffmpeg.exe|Windows programs (*.exe)|*.exe"),
                        CheckFileExists = true,
                    })
                    {
                        if (fileDialog.ShowDialog(dialog) == DialogResult.OK)
                        {
                            customFFmpegPath = fileDialog.FileName;
                            SaveLauncherPrefs();
                            componentUpdated = true;
                            refreshStatus();
                            statusLabel.Text = Ui("已保存 ffmpeg.exe 路径。", "FFmpeg path saved.");
                            statusLabel.ForeColor = Green;
                        }
                    }
                };

                Func<string, string[], string, Dictionary<string, string>, Action, Task> runInstall =
                    async (label, urls, targetDir, hashes, onSuccess) =>
                    {
                        string normalizedMirror;
                        if (!TryNormalizeMirrorPrefix(mirrorBox.Text, out normalizedMirror))
                        {
                            statusLabel.Text = Ui("加速前缀无效：仅允许留空或填写 https:// 开头的地址。", "Enter an HTTPS prefix or leave it blank.");
                            statusLabel.ForeColor = Red;
                            return;
                        }
                        if (MessageBox.Show(dialog,
                            Ui("将通过 HTTPS 从 GitHub 或组件官方网站下载 ", "Download via HTTPS from GitHub or the upstream site: ") + label +
                            Ui("，校验后写入或更新本地组件。下载源及所选镜像可见 IP 和请求路径。\r\n\r\n", ". Install or update after verification. The provider and mirror can see your IP address and request path.\r\n\r\n") +
                            Ui("可取消并手动选择已有程序。详情见 PRIVACY.md。是否继续？", "Cancel to select existing files. See PRIVACY.md. Continue?"),
                            Ui("星渡 · 下载组件", "AstraFerry · Download"), MessageBoxButtons.YesNo, MessageBoxIcon.Information,
                            MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                        downloadMirrorPrefix = normalizedMirror;
                        SaveLauncherPrefs();

                        cts = new CancellationTokenSource();
                        setBusy(true);
                        statusLabel.ForeColor = Accent;
                        statusLabel.Text = Ui("正在准备下载 ", "Preparing ") + label + "…";
                        var reporter = new Progress<string>(msg =>
                        {
                            if (!dialog.IsDisposed) statusLabel.Text = label + "：" + msg;
                        });
                        try
                        {
                            await InstallVerifiedComponentAsync(urls, normalizedMirror, targetDir, hashes, reporter, cts.Token);
                            if (dialog.IsDisposed) return;
                            onSuccess();
                            componentUpdated = true;
                            refreshStatus();
                            if (!String.IsNullOrEmpty(highlightComponent))
                            {
                                closeBtn.Text = Ui("完成并继续", "Done and continue");
                                closeBtn.BackColor = Accent;
                                closeBtn.ForeColor = Background;
                                closeBtn.FlatAppearance.BorderColor = Accent;
                            }
                            statusLabel.Text = label + Ui(" 已下载并通过 SHA-256 校验，随时可用。", " downloaded and verified with SHA-256.");
                            statusLabel.ForeColor = Green;
                        }
                        catch (OperationCanceledException)
                        {
                            if (!dialog.IsDisposed)
                            {
                                statusLabel.Text = Ui("已取消下载。", "Download cancelled.");
                                statusLabel.ForeColor = Amber;
                            }
                        }
                        catch (Exception ex)
                        {
                            if (!dialog.IsDisposed)
                            {
                                statusLabel.Text = label + Ui(" 获取失败：", " failed: ") + ex.Message + Ui("（可检查网络/填写镜像前缀，或手动选择程序）", " (check your network, use a mirror or choose a local file)");
                                statusLabel.ForeColor = Red;
                            }
                        }
                        finally
                        {
                            if (cts != null) { cts.Dispose(); cts = null; }
                            if (!dialog.IsDisposed) setBusy(false);
                        }
                    };

                etDownload.Click += async delegate
                {
                    var hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        { "easytier-core.exe", EasyTierCoreSha256 },
                        { "wintun.dll", EasyTierWintunSha256 },
                        { "Packet.dll", EasyTierPacketSha256 },
                    };
                    string targetDir = ManagedEasyTierDir();
                    await runInstall(
                        "EasyTier " + EasyTierVersion,
                        new[] { EasyTierOfficialZipUrl },
                        targetDir,
                        hashes,
                        delegate
                        {
                            customEasyTierPath = Path.Combine(targetDir, "easytier-core.exe");
                            detectedEasyTierPath = customEasyTierPath;
                            SaveMeshConfig();
                            UpdateMeshStatus();
                            UpdateButtons();
                        });
                };

                ffDownload.Click += async delegate
                {
                    var hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        { "ffmpeg.exe", FFmpegExeSha256 },
                    };
                    string targetDir = ManagedFFmpegDir();
                    await runInstall(
                        "FFmpeg " + FFmpegVersion,
                        FFmpegOfficialZipUrls,
                        targetDir,
                        hashes,
                        delegate
                        {
                            customFFmpegPath = Path.Combine(targetDir, "ffmpeg.exe");
                            SaveLauncherPrefs();
                        });
                };

                content.PerformLayout();
                dialog.ClientSize = new Size(560, Math.Min(Screen.FromControl(this).WorkingArea.Height - 72,
                    Math.Max(460, content.PreferredSize.Height + 16)));
                dialog.ShowDialog(this);
            }

            UpdateMeshStatus();
            UpdateButtons();
            return componentUpdated;
        }
    }
}
