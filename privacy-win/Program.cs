using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace RemoteInputPrivacy
{
    internal enum CurtainDesktopMode
    {
        Ordinary = 0,
        SystemDefault = 1,
        Winlogon = 2
    }

    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length == 1 && args[0] == "--check-virtual")
            {
                try {
                    using (var output = new VirtualOutput()) {
                        output.ValidateTarget();
                        Console.WriteLine("{0}x{1} -> {2}x{3}", output.Primary.Width, output.Primary.Height,
                            output.DesktopSize.Width, output.DesktopSize.Height);
                    }
                    return 0;
                }
                catch (VirtualTargetException error) { return error.Code; }
                catch (Win32Exception error) { return error.NativeErrorCode == 5 ? 5 : 1; }
                catch (Exception) { return 1; }
            }
            bool virtualOnly = args.Length == 1 && args[0] == "--virtual";
            bool isProbe = args.Length == 1 && args[0] == "--probe";
            bool isProbeFile = args.Length == 2 && args[0] == "--probe-file";
            bool isRunStdin = args.Length == 1 && args[0] == "--run";
            bool isRunSystemDefault = args.Length == 2 && args[0] == "--run" && args[1] == "--system-desktop";
            bool isRunWinlogon = args.Length == 2 && args[0] == "--run" && args[1] == "--winlogon";
            bool isRunLease = args.Length == 4 && args[0] == "--run" && args[1] == "--lease";
            if (!virtualOnly && !isProbe && !isProbeFile && !isRunStdin && !isRunSystemDefault && !isRunWinlogon && !isRunLease)
                return 2;

            CurtainDesktopMode desktopMode = isRunWinlogon ? CurtainDesktopMode.Winlogon
                : isRunSystemDefault ? CurtainDesktopMode.SystemDefault
                : CurtainDesktopMode.Ordinary;

            try
            {
                Native.EnableDpiAwareness();
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
                bool canCompose = desktopMode == CurtainDesktopMode.Ordinary
                    ? Native.DesktopSupportsCurtain()
                    : Native.DwmCompositionActive();
                if (!canCompose)
                    throw new InvalidOperationException("The active desktop does not support a composed privacy curtain.");

                if (isProbe || isProbeFile)
                {
                    bool uiAccess;
                    VerifyCapture(Native.GetMonitorBounds(), out uiAccess);
                    string line = uiAccess ? "compatible uiaccess" : "compatible desktop";
                    if (isProbeFile)
                        File.WriteAllText(args[1], line + Environment.NewLine, Encoding.UTF8);
                    else
                        Console.WriteLine(line);
                    return 0;
                }

                ParentLease lease;
                if (isRunLease)
                    lease = ParentLease.ConnectTcp(args[2], args[3]);
                else
                    lease = ParentLease.FromStdio();

                using (lease)
                {
                    if (!lease.WaitForParent())
                        return 0;

                    if (virtualOnly)
                    {
                        using (var output = new VirtualOutput())
                        {
                            output.Activate();
                            if (!lease.Active || !Native.DesktopSupportsCurtain()) return 0;
                            using (var guard = new Curtain(lease, new Rectangle[0], CurtainDesktopMode.Ordinary, output.DesktopSize))
                            {
                                guard.Show();
                                lease.SignalReady();
                                Application.Run(guard);
                            }
                        }
                        return 0;
                    }

                    Rectangle[] monitors = Native.GetMonitorBounds();
                    if (monitors.Length == 0)
                        throw new InvalidOperationException("No active monitors were found.");
                    bool uiAccess;
                    if (desktopMode == CurtainDesktopMode.Ordinary ||
                        (desktopMode == CurtainDesktopMode.SystemDefault && Native.OrdinaryDesktopActive()))
                    {
                        VerifyCapture(monitors, out uiAccess);
                    }
                    bool readyDesktop = desktopMode == CurtainDesktopMode.Ordinary
                        ? Native.DesktopSupportsCurtain()
                        : Native.DwmCompositionActive();
                    if (!lease.Active || !readyDesktop)
                        return 0;

                    using (var curtain = new Curtain(lease, monitors, desktopMode))
                    {
                        curtain.Show();
                        lease.SignalReady();
                        Application.Run(curtain);
                    }
                    return 0;
                }
            }
            catch (Exception error)
            {
                string message = "Privacy curtain: " + error.Message;
                if (isProbeFile)
                {
                    try { File.WriteAllText(args[1], "error: " + message + Environment.NewLine, Encoding.UTF8); }
                    catch { }
                }
                else
                {
                    Console.Error.WriteLine(message);
                }
                return 1;
            }
        }

        private static void VerifyCapture(Rectangle[] monitors, out bool uiAccessActive)
        {
            if (monitors.Length == 0)
                throw new InvalidOperationException("No active monitors were found.");
            uiAccessActive = true;
            foreach (Rectangle bounds in monitors)
            {
                // Only a synthetic patch is sampled. No image is written or
                // sent anywhere. Use the same BitBlt flags as FFmpeg gdigrab.
                var patch = new Rectangle(bounds.Left + 4, bounds.Top + 4, 40, 40);
                if (!bounds.Contains(patch))
                    throw new InvalidOperationException("The monitor is too small for the capture probe.");
                var sample = new Point(patch.Left + 20, patch.Top + 20);
                using (var witness = new Cover(patch, Color.Magenta, false, false))
                {
                    witness.ShowOnTop();
                    RequireColor(sample, Color.Magenta, "the synthetic marker was not visible");
                    using (var plain = new Cover(patch, Color.Black, false, false))
                    {
                        plain.ShowOnTop();
                        RequireColor(sample, Color.Black, "the black test cover was not visible");
                    }
                    using (var excluded = new Cover(patch, Color.Black, true, false))
                    {
                        if (!excluded.IsUiAccessBand)
                            uiAccessActive = false;
                        excluded.ShowOnTop();
                        RequireColor(sample, Color.Magenta, "screen capture did not omit the black test cover");
                    }
                }
            }
        }

        private static void RequireColor(Point sample, Color expected, string failure)
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                Native.DwmFlush();
                if (Native.CapturePixel(sample) == (uint)(expected.R | (expected.G << 8) | (expected.B << 16)))
                    return;
                Thread.Sleep(35);
            }
            throw new InvalidOperationException("Privacy capture probe failed: " + failure + ".");
        }
    }

    internal sealed class VirtualTargetException : InvalidOperationException
    {
        internal readonly int Code;
        internal VirtualTargetException(int code, string message) : base(message) { Code = code; }
    }

    // Runs in the independent stdin-lease process, never inside the launcher.
    // Use only an already active indirect virtual target. No persistent display
    // settings, driver installation or fallback to a physical output on entry.
    internal sealed class VirtualOutput : IDisposable
    {
        // DISPLAYCONFIG_PATH_INFO and DISPLAYCONFIG_MODE_INFO contain no pointers.
        // Non-virtual-mode-aware QueryDisplayConfig uses a single modeIdx per endpoint.
        private const int PathSize = 72, ModeSize = 64;
        private const int TargetTechnology = 36, IndirectVirtual = 17;
        private const uint ActivePaths = 2, Supplied = 0x20, Validate = 0x40,
            Apply = 0x80, DatabaseCurrent = 15;

        [DllImport("user32.dll")] private static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
        [DllImport("user32.dll")] private static extern int QueryDisplayConfig(uint flags, ref uint paths, [Out] byte[] pathData, ref uint modes, [Out] byte[] modeData, IntPtr topology);
        [DllImport("user32.dll")] private static extern int SetDisplayConfig(uint paths, [In] byte[] pathData, uint modes, [In] byte[] modeData, uint flags);

        private uint paths, modes;
        private byte[] original, settings;
        internal Size Primary { get; private set; }
        internal Size DesktopSize { get; private set; }
        private bool changed;

        private static void Check(int rc)
        {
            if (rc != 0) throw new Win32Exception(rc, "Display configuration failed: " + rc);
        }

        private static byte[] Snapshot(out uint count, out uint modeCount, out byte[] modeData)
        {
            Check(GetDisplayConfigBufferSizes(ActivePaths, out count, out modeCount));
            var pathData = new byte[checked(count * PathSize)];
            modeData = new byte[checked(modeCount * ModeSize)];
            Check(QueryDisplayConfig(ActivePaths, ref count, pathData, ref modeCount, modeData, IntPtr.Zero));
            return pathData;
        }

        [DllImport("user32.dll")]
        private static extern int DisplayConfigGetDeviceInfo([In, Out] byte[] header);
        [DllImport("cfgmgr32.dll", CharSet=CharSet.Unicode)]
        private static extern int CM_Locate_DevNodeW(out uint node, string id, uint flags);
        [DllImport("cfgmgr32.dll")]
        private static extern int CM_Get_Parent(out uint parent, uint child, uint flags);
        [DllImport("cfgmgr32.dll", CharSet=CharSet.Unicode)]
        private static extern int CM_Get_Device_IDW(uint node, StringBuilder buffer, int length, uint flags);

        // MttVDD can report HDMI on the physical GPU. Resolve the target's
        // monitor interface to its PnP parent. Never identify it by HDMI,
        // the displayed monitor name, or a cached target number alone.
        private static bool IsVirtual(byte[] data, int offset)
        {
            if (BitConverter.ToInt32(data, offset + TargetTechnology) == IndirectVirtual) return true;
            var request = new byte[420]; // DISPLAYCONFIG_TARGET_DEVICE_NAME
            request[0] = 2; // DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME
            Buffer.BlockCopy(BitConverter.GetBytes(request.Length), 0, request, 4, 4);
            Buffer.BlockCopy(data, offset + 20, request, 8, 12);
            if (DisplayConfigGetDeviceInfo(request) != 0) return false;
            string path = Encoding.Unicode.GetString(request, 164, 256).TrimEnd('\0');
            if (!path.StartsWith(@"\\?\DISPLAY#MTT1337#", StringComparison.OrdinalIgnoreCase)) return false;
            int end = path.LastIndexOf('#');
            if (end < 20) return false;
            uint monitor, parent;
            var parentId = new StringBuilder(256);
            string id = path.Substring(4, end - 4).Replace('#', '\\');
            if (CM_Locate_DevNodeW(out monitor, id, 0) != 0 ||
                CM_Get_Parent(out parent, monitor, 0) != 0 ||
                CM_Get_Device_IDW(parent, parentId, parentId.Capacity, 0) != 0 ||
                !parentId.ToString().StartsWith(@"ROOT\DISPLAY\", StringComparison.OrdinalIgnoreCase)) return false;
            using (var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\" + parentId))
            {
                var ids = key == null ? null : key.GetValue("HardwareID") as string[];
                return ids != null && Array.Exists(ids, value => string.Equals(value, @"Root\MttVDD", StringComparison.OrdinalIgnoreCase));
            }
        }

        internal static byte[] SelectPath(byte[] data, uint count)
        {
            int selected = -1;
            for (int i = 0; i < count; i++)
            {
                int offset = i * PathSize;
                if (!IsVirtual(data, offset)) continue;
                if (selected >= 0) throw new VirtualTargetException(12, "Multiple virtual displays.");
                selected = offset;
            }
            if (selected < 0 || count < 2)
                throw new VirtualTargetException(11, "Extend the desktop to one indirect virtual monitor first.");
            byte[] path = new byte[PathSize];
            Buffer.BlockCopy(data, selected, path, 0, PathSize);
            return path;
        }

        private static int ModeOffset(byte[] data, uint count, int index, int type)
        {
            if (index < 0 || index >= count || index >= data.Length / ModeSize ||
                BitConverter.ToInt32(data, index * ModeSize) != type)
                throw new InvalidOperationException("Missing active display mode.");
            return index * ModeSize;
        }

        internal static Size PrimarySize(byte[] paths, uint count, byte[] modes, uint modeCount)
        {
            for (int i = 0; i < count; i++)
            {
                int source = ModeOffset(modes, modeCount, BitConverter.ToInt32(paths, i * PathSize + 12), 1);
                // DISPLAYCONFIG_SOURCE_MODE contains width, height, pixel format and position.
                if (BitConverter.ToInt32(modes, source + 28) != 0 ||
                    BitConverter.ToInt32(modes, source + 32) != 0) continue;
                int width = BitConverter.ToInt32(modes, source + 16);
                int height = BitConverter.ToInt32(modes, source + 20);
                if (width > 0 && height > 0) return new Size(width, height);
            }
            throw new InvalidOperationException("Cannot determine the current primary desktop size.");
        }

        internal static byte[] BuildModes(byte[] path, byte[] modes, uint count, Size size, bool keepTarget)
        {
            // Preserve the virtual adapter/source IDs. Use the primary desktop's pixels
            // even when the virtual monitor has its own smaller extended desktop.
            int source = ModeOffset(modes, count, BitConverter.ToInt32(path, 12), 1);
            byte[] result = new byte[keepTarget ? 2 * ModeSize : ModeSize];
            Buffer.BlockCopy(modes, source, result, 0, ModeSize);
            Buffer.BlockCopy(BitConverter.GetBytes(size.Width), 0, result, 16, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(size.Height), 0, result, 20, 4);
            Array.Clear(result, 28, 8);
            Array.Clear(path, 12, 4); // the only source is now mode 0
            if (keepTarget)
            {
                int target = ModeOffset(modes, count, BitConverter.ToInt32(path, 32), 2);
                Buffer.BlockCopy(modes, target, result, ModeSize, ModeSize);
                Buffer.BlockCopy(BitConverter.GetBytes(1), 0, path, 32, 4);
            }
            else
            {
                // Windows may negotiate the signal timing, never the desktop size.
                Buffer.BlockCopy(BitConverter.GetBytes(-1), 0, path, 32, 4);
                Array.Clear(path, 48, 12); // refresh rate and scan-line ordering unspecified
            }
            return result;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern bool EnumDisplaySettingsW(string device, int index, [In, Out] byte[] mode);

        private static IEnumerable<Size> VirtualSizes(byte[] path, byte[] modes, uint count)
        {
            int source = ModeOffset(modes, count, BitConverter.ToInt32(path, 12), 1);
            yield return new Size(BitConverter.ToInt32(modes, source + 16), BitConverter.ToInt32(modes, source + 20));
            // DISPLAYCONFIG_SOURCE_DEVICE_NAME: header followed by 32 WCHARs.
            var request = new byte[84];
            request[0] = 1;
            request[4] = 84;
            Buffer.BlockCopy(path, 0, request, 8, 12);
            if (DisplayConfigGetDeviceInfo(request) != 0) yield break;
            string device = Encoding.Unicode.GetString(request, 20, 64).TrimEnd('\0');
            if (device.Length == 0) yield break;
            for (int i = 0; i < 4096; i++)
            {
                var mode = new byte[220]; // DEVMODEW: dmSize, dmPelsWidth, dmPelsHeight
                mode[68] = 220;
                if (!EnumDisplaySettingsW(device, i, mode)) yield break;
                yield return new Size(BitConverter.ToInt32(mode, 172), BitConverter.ToInt32(mode, 176));
            }
        }

        internal static IEnumerable<Size> Candidates(Size primary, IEnumerable<Size> supported)
        {
            yield return primary;
            var seen = new HashSet<Size> { primary };
            var sizes = new List<Size>();
            foreach (Size size in supported)
                if (size.Width > 0 && size.Height > 0 && seen.Add(size)) sizes.Add(size);
            // Relative distance in both axes, independent of orientation and DPI.
            Func<Size, double> score = size =>
                Math.Abs(Math.Log((double)size.Width / primary.Width)) +
                Math.Abs(Math.Log((double)size.Height / primary.Height));
            sizes.Sort((a,b) => score(a).CompareTo(score(b)));
            foreach (Size size in sizes) yield return size;
        }

        internal void ValidateTarget() { Configure(false); }
        internal void Activate() { Configure(true); }

        private void Configure(bool apply)
        {
            original = Snapshot(out paths, out modes, out settings);
            Primary = PrimarySize(original, paths, settings, modes);
            byte[] target = SelectPath(original, paths);
            Check(SetDisplayConfig(paths, original, modes, settings, Supplied | Validate));
            foreach (Size size in Candidates(Primary, VirtualSizes(target, settings, modes)))
            {
                for (int attempt = 0; attempt < 4; attempt++)
                {
                    bool keepSignal = attempt >= 2;
                    if (keepSignal && BitConverter.ToInt32(target, 32) == -1) continue;
                    var path = (byte[])target.Clone();
                    byte[] selected = BuildModes(path, settings, modes, size, keepSignal);
                    if (attempt % 2 != 0)
                        Buffer.BlockCopy(BitConverter.GetBytes(128), 0, path, 44, 4);
                    uint count = (uint)(selected.Length / ModeSize);
                    int rc = SetDisplayConfig(1, path, count, selected, Supplied | Validate);
                    if (rc == 0 && apply)
                        rc = SetDisplayConfig(1, path, count, selected, Supplied | Apply);
                    if (rc == 5) Check(rc);
                    if (rc != 0) continue;
                    DesktopSize = size;
                    if (apply)
                    {
                        changed = true;
                        if (!OnlyVirtual(size))
                            throw new InvalidOperationException("Virtual output or negotiated size verification failed.");
                    }
                    return;
                }
            }
            throw new VirtualTargetException(15, "No compatible virtual display mode.");
        }

        internal static bool OnlyVirtual(Size expected)
        {
            uint current, modeCount;
            byte[] modeData;
            byte[] actual = Snapshot(out current, out modeCount, out modeData);
            return current == 1 && IsVirtual(actual, 0) &&
                PrimarySize(actual, current, modeData, modeCount) == expected;
        }

        public void Dispose()
        {
            if (!changed) return;
            // A desktop transition may temporarily deny access. Keep the lease
            // helper alive for recovery, including if its host already exited.
            for (int i = 0; i < 60; i++)
            {
                int rc = SetDisplayConfig(paths, original, modes, settings, Supplied | Apply);
                if (rc == 0) return;
                if (SetDisplayConfig(0, null, 0, null, Apply | DatabaseCurrent) == 0) return;
                Thread.Sleep(500);
            }
            throw new InvalidOperationException("Display restore failed; use Win+P to reselect the local monitor.");
        }
    }

    internal sealed class ParentLease : IDisposable
    {
        private readonly TcpClient tcp;
        private readonly Stream input;
        private readonly Stream output;
        private long lastContact;
        private int closed;

        private ParentLease(TcpClient tcp, Stream input, Stream output)
        {
            this.tcp = tcp;
            this.input = input;
            this.output = output;
            var reader = new Thread(Read) { IsBackground = true };
            reader.Start();
        }

        internal static ParentLease FromStdio()
        {
            return new ParentLease(null, Console.OpenStandardInput(), null);
        }

        internal static ParentLease ConnectTcp(string endpoint, string token)
        {
            int colon = endpoint.LastIndexOf(':');
            if (colon <= 0 || colon >= endpoint.Length - 1)
                throw new InvalidOperationException("Invalid privacy lease endpoint.");
            string host = endpoint.Substring(0, colon);
            int port;
            if (!int.TryParse(endpoint.Substring(colon + 1), out port) || port <= 0 || port > 65535)
                throw new InvalidOperationException("Invalid privacy lease port.");
            if (host != "127.0.0.1" && host != "::1" && !string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Privacy lease endpoint must be loopback.");

            var client = new TcpClient();
            client.NoDelay = true;
            client.Connect(host, port);
            NetworkStream stream = client.GetStream();
            byte[] hello = Encoding.ASCII.GetBytes(token + "\n");
            stream.Write(hello, 0, hello.Length);
            stream.Flush();
            return new ParentLease(client, stream, stream);
        }

        internal bool Active
        {
            get
            {
                long contact = Interlocked.Read(ref lastContact);
                return contact != 0 && Volatile.Read(ref closed) == 0 &&
                    Stopwatch.GetTimestamp() - contact < 8 * Stopwatch.Frequency;
            }
        }

        internal bool WaitForParent()
        {
            // Running the companion directly from a terminal must not cover
            // the desktop. Wait for a one-byte start signal on the parent pipe.
            SpinWait.SpinUntil(() => Interlocked.Read(ref lastContact) != 0 || Volatile.Read(ref closed) != 0, 2000);
            return Active;
        }

        internal void SignalReady()
        {
            if (output != null)
            {
                byte[] ready = Encoding.ASCII.GetBytes("ready\n");
                output.Write(ready, 0, ready.Length);
                output.Flush();
            }
            else
            {
                Console.WriteLine("ready");
            }
        }

        private void Read()
        {
            try
            {
                while (input.ReadByte() == 'P')
                    Interlocked.Exchange(ref lastContact, Stopwatch.GetTimestamp());
            }
            catch (IOException)
            {
                // A broken parent pipe or socket has the same meaning as EOF.
            }
            catch (ObjectDisposedException)
            {
            }
            finally
            {
                Volatile.Write(ref closed, 1);
            }
        }

        public void Dispose()
        {
            Volatile.Write(ref closed, 1);
            try { input.Dispose(); } catch { }
            if (tcp != null)
            {
                try { tcp.Close(); } catch { }
            }
        }
    }

    internal sealed class Curtain : ApplicationContext
    {
        private readonly ParentLease lease;
        private readonly List<Cover> windows = new List<Cover>();
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 50 };
        private readonly Native.KeyboardHook onKey;
        private readonly Native.WinEventProc onWinEvent;
        private IntPtr hook;
        private IntPtr winEventHook;
        private int shouldExit;
        private bool blockedLWin;
        private bool blockedRWin;
        private bool blockedAltTab;
        private bool reasserting;
        private readonly bool virtualOnly;
        private readonly CurtainDesktopMode desktopMode;
        private readonly Rectangle[] initialMonitors;
        private bool wasActiveDesktop;
        private SystemCursorGuard cursorGuard;

        private readonly Size expectedSize;
        private int displayCheck;

        internal Curtain(ParentLease lease, Rectangle[] monitors,
            CurtainDesktopMode desktopMode = CurtainDesktopMode.Ordinary,
            Size expectedSize = default(Size))
        {
            this.lease = lease;
            this.desktopMode = desktopMode;
            this.initialMonitors = monitors;
            this.expectedSize = expectedSize;
            virtualOnly = !expectedSize.IsEmpty;
            onKey = OnKey;
            onWinEvent = OnWinEvent;
            try
            {
                // Set up all covers and the physical Esc handler before any
                // monitor is covered. A failure leaves the desktop visible.
                foreach (Rectangle bounds in monitors)
                    windows.Add(new Cover(bounds, Color.Black, true, true));
                hook = Native.SetWindowsHookEx(13, onKey, Native.GetModuleHandle(null), 0);
                if (hook == IntPtr.Zero)
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not register the local Esc exit.");
                // React immediately when foreground, menus, or task switching change
                // so shell overlays cannot flash above the cover.
                if (!virtualOnly)
                    winEventHook = Native.SetWinEventHook(0x0003, 0x0015, IntPtr.Zero, onWinEvent, 0, 0, 0x0002);
                SystemEvents.DisplaySettingsChanged += DisplayChanged;
                timer.Tick += CheckLease;
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private bool IsOwnDesktopActive()
        {
            if (desktopMode == CurtainDesktopMode.Winlogon)
                return Native.WinlogonDesktopActive();
            return Native.OrdinaryDesktopActive();
        }

        private bool MonitorsUnchanged()
        {
            Rectangle[] current = Native.GetMonitorBounds();
            if (current.Length != initialMonitors.Length)
                return false;
            for (int i = 0; i < current.Length; i++)
            {
                if (current[i] != initialMonitors[i])
                    return false;
            }
            return true;
        }

        internal void Show()
        {
            bool desktopOk = desktopMode == CurtainDesktopMode.Ordinary
                ? Native.DesktopSupportsCurtain()
                : Native.DwmCompositionActive();
            if (!lease.Active || !desktopOk)
                throw new InvalidOperationException("The active desktop changed during startup.");
            foreach (Cover window in windows)
                window.ShowOnTop();
            if (!virtualOnly)
                cursorGuard = SystemCursorGuard.TryHide();
            wasActiveDesktop = IsOwnDesktopActive();
            timer.Start();
        }

        private IntPtr OnKey(int code, IntPtr message, IntPtr data)
        {
            const int KeyDown = 0x0100;
            const int KeyUp = 0x0101;
            const int SystemKeyDown = 0x0104;
            const int SystemKeyUp = 0x0105;
            const int Tab = 0x09;
            const int Escape = 0x1B;
            const int LeftWin = 0x5B;
            const int RightWin = 0x5C;
            const int InjectedFlags = 0x12;
            const int AltDownFlag = 0x20;
            if (code >= 0)
            {
                long msg = message.ToInt64();
                int vk = Marshal.ReadInt32(data);
                int flags = Marshal.ReadInt32(data, 8);
                bool physical = (flags & InjectedFlags) == 0;
                bool isDown = msg == KeyDown || msg == SystemKeyDown;
                bool isUp = msg == KeyUp || msg == SystemKeyUp;
                if (physical)
                {
                    if (isDown && vk == Escape)
                    {
                        Interlocked.Exchange(ref shouldExit, 1);
                        return Native.CallNextHookEx(hook, code, message, data);
                    }
                    if (windows.Count == 0)
                        return Native.CallNextHookEx(hook, code, message, data);
                    // Swallow local Win and Alt+Tab keys so physical shell hotkeys
                    // cannot open Start Menu / Task View / Task Switcher. Remote
                    // injected keys and local Esc / Ctrl+Alt+Del remain unaffected.
                    if (vk == LeftWin)
                    {
                        if (isDown)
                        {
                            blockedLWin = true;
                            return new IntPtr(1);
                        }
                        if (isUp && blockedLWin)
                        {
                            blockedLWin = false;
                            return new IntPtr(1);
                        }
                    }
                    else if (vk == RightWin)
                    {
                        if (isDown)
                        {
                            blockedRWin = true;
                            return new IntPtr(1);
                        }
                        if (isUp && blockedRWin)
                        {
                            blockedRWin = false;
                            return new IntPtr(1);
                        }
                    }
                    else if (vk == Tab)
                    {
                        if (isDown && (flags & AltDownFlag) != 0)
                        {
                            blockedAltTab = true;
                            return new IntPtr(1);
                        }
                        if (isUp && blockedAltTab)
                        {
                            blockedAltTab = false;
                            return new IntPtr(1);
                        }
                    }
                }
            }
            return Native.CallNextHookEx(hook, code, message, data);
        }

        private void OnWinEvent(IntPtr eventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint eventThread, uint eventTime)
        {
            if (Volatile.Read(ref shouldExit) != 0 || idObject != 0 || idChild != 0)
                return;
            ReassertAllTopmost();
        }

        private bool ReassertAllTopmost()
        {
            if (reasserting)
                return true;
            reasserting = true;
            try
            {
                foreach (Cover window in windows)
                {
                    if (!window.ReassertTopmost())
                        return false;
                }
                return true;
            }
            finally
            {
                reasserting = false;
            }
        }

        private void DisplayChanged(object sender, EventArgs args)
        {
            // Topology queries can be temporarily denied while Windows locks.
            // Recheck the pinned mode or monitor bounds on the UI thread.
            if (virtualOnly || desktopMode != CurtainDesktopMode.Ordinary)
                Interlocked.Exchange(ref displayCheck, 1);
            else
                Interlocked.Exchange(ref shouldExit, 1);
        }

        private void CheckLease(object sender, EventArgs args)
        {
            if (Volatile.Read(ref shouldExit) != 0 || !lease.Active)
            {
                ExitThread();
                return;
            }
            if (virtualOnly)
            {
                // This mode has no windows to keep on top. Never switch into
                // the protected desktop. Losing the parent still restores outputs.
                if (!Native.OrdinaryDesktopActive())
                {
                    Interlocked.Exchange(ref displayCheck, 1);
                    return;
                }
                if (Interlocked.Exchange(ref displayCheck, 0) != 0)
                {
                    try { if (VirtualOutput.OnlyVirtual(expectedSize)) return; }
                    catch (Exception) { /* Fail closed if the topology cannot be verified. */ }
                    ExitThread();
                }
                return;
            }
            if (desktopMode != CurtainDesktopMode.Ordinary)
            {
                if (!Native.DwmCompositionActive())
                {
                    ExitThread();
                    return;
                }
                if (Interlocked.Exchange(ref displayCheck, 0) != 0 && !MonitorsUnchanged())
                {
                    ExitThread();
                    return;
                }
                bool ownActive = IsOwnDesktopActive();
                if (ownActive && !wasActiveDesktop)
                {
                    if (cursorGuard != null) cursorGuard.EnsureHidden();
                    else cursorGuard = SystemCursorGuard.TryHide();
                }
                wasActiveDesktop = ownActive;
                if (!ReassertAllTopmost() && ownActive)
                    ExitThread();
                return;
            }
            if (!Native.DesktopSupportsCurtain() || !ReassertAllTopmost())
                ExitThread();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                timer.Dispose();
                SystemEvents.DisplaySettingsChanged -= DisplayChanged;
                if (winEventHook != IntPtr.Zero)
                {
                    Native.UnhookWinEvent(winEventHook);
                    winEventHook = IntPtr.Zero;
                }
                if (hook != IntPtr.Zero)
                {
                    Native.UnhookWindowsHookEx(hook);
                    hook = IntPtr.Zero;
                }
                foreach (Cover window in windows)
                    window.Dispose();
                windows.Clear();
                if (cursorGuard != null)
                {
                    cursorGuard.Dispose();
                    cursorGuard = null;
                }
            }
            base.Dispose(disposing);
        }
    }

    internal sealed class SystemCursorGuard : IDisposable
    {
        private static int activeCount;
        private static bool hooksInstalled;
        private static readonly object Sync = new object();
        private int disposed;

        private SystemCursorGuard()
        {
            lock (Sync)
            {
                if (!hooksInstalled)
                {
                    hooksInstalled = true;
                    AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
                    AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
                }
            }
        }

        internal static SystemCursorGuard TryHide()
        {
            if (!Environment.Is64BitProcess)
                return null;
            try
            {
                if (!Native.MagInitialize())
                    return null;
                if (!Native.MagShowSystemCursor(false))
                {
                    Native.MagUninitialize();
                    return null;
                }
                Interlocked.Increment(ref activeCount);
                return new SystemCursorGuard();
            }
            catch (DllNotFoundException) { return null; }
            catch (EntryPointNotFoundException) { return null; }
        }

        internal void EnsureHidden()
        {
            if (Volatile.Read(ref disposed) != 0)
                return;
            try { Native.MagShowSystemCursor(false); }
            catch { }
        }

        private static void OnProcessExit(object sender, EventArgs e) { RestoreAll(); }
        private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e) { RestoreAll(); }

        private static void RestoreAll()
        {
            if (Interlocked.Exchange(ref activeCount, 0) <= 0)
                return;
            try
            {
                Native.MagShowSystemCursor(true);
                Native.MagUninitialize();
            }
            catch { }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0)
                return;
            if (Interlocked.Decrement(ref activeCount) <= 0)
            {
                Interlocked.Exchange(ref activeCount, 0);
                try
                {
                    Native.MagShowSystemCursor(true);
                    Native.MagUninitialize();
                }
                catch { }
            }
        }
    }

    internal sealed class Cover : IDisposable
    {
        private const string WindowClassName = "RemoteInputPrivacyCoverWindow";
        private static readonly Native.WndProc StaticWndProc = DispatchWndProc;
        private static readonly Dictionary<IntPtr, Cover> Instances = new Dictionary<IntPtr, Cover>();
        private static bool classRegistered;

        private readonly Rectangle bounds;
        private readonly bool pinOnShow;
        private IntPtr hwnd;
        private IntPtr brush;
        private bool pinTopmost;
        private uint band;

        internal bool IsUiAccessBand { get { return band == Native.ZBID_UIACCESS; } }

        internal Cover(Rectangle bounds, Color color, bool exclude, bool pinOnShow)
        {
            this.bounds = bounds;
            this.pinOnShow = pinOnShow;
            EnsureClassRegistered();
            try
            {
                uint colorRef = (uint)(color.R | (color.G << 8) | (color.B << 16));
                brush = Native.CreateSolidBrush(colorRef);
                if (brush == IntPtr.Zero)
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not create cover brush.");

                const uint WS_POPUP = 0x80000000u;
                const uint WS_EX_TOPMOST = 0x00000008u;
                const uint WS_EX_TRANSPARENT = 0x00000020u;
                const uint WS_EX_TOOLWINDOW = 0x00000080u;
                const uint WS_EX_LAYERED = 0x00080000u;
                const uint WS_EX_NOACTIVATE = 0x08000000u;
                uint exStyle = WS_EX_TOPMOST | WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
                IntPtr module = Native.GetModuleHandle(null);

                // Prefer ZBID_UIACCESS when running with a signed uiAccess="true"
                // manifest from a trusted location (covers Start Menu / Taskbar /
                // shell bands above ZBID_DESKTOP). Fall back to standard desktop
                // band when running unsigned/portable.
                hwnd = Native.TryCreateWindowInBand(
                    exStyle, WindowClassName, "", WS_POPUP,
                    bounds.X, bounds.Y, bounds.Width, bounds.Height,
                    IntPtr.Zero, IntPtr.Zero, module, IntPtr.Zero, Native.ZBID_UIACCESS);
                if (hwnd == IntPtr.Zero)
                {
                    hwnd = Native.CreateWindowEx(
                        exStyle, WindowClassName, "", WS_POPUP,
                        bounds.X, bounds.Y, bounds.Width, bounds.Height,
                        IntPtr.Zero, IntPtr.Zero, module, IntPtr.Zero);
                }
                if (hwnd == IntPtr.Zero)
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not create privacy cover window.");

                Instances[hwnd] = this;
                Native.TryGetWindowBand(hwnd, out band);

                // A layered, transparent-to-hit-testing window passes input
                // through to the desktop while it is still visually opaque.
                if (!Native.SetLayeredWindowAttributes(hwnd, 0, 255, 2))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not set cover opacity.");
                const uint ExcludeFromCapture = 0x11;
                uint actual;
                if (exclude && (!Native.SetWindowDisplayAffinity(hwnd, ExcludeFromCapture) ||
                    !Native.GetWindowDisplayAffinity(hwnd, out actual) || actual != ExcludeFromCapture))
                    throw new InvalidOperationException("This Windows desktop does not support capture exclusion.");
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private static void EnsureClassRegistered()
        {
            if (classRegistered)
                return;
            var wc = new Native.WNDCLASSEX
            {
                cbSize = (uint)Marshal.SizeOf(typeof(Native.WNDCLASSEX)),
                style = 0,
                lpfnWndProc = StaticWndProc,
                cbClsExtra = 0,
                cbWndExtra = 0,
                hInstance = Native.GetModuleHandle(null),
                hIcon = IntPtr.Zero,
                hCursor = IntPtr.Zero,
                hbrBackground = IntPtr.Zero,
                lpszMenuName = null,
                lpszClassName = WindowClassName,
                hIconSm = IntPtr.Zero
            };
            ushort atom = Native.RegisterClassEx(ref wc);
            if (atom == 0)
            {
                int err = Marshal.GetLastWin32Error();
                if (err != 1410) // ERROR_CLASS_ALREADY_EXISTS
                    throw new Win32Exception(err, "Could not register privacy cover window class.");
            }
            classRegistered = true;
        }

        private static IntPtr DispatchWndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            Cover cover;
            if (Instances.TryGetValue(hWnd, out cover))
                return cover.HandleMessage(hWnd, msg, wParam, lParam);
            return Native.DefWindowProc(hWnd, msg, wParam, lParam);
        }

        private IntPtr HandleMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            const uint WM_ERASEBKGND = 0x0014;
            const uint WM_PAINT = 0x000F;
            const uint WM_MOUSEACTIVATE = 0x0021;
            const uint WM_WINDOWPOSCHANGING = 0x0046;
            const uint WM_DPICHANGED = 0x02E0;
            const int MA_NOACTIVATE = 3;

            if (msg == WM_MOUSEACTIVATE)
                return new IntPtr(MA_NOACTIVATE);

            if (msg == WM_DPICHANGED && pinTopmost)
                return IntPtr.Zero;

            if (msg == WM_ERASEBKGND)
            {
                Native.RECT rc;
                if (brush != IntPtr.Zero && Native.GetClientRect(hWnd, out rc))
                    Native.FillRect(wParam, ref rc, brush);
                return new IntPtr(1);
            }

            if (msg == WM_PAINT)
            {
                Native.PAINTSTRUCT ps;
                IntPtr hdc = Native.BeginPaint(hWnd, out ps);
                if (hdc != IntPtr.Zero)
                {
                    if (brush != IntPtr.Zero)
                        Native.FillRect(hdc, ref ps.rcPaint, brush);
                    Native.EndPaint(hWnd, ref ps);
                }
                return IntPtr.Zero;
            }

            if (msg == WM_WINDOWPOSCHANGING && pinTopmost && lParam != IntPtr.Zero)
            {
                const uint SWP_NOSIZE = 0x0001;
                const uint SWP_NOMOVE = 0x0002;
                const uint SWP_NOZORDER = 0x0004;
                const uint SWP_NOACTIVATE = 0x0010;
                const uint SWP_HIDEWINDOW = 0x0080;

                var pos = (Native.WINDOWPOS)Marshal.PtrToStructure(lParam, typeof(Native.WINDOWPOS));
                pos.hwndInsertAfter = Native.HWND_TOPMOST;
                pos.x = bounds.X;
                pos.y = bounds.Y;
                pos.cx = bounds.Width;
                pos.cy = bounds.Height;
                pos.flags &= ~(SWP_NOSIZE | SWP_NOMOVE | SWP_NOZORDER | SWP_HIDEWINDOW);
                pos.flags |= SWP_NOACTIVATE;
                Marshal.StructureToPtr(pos, lParam, false);
            }

            return Native.DefWindowProc(hWnd, msg, wParam, lParam);
        }

        internal void ShowOnTop()
        {
            if (pinOnShow)
                pinTopmost = true;
            const uint Flags = 0x0250; // SWP_NOACTIVATE | SWP_SHOWWINDOW | SWP_NOOWNERZORDER
            if (!Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, bounds.X, bounds.Y, bounds.Width, bounds.Height, Flags))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not place the privacy cover.");
            Native.InvalidateRect(hwnd, IntPtr.Zero, true);
            Native.UpdateWindow(hwnd);
        }

        internal bool ReassertTopmost()
        {
            const uint Flags = 0x0250; // SWP_NOACTIVATE | SWP_SHOWWINDOW | SWP_NOOWNERZORDER
            return hwnd != IntPtr.Zero && Native.IsWindowVisible(hwnd) &&
                Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, bounds.X, bounds.Y, bounds.Width, bounds.Height, Flags);
        }

        public void Dispose()
        {
            pinTopmost = false;
            if (hwnd != IntPtr.Zero)
            {
                Instances.Remove(hwnd);
                Native.DestroyWindow(hwnd);
                hwnd = IntPtr.Zero;
            }
            if (brush != IntPtr.Zero)
            {
                Native.DeleteObject(brush);
                brush = IntPtr.Zero;
            }
        }
    }

    internal static class Native
    {
        internal static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        internal const uint ZBID_UIACCESS = 2;

        [StructLayout(LayoutKind.Sequential)]
        internal struct WINDOWPOS
        {
            public IntPtr hwnd;
            public IntPtr hwndInsertAfter;
            public int x;
            public int y;
            public int cx;
            public int cy;
            public uint flags;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct WNDCLASSEX
        {
            public uint cbSize;
            public uint style;
            public WndProc lpfnWndProc;
            public int cbClsExtra;
            public int cbWndExtra;
            public IntPtr hInstance;
            public IntPtr hIcon;
            public IntPtr hCursor;
            public IntPtr hbrBackground;
            public string lpszMenuName;
            public string lpszClassName;
            public IntPtr hIconSm;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct PAINTSTRUCT
        {
            public IntPtr hdc;
            public bool fErase;
            public RECT rcPaint;
            public bool fRestore;
            public bool fIncUpdate;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
            public byte[] rgbReserved;
        }

        internal delegate IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
        internal delegate IntPtr KeyboardHook(int code, IntPtr message, IntPtr data);
        internal delegate void WinEventProc(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);
        internal delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, ref RECT lprcMonitor, IntPtr dwData);

        internal static IntPtr TryCreateWindowInBand(
            uint exStyle, string className, string windowName, uint style,
            int x, int y, int width, int height,
            IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param, uint band)
        {
            try
            {
                return CreateWindowInBand(exStyle, className, windowName, style, x, y, width, height, parent, menu, instance, param, band);
            }
            catch (EntryPointNotFoundException)
            {
                return IntPtr.Zero;
            }
        }

        internal static bool TryGetWindowBand(IntPtr hwnd, out uint band)
        {
            band = 0;
            try
            {
                return GetWindowBand(hwnd, out band);
            }
            catch (EntryPointNotFoundException)
            {
                return false;
            }
        }

        internal static Rectangle[] GetMonitorBounds()
        {
            var result = new List<Rectangle>();
            MonitorEnumProc callback = delegate(IntPtr hMonitor, IntPtr hdc, ref RECT rect, IntPtr data)
            {
                var info = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
                if (GetMonitorInfo(hMonitor, ref info))
                {
                    int w = info.rcMonitor.Right - info.rcMonitor.Left;
                    int h = info.rcMonitor.Bottom - info.rcMonitor.Top;
                    if (w > 0 && h > 0)
                        result.Add(new Rectangle(info.rcMonitor.Left, info.rcMonitor.Top, w, h));
                }
                return true;
            };
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero);
            if (result.Count > 0)
                return result.ToArray();

            Screen[] screens = Screen.AllScreens;
            var fallback = new Rectangle[screens.Length];
            for (int i = 0; i < screens.Length; i++)
                fallback[i] = screens[i].Bounds;
            return fallback;
        }

        internal static void EnableDpiAwareness()
        {
            try
            {
                if (SetProcessDpiAwarenessContext(new IntPtr(-4)))
                    return;
            }
            catch (EntryPointNotFoundException)
            {
                // Per-monitor v2 is not available on old versions.
            }
            SetProcessDPIAware();
        }

        internal static bool DwmCompositionActive()
        {
            bool composing;
            return DwmIsCompositionEnabled(out composing) == 0 && composing;
        }

        internal static bool DesktopSupportsCurtain()
        {
            int notificationState;
            if (!DwmCompositionActive() ||
                SHQueryUserNotificationState(out notificationState) != 0 ||
                notificationState == 1)
                return false;
            return OrdinaryDesktopActive();
        }

        internal static bool OrdinaryDesktopActive()
        {
            return ActiveInputDesktopIs("Default");
        }

        internal static bool WinlogonDesktopActive()
        {
            return ActiveInputDesktopIs("Winlogon");
        }

        private static bool ActiveInputDesktopIs(string expected)
        {
            IntPtr desktop = OpenInputDesktop(0, false, 1);
            if (desktop == IntPtr.Zero)
                return false;
            try
            {
                var name = new StringBuilder(64);
                uint required;
                int receivesInput;
                return GetUserObjectInformation(desktop, 2, name, 128, out required) &&
                    String.Equals(name.ToString(), expected, StringComparison.OrdinalIgnoreCase) &&
                    GetUserObjectInformation(desktop, 6, out receivesInput, 4, out required) && receivesInput != 0;
            }
            finally
            {
                CloseDesktop(desktop);
            }
        }

        internal static uint CapturePixel(Point sample)
        {
            IntPtr source = GetDC(IntPtr.Zero);
            if (source == IntPtr.Zero)
                return uint.MaxValue;
            IntPtr target = IntPtr.Zero, bitmap = IntPtr.Zero, old = IntPtr.Zero;
            try
            {
                target = CreateCompatibleDC(source);
                bitmap = CreateCompatibleBitmap(source, 1, 1);
                if (target == IntPtr.Zero || bitmap == IntPtr.Zero)
                    return uint.MaxValue;
                old = SelectObject(target, bitmap);
                if (old == IntPtr.Zero || old == new IntPtr(-1) ||
                    !BitBlt(target, 0, 0, 1, 1, source, sample.X, sample.Y, 0x40CC0020))
                    return uint.MaxValue;
                return GetPixel(target, 0, 0);
            }
            finally
            {
                if (old != IntPtr.Zero && old != new IntPtr(-1))
                    SelectObject(target, old);
                if (bitmap != IntPtr.Zero)
                    DeleteObject(bitmap);
                if (target != IntPtr.Zero)
                    DeleteDC(target);
                ReleaseDC(IntPtr.Zero, source);
            }
        }

        [DllImport("dwmapi.dll")] internal static extern int DwmFlush();
        [DllImport("dwmapi.dll")] private static extern int DwmIsCompositionEnabled(out bool composing);
        [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
        [DllImport("user32.dll")] private static extern bool SetProcessDpiAwarenessContext(IntPtr value);
        [DllImport("user32.dll")] private static extern bool SetProcessDPIAware();
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] internal static extern ushort RegisterClassEx(ref WNDCLASSEX lpwcx);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr CreateWindowInBand(uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle, int x, int y, int nWidth, int nHeight, IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam, uint dwBand);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] internal static extern IntPtr CreateWindowEx(uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle, int x, int y, int nWidth, int nHeight, IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool GetWindowBand(IntPtr hWnd, out uint pdwBand);
        [DllImport("user32.dll", SetLastError = true)] internal static extern bool DestroyWindow(IntPtr hWnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern IntPtr DefWindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] internal static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")] internal static extern bool UpdateWindow(IntPtr hWnd);
        [DllImport("user32.dll")] internal static extern bool InvalidateRect(IntPtr hWnd, IntPtr lpRect, bool bErase);
        [DllImport("user32.dll")] internal static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);
        [DllImport("user32.dll")] internal static extern IntPtr BeginPaint(IntPtr hWnd, out PAINTSTRUCT lpPaint);
        [DllImport("user32.dll")] internal static extern bool EndPaint(IntPtr hWnd, ref PAINTSTRUCT lpPaint);
        [DllImport("user32.dll")] internal static extern int FillRect(IntPtr hDC, ref RECT lprc, IntPtr hbr);
        [DllImport("user32.dll", SetLastError = true)] internal static extern bool SetLayeredWindowAttributes(IntPtr window, uint key, byte alpha, uint flags);
        [DllImport("user32.dll", SetLastError = true)] internal static extern bool SetWindowDisplayAffinity(IntPtr window, uint affinity);
        [DllImport("user32.dll", SetLastError = true)] internal static extern bool GetWindowDisplayAffinity(IntPtr window, out uint affinity);
        [DllImport("user32.dll", SetLastError = true)] internal static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll", SetLastError = true)] internal static extern IntPtr SetWindowsHookEx(int hook, KeyboardHook callback, IntPtr module, uint thread);
        [DllImport("user32.dll")] internal static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
        [DllImport("user32.dll")] internal static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] internal static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmodWinEventProc, WinEventProc lpfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);
        [DllImport("user32.dll")] internal static extern bool UnhookWinEvent(IntPtr hWinEventHook);
        [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);
        [DllImport("user32.dll", CharSet = CharSet.Auto)] private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] internal static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll")] private static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
        [DllImport("user32.dll")] private static extern bool CloseDesktop(IntPtr desktop);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetUserObjectInformation(IntPtr obj, int index, StringBuilder data, uint bytes, out uint needed);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetUserObjectInformation(IntPtr obj, int index, out int data, uint bytes, out uint needed);
        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr dc);
        [DllImport("gdi32.dll", SetLastError = true)] internal static extern IntPtr CreateSolidBrush(uint crColor);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr source);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr source, int width, int height);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr target, int x, int y, int width, int height, IntPtr source, int sx, int sy, uint rop);
        [DllImport("gdi32.dll")] private static extern uint GetPixel(IntPtr dc, int x, int y);
        [DllImport("gdi32.dll")] internal static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
        [DllImport("Magnification.dll", SetLastError = true)] internal static extern bool MagInitialize();
        [DllImport("Magnification.dll", SetLastError = true)] internal static extern bool MagUninitialize();
        [DllImport("Magnification.dll", SetLastError = true)] internal static extern bool MagShowSystemCursor(bool fShowCursor);
    }
}
