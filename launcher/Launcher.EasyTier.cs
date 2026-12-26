using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace RemoteInput
{
    internal sealed partial class Launcher
    {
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

        // Only the verified 2.6.4 build requires this particular companion.
        // Other builds can omit the optional packet capture feature.
        private static bool MissingPacketLibrary(string core)
        {
            string dir = Path.GetDirectoryName(core);
            if (File.Exists(Path.Combine(dir, "Packet.dll")) ||
                File.Exists(Path.Combine(Environment.SystemDirectory, "Packet.dll"))) return false;
            try {
                using (var file = File.OpenRead(core))
                using (var sha = SHA256.Create())
                    return BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "") ==
                        "DA7EB2D24B5416F3D3407636949E964A0750E3F9DC53A828CB6799A57EAD445D";
            } catch (IOException) { return false; }
              catch (UnauthorizedAccessException) { return false; }
        }

        private static bool HasEasyTierCompanions(string corePath)
        {
            if (MissingPacketLibrary(corePath))
                return false;
            string dir = Path.GetDirectoryName(corePath);
            return File.Exists(Path.Combine(dir, "wintun.dll")) ||
                File.Exists(Path.Combine(Environment.SystemDirectory, "wintun.dll"));
        }

        private static string FindEasyTierCore(string customPath)
        {
            var candidates = new List<string>();
            if (!String.IsNullOrEmpty(customPath))
                candidates.Add(customPath.Trim());
            candidates.Add(Path.Combine(ManagedEasyTierDir(), "easytier-core.exe"));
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

            string firstIncomplete = null;
            for (int i = 0; i < candidates.Count; i++)
            {
                try
                {
                    if (!String.IsNullOrEmpty(candidates[i]) && File.Exists(candidates[i]))
                    {
                        string full = Path.GetFullPath(candidates[i]);
                        if (HasEasyTierCompanions(full))
                            return full;
                        if (firstIncomplete == null)
                            firstIncomplete = full;
                    }
                }
                catch (ArgumentException) { }
                catch (PathTooLongException) { }
            }
            return firstIncomplete;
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
            note.Text = Ui("已随机生成 EasyTier 网络名和密钥，点击「复制手机组网参数」可发给手机端填写。", "Generated EasyTier settings.");
            UpdateButtons();
        }

        private void ChooseEasyTierCore()
        {
            if (easyTierProcess != null)
                return;
            using (var dialog = new OpenFileDialog
            {
                Title = Ui("选择 easytier-core.exe", "Select easytier-core.exe"),
                Filter = Ui("EasyTier 核心程序 (easytier-core.exe)|easytier-core.exe|Windows 程序 (*.exe)|*.exe", "EasyTier core (easytier-core.exe)|easytier-core.exe|Windows programs (*.exe)|*.exe"),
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
                    note.Text = Ui("已选定 easytier-core.exe，可以点击「启动内置 EasyTier」。", "EasyTier selected.");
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
                    hostNote = Ui("当前未检测到 EasyTier 虚拟 IP，地址暂用 ", "No EasyTier IP yet. Temporary address: ") + selected.Name + "（" + selected.IP + "）。";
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
                note.Text = Ui("请先填写 EasyTier 网络名和网络密钥（或点「随机生成」）。", "Enter the EasyTier network and secret first.");
                return;
            }
            SaveMeshConfig();
            string msg = Ui("已复制一键配置链接（remoteinput://mesh?...），在手机端 App 点「粘贴一键配置」即可。", "Configuration link copied. Choose Paste settings in the phone app.");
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
                    note.Text = Ui("已打开本机 EasyTier GUI。加入网络后回到本窗口点「刷新」即可自动识别虚拟 IP。", "Opened the EasyTier GUI. Join a network, then refresh.");
                    meshStatus.Text = Ui("● 已打开外部 EasyTier GUI，入网后请点上方「刷新」。", "● Join in EasyTier GUI, then refresh.");
                    meshStatus.ForeColor = Amber;
                }
                catch (System.ComponentModel.Win32Exception)
                {
                    note.Text = Ui("无法打开 EasyTier GUI（", "Cannot open EasyTier GUI (") + detectedEasyTierGuiPath + Ui("），请手动启动或点「选择程序」指定 easytier-core.exe。", "). Start it manually or select easytier-core.exe.");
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
            if (String.IsNullOrEmpty(detectedEasyTierPath) || MissingPacketLibrary(detectedEasyTierPath))
            {
                ManageComponents("easytier");
                detectedEasyTierPath = FindEasyTierCore(customEasyTierPath);
                if (String.IsNullOrEmpty(detectedEasyTierPath))
                {
                    quickMesh = false;
                    ShowMeshError(Ui("未找到 easytier-core.exe：可点「高级设置 → 组件管理」一键下载校验版，或手动选择程序。局域网模式无需此组件。", "Missing easytier-core.exe. Download via Advanced → Components or browse for it. LAN access needs no VPN."));
                    return;
                }
                if (MissingPacketLibrary(detectedEasyTierPath))
                {
                    quickMesh = false;
                    ShowMeshError(Ui("EasyTier 缺少 Packet.dll：请点「高级设置 → 组件管理 → 一键下载官方包」自动补齐，或选择官方完整目录。局域网模式无需此组件。", "Missing Packet.dll. Use Advanced → Components → Download official package or select a complete EasyTier directory. LAN access needs no VPN."));
                    return;
                }
            }
            string name = meshName.Text.Trim();
            string secret = meshSecret.Text.Trim();
            if (name.Length == 0 || secret.Length == 0)
            {
                ShowMeshError(Ui("请先填写 EasyTier 网络名和网络密钥（或点「随机生成」一键生成）。", "Enter the EasyTier network and secret."));
                return;
            }
            if (!Regex.IsMatch(name, @"\A[A-Za-z0-9._-]{1,64}\z") ||
                !Regex.IsMatch(secret, @"\A[A-Za-z0-9._-]{1,64}\z"))
            {
                ShowMeshError(Ui("网络名和网络密钥仅支持字母、数字、点、下划线和短横线（1-64位）。", "Use 1–64 letters, digits, dots, underscores or hyphens for the name and secret."));
                return;
            }
            List<string> peers;
            if (!ParseEasyTierPeers(meshPeers.Text.Trim(), out peers))
            {
                ShowMeshError(Ui("公共节点格式无效，例如 ", "Invalid peer. Example: ") + DefaultEasyTierPeer + Ui("（多个节点用逗号分隔）。", " (separate multiple peers with commas)."));
                return;
            }
            SaveMeshConfig();

            if (!administrator)
            {
                if (IsHostRunning)
                {
                    ShowMeshError(Ui("内置 EasyTier 需要管理员权限创建虚拟网卡。请先停止主机，再点「启动内置 EasyTier」。", "EasyTier needs administrator access for a virtual adapter. Stop the host and click Start EasyTier."));
                    return;
                }
                note.Text = Ui("内置 EasyTier 需要管理员权限创建虚拟网卡，正在以管理员身份重开并自动启动…", "EasyTier needs administrator access to create a virtual adapter. Restarting automatically…");
                RestartElevated(true);
                return;
            }

            if (MessageBox.Show(this,
                Ui("启动 EasyTier 将创建虚拟网卡并使用当前组网配置。节点运营者可能看到 IP 地址、连接时间和流量大小。\r\n\r\n", "EasyTier will create a virtual adapter using these network settings. Peer operators may see IP addresses, times and traffic volume.\r\n\r\n") +
                Ui("可取消并在高级设置改用自己的节点，或使用局域网直连。详情见发行包 PRIVACY.md。是否继续？", "Cancel to use your own peers under Advanced or connect over LAN. See PRIVACY.md. Continue?"),
                Ui("星渡 · 异地组网", "AstraFerry · Mesh VPN"), MessageBoxButtons.YesNo, MessageBoxIcon.Information,
                MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            {
                quickMesh = false;
                note.Text = Ui("已取消组网。", "VPN cancelled.");
                return;
            }

            var args = new StringBuilder();
            if (MeshLoginConfigured())
            {
                if (NetworkInterface.GetAllNetworkInterfaces().Any(n => n.OperationalStatus == OperationalStatus.Up &&
                    n.GetIPProperties().UnicastAddresses.Any(a => IsEasyTierDefaultV4(a.Address)))) {
                    ShowMeshError(Ui("专用组网地址 10.126.126.0/24 与活动网卡冲突，未启动远程登录。", "Network conflict with 10.126.126.0/24. Remote sign-in was not started."));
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
                ShowMeshError(Ui("无法启动 easytier-core.exe：", "Could not start easytier-core.exe.") + ex.Message);
                return;
            }

            loginBindingPending = MeshLoginConfigured();
            loginVerified = false;
            easyTierProcess = proc;
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();
            WatchEasyTier(proc);
            meshStatus.Text = Ui("● 正在启动内置 EasyTier 并等待分配虚拟 IP…", "● Starting EasyTier");
            meshStatus.ForeColor = Amber;
            note.Text = Ui("已启动内置 EasyTier（网络：", "Starting EasyTier (network: ") + name + Ui("），正在等待虚拟网卡就绪…", "). Waiting for the virtual adapter…");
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
                        note.Text = Ui("正在核对专用 Windows 登录网卡和防火墙…", "Checking the sign-in adapter and firewall…");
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
                            ShowMeshError(Ui("专用登录检查失败。可再次点启动主机仅使用串流，请检查系统配置日志。", "Sign-in check failed. Start again for streaming only. Check the setup log."));
                            return;
                        }
                    }
                    meshStatus.Text = Ui("● 内置 EasyTier 已就绪 · ", "● EasyTier ready · ") + et.IP;
                    meshStatus.ForeColor = Green;
                    note.Text = Ui("EasyTier 已就绪 · ", "EasyTier ready · ") + et.IP;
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
                note.Text = Ui("组网地址尚未就绪，请打开高级设置检查节点并刷新。", "No VPN address. Check peers under Advanced and refresh.");
                meshStatus.Text = Ui("● 内置 EasyTier 运行中，暂未检测到 EasyTier 虚拟 IP（请检查公共节点是否可达后点「刷新」）。", "● EasyTier running. No virtual IP. Check peers and refresh.");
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
                    string detail = code == unchecked((int)0xC0000135)
                        ? Ui("Windows 无法加载 EasyTier 的依赖 DLL（0xC0000135）。请检查 Packet.dll 和安全软件记录，或选择完整安装目录。", "EasyTier dependency missing (0xC0000135). Check Packet.dll and security logs or select the complete install directory.")
                        : String.IsNullOrEmpty(lastEasyTierError)
                        ? (Ui("内置 EasyTier 异常退出（退出码 ", "EasyTier exited (code ") + code + Ui("），请确认 wintun.dll 与参数正确。", "). Check wintun.dll and settings."))
                        : (Ui("内置 EasyTier 退出：", "EasyTier exited: ") + lastEasyTierError);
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
                note.Text = Ui("已停止内置 EasyTier。", "Built-in EasyTier stopped.");
            }
        }

        private void UpdateMeshStatus()
        {
            if (easyTierProcess != null)
            {
                var et = FindActiveEasyTierChoice();
                if (et != null)
                {
                    meshStatus.Text = Ui("● 内置 EasyTier 运行中 · ", "● EasyTier running · ") + et.IP;
                    meshStatus.ForeColor = Green;
                }
                else
                {
                    meshStatus.Text = Ui("● 内置 EasyTier 正在连接并等待分配虚拟 IP…", "● Waiting for EasyTier IP…");
                    meshStatus.ForeColor = Amber;
                }
                return;
            }
            var activeEasyTier = FindActiveEasyTierChoice();
            if (activeEasyTier != null)
            {
                meshStatus.Text = Ui("● 检测到外部 EasyTier 已运行（", "● External EasyTier detected (") + activeEasyTier.IP + Ui("），可直接启动主机；若改用内置 EasyTier 请先关闭外部 GUI。", "). Ready to start. Close the external GUI before using built-in EasyTier.");
                meshStatus.ForeColor = Green;
                return;
            }
            detectedEasyTierPath = FindEasyTierCore(customEasyTierPath);
            detectedEasyTierGuiPath = FindEasyTierGui();
            if (!String.IsNullOrEmpty(detectedEasyTierPath))
            {
                if (MissingPacketLibrary(detectedEasyTierPath))
                {
                    meshStatus.Text = Ui("● 检测到 easytier-core.exe，但缺少 Packet.dll：点「一键获取」自动下载校验官方完整包。", "● Packet.dll missing. Download the verified package.");
                    meshStatus.ForeColor = Amber;
                }
                else
                {
                    meshStatus.Text = Ui("已找到完整的 easytier-core.exe，填写网络名/密钥后点「启动内置 EasyTier」即可一键组网。", "EasyTier found. Enter the network and secret, then click Start EasyTier.");
                    meshStatus.ForeColor = Muted;
                }
            }
            else if (!String.IsNullOrEmpty(detectedEasyTierGuiPath))
            {
                meshStatus.Text = Ui("本机安装的是 EasyTier GUI（不含独立 easytier-core.exe）。请点「打开 EasyTier GUI」入网后点刷新，或点「一键获取」下载核心。", "Open EasyTier GUI, join the network and refresh, or download the standalone core.");
                meshStatus.ForeColor = Amber;
            }
            else
            {
                meshStatus.Text = Ui("未找到 easytier-core.exe：可点「一键获取」自动下载官方校验版，或点「选择程序」指定路径。", "Download the verified EasyTier package or browse for easytier-core.exe.");
                meshStatus.ForeColor = Muted;
            }
        }
    }
}
