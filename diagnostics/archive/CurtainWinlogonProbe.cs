using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using System.Windows.Forms;

internal static class Program
{
    private const string ServiceNameConst = "RemoteInputCurtainProbe";

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length >= 3 && string.Equals(args[0], "--service", StringComparison.OrdinalIgnoreCase))
        {
            ServiceBase.Run(new ProbeService(args[1], args[2]));
            return 0;
        }
        if (args.Length >= 3 && string.Equals(args[0], "--worker", StringComparison.OrdinalIgnoreCase))
        {
            return Worker.Run(args[1], args[2]);
        }
        if (args.Length >= 3 && string.Equals(args[0], "--winlogon-curtain", StringComparison.OrdinalIgnoreCase))
        {
            return WinlogonCurtain.Run(args[1], args[2]);
        }
        Console.Error.WriteLine("Usage: CurtainWinlogonProbe.exe --service|--worker|--winlogon-curtain <logPath> <ffmpegPath>");
        return 2;
    }

    internal static void AppendLog(string logPath, string line)
    {
        try
        {
            string entry = "[" + DateTime.Now.ToString("HH:mm:ss.fff") + "] " + line + Environment.NewLine;
            File.AppendAllText(logPath, entry, Encoding.UTF8);
        }
        catch { }
    }

    private sealed class ProbeService : ServiceBase
    {
        private readonly string _logPath;
        private readonly string _ffmpegPath;
        private readonly ManualResetEventSlim _stopEvent = new ManualResetEventSlim(false);
        private Thread _runner;
        private IntPtr _workerProcess = IntPtr.Zero;

        public ProbeService(string logPath, string ffmpegPath)
        {
            ServiceName = ServiceNameConst;
            _logPath = logPath;
            _ffmpegPath = ffmpegPath;
        }

        protected override void OnStart(string[] args)
        {
            _runner = new Thread(RunService) { IsBackground = true };
            _runner.Start();
        }

        protected override void OnStop()
        {
            _stopEvent.Set();
            IntPtr h = Interlocked.Exchange(ref _workerProcess, IntPtr.Zero);
            if (h != IntPtr.Zero)
            {
                try { Native.TerminateProcess(h, 0); } catch { }
                Native.CloseHandle(h);
            }
            if (_runner != null)
                _runner.Join(3000);
        }

        private void RunService()
        {
            IntPtr selfToken = IntPtr.Zero;
            IntPtr dupToken = IntPtr.Zero;
            try
            {
                AppendLog(_logPath, "SERVICE_START identity=" + WindowsIdentity.GetCurrent().Name +
                    " session=" + Process.GetCurrentProcess().SessionId);

                uint sessionId = Native.WTSGetActiveConsoleSessionId();
                AppendLog(_logPath, "ACTIVE_CONSOLE_SESSION=" + sessionId);
                if (sessionId == 0xFFFFFFFF)
                {
                    AppendLog(_logPath, "ERROR no active console session");
                    return;
                }

                if (!Native.OpenProcessToken(Native.GetCurrentProcess(), Native.TOKEN_ALL_ACCESS, out selfToken))
                {
                    AppendLog(_logPath, "ERROR OpenProcessToken win32=" + Marshal.GetLastWin32Error());
                    return;
                }

                if (!Native.DuplicateTokenEx(selfToken, Native.MAXIMUM_ALLOWED, IntPtr.Zero,
                    Native.SecurityImpersonation, Native.TokenPrimary, out dupToken))
                {
                    AppendLog(_logPath, "ERROR DuplicateTokenEx win32=" + Marshal.GetLastWin32Error());
                    return;
                }

                if (!Native.SetTokenInformation(dupToken, Native.TokenSessionId, ref sessionId, sizeof(uint)))
                {
                    AppendLog(_logPath, "ERROR SetTokenInformation(TokenSessionId) win32=" + Marshal.GetLastWin32Error());
                    return;
                }

                uint uiAccess = 1;
                bool uiAccessOk = Native.SetTokenInformation(dupToken, Native.TokenUIAccess, ref uiAccess, sizeof(uint));
                AppendLog(_logPath, "SET_TOKEN_UIACCESS ok=" + uiAccessOk + " win32=" + (uiAccessOk ? 0 : Marshal.GetLastWin32Error()));

                string exePath = Process.GetCurrentProcess().MainModule.FileName;
                string cmdLine = "\"" + exePath + "\" --worker \"" + _logPath + "\" \"" + _ffmpegPath + "\"";
                var si = new Native.STARTUPINFO();
                si.cb = Marshal.SizeOf(typeof(Native.STARTUPINFO));
                si.lpDesktop = "WinSta0\\Default";
                Native.PROCESS_INFORMATION pi;

                if (!Native.CreateProcessAsUserW(dupToken, exePath, cmdLine, IntPtr.Zero, IntPtr.Zero, false,
                    Native.CREATE_NO_WINDOW | Native.CREATE_UNICODE_ENVIRONMENT, IntPtr.Zero,
                    Path.GetDirectoryName(exePath), ref si, out pi))
                {
                    AppendLog(_logPath, "ERROR CreateProcessAsUserW win32=" + Marshal.GetLastWin32Error());
                    return;
                }

                AppendLog(_logPath, "WORKER_SPAWNED pid=" + pi.dwProcessId);
                Native.CloseHandle(pi.hThread);
                _workerProcess = pi.hProcess;

                for (int i = 0; i < 1200 && !_stopEvent.IsSet; i++)
                {
                    uint wait = Native.WaitForSingleObject(pi.hProcess, 100);
                    if (wait == Native.WAIT_OBJECT_0)
                    {
                        uint exitCode;
                        Native.GetExitCodeProcess(pi.hProcess, out exitCode);
                        AppendLog(_logPath, "WORKER_EXITED code=" + exitCode);
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                AppendLog(_logPath, "SERVICE_EXCEPTION " + ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                IntPtr h = Interlocked.Exchange(ref _workerProcess, IntPtr.Zero);
                if (h != IntPtr.Zero) Native.CloseHandle(h);
                if (dupToken != IntPtr.Zero) Native.CloseHandle(dupToken);
                if (selfToken != IntPtr.Zero) Native.CloseHandle(selfToken);
                AppendLog(_logPath, "SERVICE_DONE");
                try { Stop(); } catch { }
            }
        }
    }

    private static class Worker
    {
        public static int Run(string logPath, string ffmpegPath)
        {
            try
            {
                Native.EnableDpiAwareness();
                uint uiAccessVal = ProbeUtil.QuerySelfUIAccess();
                AppendLog(logPath, "PHASE1_START desktop=Default identity=" + WindowsIdentity.GetCurrent().Name +
                    " session=" + Process.GetCurrentProcess().SessionId +
                    " uiAccess=" + uiAccessVal + " is64=" + Environment.Is64BitProcess);

                // Phase 1A: Synthetic capture-exclusion + ZBID_UIACCESS + MagShowSystemCursor check on Default
                Rectangle[] monitors = Native.GetMonitorBounds();
                AppendLog(logPath, "PHASE1_MONITORS count=" + monitors.Length + " primary=" +
                    (monitors.Length > 0 ? monitors[0].ToString() : "none"));

                string verifyResult = ProbeUtil.VerifyPatchAndBand(monitors);
                AppendLog(logPath, "PHASE1_VERIFY_CAPTURE " + verifyResult);

                // Phase 1B: 6-second live Default curtain (does NOT swallow Win key so user can test Start Menu!)
                AppendLog(logPath, "PHASE1_LIVE_CURTAIN_BEGIN duration=6s (move mouse & press Win key; Esc exits immediately)");
                string liveResult = ProbeUtil.RunTimedCurtain(logPath, ffmpegPath, "WinSta0\\Default", monitors, 6000, false);
                AppendLog(logPath, "PHASE1_LIVE_CURTAIN_END " + liveResult);

                // Phase 2: Wait for user to trigger UAC or press Win+L (Lock -> Space -> LogonUI)
                AppendLog(logPath, "PHASE2_WAITING_FOR_WINLOGON trigger UAC or press Win+L (then Space on Win11 lock curtain) within 60s");
                string lastDesk = ProbeUtil.QueryInputDesktopName();
                bool testedWinlogon = false;
                Stopwatch sw = Stopwatch.StartNew();

                while (sw.ElapsedMilliseconds < 65000)
                {
                    string desk = ProbeUtil.QueryInputDesktopName();
                    if (!string.Equals(desk, lastDesk, StringComparison.OrdinalIgnoreCase))
                    {
                        AppendLog(logPath, "DESKTOP_CHANGED from=" + lastDesk + " to=" + desk);
                        lastDesk = desk;
                    }

                    if (!testedWinlogon && string.Equals(desk, "Winlogon", StringComparison.OrdinalIgnoreCase))
                    {
                        // Confirm Winlogon stays active (not the brief Win+L transition flash before LockApp).
                        Thread.Sleep(450);
                        if (string.Equals(ProbeUtil.QueryInputDesktopName(), "Winlogon", StringComparison.OrdinalIgnoreCase))
                        {
                            testedWinlogon = true;
                            SpawnWinlogonCurtain(logPath, ffmpegPath);
                        }
                    }
                    else if (testedWinlogon && string.Equals(desk, "Default", StringComparison.OrdinalIgnoreCase))
                    {
                        AppendLog(logPath, "RETURNED_TO_DEFAULT elapsedMs=" + sw.ElapsedMilliseconds);
                        return 0;
                    }
                    Thread.Sleep(150);
                }

                AppendLog(logPath, "TIMEOUT testedWinlogon=" + testedWinlogon + " lastDesk=" + lastDesk);
                return testedWinlogon ? 0 : 1;
            }
            catch (Exception ex)
            {
                AppendLog(logPath, "WORKER_EXCEPTION " + ex.GetType().Name + ": " + ex.Message);
                return 1;
            }
            finally
            {
                ProbeUtil.ForceRestoreCursor();
            }
        }

        private static void SpawnWinlogonCurtain(string logPath, string ffmpegPath)
        {
            string exePath = Process.GetCurrentProcess().MainModule.FileName;
            string cmdLine = "\"" + exePath + "\" --winlogon-curtain \"" + logPath + "\" \"" + ffmpegPath + "\"";
            var si = new Native.STARTUPINFO();
            si.cb = Marshal.SizeOf(typeof(Native.STARTUPINFO));
            si.lpDesktop = "WinSta0\\Winlogon";
            Native.PROCESS_INFORMATION pi;

            if (!Native.CreateProcessW(exePath, cmdLine, IntPtr.Zero, IntPtr.Zero, false,
                Native.CREATE_NO_WINDOW, IntPtr.Zero, Path.GetDirectoryName(exePath), ref si, out pi))
            {
                AppendLog(logPath, "PHASE2_SPAWN_FAIL win32=" + Marshal.GetLastWin32Error());
                return;
            }
            AppendLog(logPath, "PHASE2_WINLOGON_CHILD_SPAWNED pid=" + pi.dwProcessId);
            Native.CloseHandle(pi.hThread);
            try
            {
                uint wait = Native.WaitForSingleObject(pi.hProcess, 15000);
                if (wait != Native.WAIT_OBJECT_0)
                {
                    AppendLog(logPath, "PHASE2_WINLOGON_CHILD_TIMEOUT terminating");
                    Native.TerminateProcess(pi.hProcess, 1);
                }
                else
                {
                    uint code;
                    Native.GetExitCodeProcess(pi.hProcess, out code);
                    AppendLog(logPath, "PHASE2_WINLOGON_CHILD_EXITED code=" + code);
                }
            }
            finally
            {
                Native.CloseHandle(pi.hProcess);
            }
        }
    }

    private static class WinlogonCurtain
    {
        public static int Run(string logPath, string ffmpegPath)
        {
            try
            {
                Native.EnableDpiAwareness();
                bool composing;
                int dwmRc = Native.DwmIsCompositionEnabled(out composing);
                uint uiAccess = ProbeUtil.QuerySelfUIAccess();
                string fg = ProbeUtil.DescribeForegroundWindow();
                Rectangle[] monitors = Native.GetMonitorBounds();

                AppendLog(logPath, "PHASE2_START desktop=Winlogon uiAccess=" + uiAccess +
                    " is64=" + Environment.Is64BitProcess +
                    " dwmRc=" + dwmRc + " composing=" + composing +
                    " monitors=" + monitors.Length + " fg=(" + fg + ")");

                string verify = ProbeUtil.VerifyPatchAndBand(monitors);
                AppendLog(logPath, "PHASE2_VERIFY_CAPTURE " + verify);

                AppendLog(logPath, "PHASE2_LIVE_CURTAIN_BEGIN duration=4s (Esc exits immediately)");
                string live = ProbeUtil.RunTimedCurtain(logPath, ffmpegPath, "WinSta0\\Winlogon", monitors, 4000, true);
                AppendLog(logPath, "PHASE2_LIVE_CURTAIN_END " + live);
                return 0;
            }
            catch (Exception ex)
            {
                AppendLog(logPath, "PHASE2_EXCEPTION " + ex.GetType().Name + ": " + ex.Message);
                return 1;
            }
            finally
            {
                ProbeUtil.ForceRestoreCursor();
            }
        }
    }

    private static class ProbeUtil
    {
        internal static uint QuerySelfUIAccess()
        {
            IntPtr token;
            if (!Native.OpenProcessToken(Native.GetCurrentProcess(), Native.TOKEN_QUERY, out token))
                return 99;
            try
            {
                uint val;
                int retLen;
                if (!Native.GetTokenInformation(token, Native.TokenUIAccess, out val, sizeof(uint), out retLen))
                    return 98;
                return val;
            }
            finally { Native.CloseHandle(token); }
        }

        internal static string QueryInputDesktopName()
        {
            IntPtr hDesk = Native.OpenInputDesktop(0, false, Native.DESKTOP_READOBJECTS);
            if (hDesk == IntPtr.Zero) return "ERR(" + Marshal.GetLastWin32Error() + ")";
            try
            {
                byte[] buf = new byte[512];
                int needed;
                if (!Native.GetUserObjectInformationW(hDesk, Native.UOI_NAME, buf, buf.Length, out needed) || needed <= 0)
                    return "UNKNOWN";
                string s = Encoding.Unicode.GetString(buf, 0, Math.Min(needed, buf.Length));
                int nul = s.IndexOf('\0');
                return nul >= 0 ? s.Substring(0, nul) : s;
            }
            finally { Native.CloseDesktop(hDesk); }
        }

        internal static string DescribeForegroundWindow()
        {
            IntPtr hwnd = Native.GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return "hwnd=0";
            uint pid;
            Native.GetWindowThreadProcessId(hwnd, out pid);
            string procName = "pid:" + pid;
            try { procName = Process.GetProcessById((int)pid).ProcessName; } catch { }
            var sb = new StringBuilder(128);
            Native.GetClassNameW(hwnd, sb, sb.Capacity);
            uint band = 0;
            bool bandOk = Native.TryGetWindowBand(hwnd, out band);
            return "proc=" + procName + " class=" + sb + " band=" + (bandOk ? band.ToString() : "err");
        }

        internal static string VerifyPatchAndBand(Rectangle[] monitors)
        {
            if (monitors.Length == 0) return "no_monitors";
            Rectangle b = monitors[0];
            var patch = new Rectangle(b.Left + 8, b.Top + 8, 48, 48);
            var sample = new Point(patch.Left + 24, patch.Top + 24);
            uint magenta = (uint)(Color.Magenta.R | (Color.Magenta.G << 8) | (Color.Magenta.B << 16));
            uint black = 0;

            using (var witness = new CoverWindow(patch, Color.Magenta, false))
            {
                witness.ShowOnTop();
                uint pxWitness = SamplePixel(sample, magenta);
                uint pxPlain;
                using (var plain = new CoverWindow(patch, Color.Black, false))
                {
                    plain.ShowOnTop();
                    pxPlain = SamplePixel(sample, black);
                }
                using (var excluded = new CoverWindow(patch, Color.Black, true))
                {
                    excluded.ShowOnTop();
                    uint pxExcluded = SamplePixel(sample, magenta);
                    return string.Format(
                        "band={0} uiAccessBand={1} affinityOk={2} affinity=0x{3:X} witness={4} plain={5} excludedPass={6}",
                        excluded.Band, excluded.Band == Native.ZBID_UIACCESS,
                        excluded.AffinityOk, excluded.ActualAffinity,
                        pxWitness == magenta, pxPlain == black, pxExcluded == magenta);
                }
            }
        }

        private static uint SamplePixel(Point sample, uint expected)
        {
            uint px = uint.MaxValue;
            for (int i = 0; i < 4; i++)
            {
                Native.DwmFlush();
                px = Native.CapturePixel(sample);
                if (px == expected) return px;
                Thread.Sleep(35);
            }
            return px;
        }

        internal static string RunTimedCurtain(string logPath, string ffmpegPath, string desktopName,
            Rectangle[] monitors, int durationMs, bool exitIfLeavesWinlogon)
        {
            var covers = new List<CoverWindow>();
            bool magInit = false;
            bool magHideOk = false;
            int magErr = 0;
            IntPtr hook = IntPtr.Zero;
            int escaped = 0;
            string ffmpegStats = "skipped";
            string cursorInfoStr = "";
            string fgMidStr = "";

            try
            {
                foreach (Rectangle m in monitors)
                    covers.Add(new CoverWindow(m, Color.Black, true));
                uint firstBand = covers.Count > 0 ? covers[0].Band : 0;
                uint firstAff = covers.Count > 0 ? covers[0].ActualAffinity : 0;

                Native.KeyboardHook onKey = delegate(int code, IntPtr msg, IntPtr data)
                {
                    if (code >= 0)
                    {
                        long m = msg.ToInt64();
                        int vk = Marshal.ReadInt32(data);
                        int flags = Marshal.ReadInt32(data, 8);
                        bool physical = (flags & 0x12) == 0;
                        if (physical && (m == 0x0100 || m == 0x0104) && vk == 0x1B)
                            Interlocked.Exchange(ref escaped, 1);
                    }
                    return Native.CallNextHookEx(hook, code, msg, data);
                };
                hook = Native.SetWindowsHookEx(13, onKey, Native.GetModuleHandle(null), 0);

                foreach (CoverWindow w in covers)
                    w.ShowOnTop();

                try
                {
                    magInit = Native.MagInitialize();
                    if (magInit)
                    {
                        magHideOk = Native.MagShowSystemCursor(false);
                        if (!magHideOk) magErr = Marshal.GetLastWin32Error();
                    }
                    else
                    {
                        magErr = Marshal.GetLastWin32Error();
                    }
                }
                catch (Exception ex) { magErr = ex.HResult; }

                var ci = new Native.CURSORINFO { cbSize = Marshal.SizeOf(typeof(Native.CURSORINFO)) };
                bool ciOk = Native.GetCursorInfo(ref ci);
                cursorInfoStr = string.Format("ciOk={0} flags=0x{1:X} hCur=0x{2:X} pos=({3},{4})",
                    ciOk, ci.flags, ci.hCursor.ToInt64(), ci.ptScreenPos.x, ci.ptScreenPos.y);

                // Run FFmpeg capture mid-hold on a background thread so our UI thread pumps messages & Esc.
                var ffDone = new ManualResetEventSlim(false);
                var ffThread = new Thread(() =>
                {
                    try
                    {
                        Thread.Sleep(Math.Min(1200, durationMs / 3));
                        if (Volatile.Read(ref escaped) == 0 && File.Exists(ffmpegPath))
                            ffmpegStats = CaptureFfmpegStats(ffmpegPath, desktopName, ci);
                    }
                    catch (Exception ex) { ffmpegStats = "ex=" + ex.Message; }
                    finally { ffDone.Set(); }
                }) { IsBackground = true };
                ffThread.Start();

                var ctx = new ApplicationContext();
                var sw = Stopwatch.StartNew();
                bool sampledFg = false;
                var timer = new System.Windows.Forms.Timer { Interval = 50 };
                timer.Tick += delegate
                {
                    if (Volatile.Read(ref escaped) != 0 || sw.ElapsedMilliseconds >= durationMs)
                    {
                        timer.Stop();
                        ctx.ExitThread();
                        return;
                    }
                    if (exitIfLeavesWinlogon &&
                        !string.Equals(QueryInputDesktopName(), "Winlogon", StringComparison.OrdinalIgnoreCase))
                    {
                        timer.Stop();
                        ctx.ExitThread();
                        return;
                    }
                    if (!sampledFg && sw.ElapsedMilliseconds >= Math.Min(2000, durationMs / 2))
                    {
                        sampledFg = true;
                        fgMidStr = DescribeForegroundWindow();
                    }
                    foreach (CoverWindow w in covers)
                        w.ReassertTopmost();
                };
                timer.Start();
                Application.Run(ctx);
                timer.Dispose();
                GC.KeepAlive(onKey);
                ffDone.Wait(2500);

                return string.Format(
                    "band={0} affinity=0x{1:X} magInit={2} magHide={3} magErr={4} escaped={5} cursor=({6}) fgMid=({7}) ffmpeg=({8})",
                    firstBand, firstAff, magInit, magHideOk, magErr, escaped != 0,
                    cursorInfoStr, fgMidStr, ffmpegStats);
            }
            finally
            {
                if (magInit)
                {
                    try { Native.MagShowSystemCursor(true); } catch { }
                    try { Native.MagUninitialize(); } catch { }
                }
                if (hook != IntPtr.Zero) Native.UnhookWindowsHookEx(hook);
                foreach (CoverWindow w in covers) w.Dispose();
            }
        }

        internal static void ForceRestoreCursor()
        {
            try
            {
                if (Native.MagInitialize())
                {
                    Native.MagShowSystemCursor(true);
                    Native.MagUninitialize();
                }
            }
            catch { }
        }

        private static string CaptureFfmpegStats(string ffmpegPath, string desktopName, Native.CURSORINFO ci)
        {
            // Full primary frame check (proves WDA_EXCLUDEFROMCAPTURE lets gdigrab see desktop/LogonUI through black cover)
            byte[] full = RunFfmpegRaw(ffmpegPath, desktopName,
                "-hide_banner -loglevel error -f gdigrab -framerate 5 -draw_mouse 1 -i desktop -vframes 1 -f rawvideo -pix_fmt rgb24 -");
            int totalPx = full.Length / 3;
            int step = Math.Max(1, totalPx / 4096);
            int samples = 0, nonBlack = 0;
            var colors = new HashSet<int>();
            for (int p = 0; p < totalPx; p += step)
            {
                int off = p * 3;
                int rgb = (full[off] << 16) | (full[off + 1] << 8) | full[off + 2];
                samples++;
                if (rgb != 0) nonBlack++;
                if (colors.Count < 256) colors.Add(rgb);
            }

            // Cursor crop diff check (draw_mouse 1 vs 0 while MagShowSystemCursor(FALSE) is active)
            int cursorDiff = -1;
            if ((ci.flags & 1) != 0 && ci.ptScreenPos.x >= 0 && ci.ptScreenPos.y >= 0)
            {
                int cx = Math.Max(0, ci.ptScreenPos.x - 48);
                int cy = Math.Max(0, ci.ptScreenPos.y - 48);
                byte[] withM = RunFfmpegRaw(ffmpegPath, desktopName, string.Format(
                    "-hide_banner -loglevel error -f gdigrab -framerate 10 -draw_mouse 1 -offset_x {0} -offset_y {1} -video_size 96x96 -i desktop -vframes 1 -f rawvideo -pix_fmt rgb24 -",
                    cx, cy));
                byte[] noM = RunFfmpegRaw(ffmpegPath, desktopName, string.Format(
                    "-hide_banner -loglevel error -f gdigrab -framerate 10 -draw_mouse 0 -offset_x {0} -offset_y {1} -video_size 96x96 -i desktop -vframes 1 -f rawvideo -pix_fmt rgb24 -",
                    cx, cy));
                int n = Math.Min(withM.Length, noM.Length);
                cursorDiff = 0;
                for (int i = 0; i + 2 < n; i += 3)
                    if (withM[i] != noM[i] || withM[i + 1] != noM[i + 1] || withM[i + 2] != noM[i + 2]) cursorDiff++;
            }

            return string.Format("bytes={0} nonBlack={1}/{2} colors={3} cursorDiff={4}",
                full.Length, nonBlack, samples, colors.Count, cursorDiff);
        }

        private static byte[] RunFfmpegRaw(string ffmpegPath, string desktopName, string args)
        {
            var sa = new Native.SECURITY_ATTRIBUTES { nLength = Marshal.SizeOf(typeof(Native.SECURITY_ATTRIBUTES)), bInheritHandle = true };
            IntPtr hRead, hWrite;
            if (!Native.CreatePipe(out hRead, out hWrite, ref sa, 0)) return new byte[0];
            Native.SetHandleInformation(hRead, Native.HANDLE_FLAG_INHERIT, 0);

            IntPtr hProc = IntPtr.Zero, hThread = IntPtr.Zero;
            try
            {
                var si = new Native.STARTUPINFO();
                si.cb = Marshal.SizeOf(typeof(Native.STARTUPINFO));
                si.lpDesktop = desktopName;
                si.dwFlags = Native.STARTF_USESTDHANDLES;
                si.hStdOutput = hWrite;
                si.hStdError = IntPtr.Zero;
                si.hStdInput = IntPtr.Zero;

                string cmd = "\"" + ffmpegPath + "\" " + args;
                Native.PROCESS_INFORMATION pi;
                if (!Native.CreateProcessW(ffmpegPath, cmd, IntPtr.Zero, IntPtr.Zero, true,
                    Native.CREATE_NO_WINDOW, IntPtr.Zero, Path.GetDirectoryName(ffmpegPath), ref si, out pi))
                    return new byte[0];

                hProc = pi.hProcess;
                hThread = pi.hThread;
                Native.CloseHandle(hWrite);
                hWrite = IntPtr.Zero;

                var ms = new MemoryStream();
                var done = new ManualResetEventSlim(false);
                var t = new Thread(() =>
                {
                    try
                    {
                        byte[] buf = new byte[65536];
                        using (var fs = new FileStream(new Microsoft.Win32.SafeHandles.SafeFileHandle(hRead, false), FileAccess.Read))
                        {
                            int n;
                            while ((n = fs.Read(buf, 0, buf.Length)) > 0)
                            {
                                ms.Write(buf, 0, n);
                                if (ms.Length > 40 * 1024 * 1024) break;
                            }
                        }
                    }
                    catch { }
                    finally { done.Set(); }
                }) { IsBackground = true };
                t.Start();

                if (!done.Wait(4500))
                    try { Native.TerminateProcess(hProc, 1); } catch { }
                Native.WaitForSingleObject(hProc, 1000);
                return ms.ToArray();
            }
            finally
            {
                if (hWrite != IntPtr.Zero) Native.CloseHandle(hWrite);
                if (hRead != IntPtr.Zero) Native.CloseHandle(hRead);
                if (hThread != IntPtr.Zero) Native.CloseHandle(hThread);
                if (hProc != IntPtr.Zero) Native.CloseHandle(hProc);
            }
        }
    }

    private sealed class CoverWindow : IDisposable
    {
        private const string ClassName = "RemoteInputCurtainProbeWindow";
        private static readonly Native.WndProc StaticWndProc = Dispatch;
        private static readonly Dictionary<IntPtr, CoverWindow> Map = new Dictionary<IntPtr, CoverWindow>();
        private static bool registered;

        private readonly Rectangle bounds;
        private IntPtr hwnd;
        private IntPtr brush;

        internal uint Band { get; private set; }
        internal bool AffinityOk { get; private set; }
        internal uint ActualAffinity { get; private set; }

        internal CoverWindow(Rectangle bounds, Color color, bool exclude)
        {
            this.bounds = bounds;
            EnsureRegistered();
            uint colorRef = (uint)(color.R | (color.G << 8) | (color.B << 16));
            brush = Native.CreateSolidBrush(colorRef);
            const uint WS_POPUP = 0x80000000u;
            const uint exStyle = 0x00000008u | 0x00080000u | 0x00000020u | 0x00000080u | 0x08000000u;
            IntPtr mod = Native.GetModuleHandle(null);
            hwnd = Native.TryCreateWindowInBand(exStyle, ClassName, "", WS_POPUP,
                bounds.X, bounds.Y, bounds.Width, bounds.Height, IntPtr.Zero, IntPtr.Zero, mod, IntPtr.Zero, Native.ZBID_UIACCESS);
            if (hwnd == IntPtr.Zero)
                hwnd = Native.CreateWindowEx(exStyle, ClassName, "", WS_POPUP,
                    bounds.X, bounds.Y, bounds.Width, bounds.Height, IntPtr.Zero, IntPtr.Zero, mod, IntPtr.Zero);
            if (hwnd == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateWindow failed");

            Map[hwnd] = this;
            uint band;
            if (Native.TryGetWindowBand(hwnd, out band)) Band = band;
            Native.SetLayeredWindowAttributes(hwnd, 0, 255, 2);
            if (exclude)
            {
                const uint WDA_EXCLUDEFROMCAPTURE = 0x11;
                uint actual;
                AffinityOk = Native.SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE) &&
                    Native.GetWindowDisplayAffinity(hwnd, out actual) && actual == WDA_EXCLUDEFROMCAPTURE;
                Native.GetWindowDisplayAffinity(hwnd, out actual);
                ActualAffinity = actual;
            }
        }

        private static void EnsureRegistered()
        {
            if (registered) return;
            var wc = new Native.WNDCLASSEX
            {
                cbSize = (uint)Marshal.SizeOf(typeof(Native.WNDCLASSEX)),
                lpfnWndProc = StaticWndProc,
                hInstance = Native.GetModuleHandle(null),
                lpszClassName = ClassName,
            };
            Native.RegisterClassEx(ref wc);
            registered = true;
        }

        private static IntPtr Dispatch(IntPtr h, uint msg, IntPtr w, IntPtr l)
        {
            CoverWindow cw;
            if (Map.TryGetValue(h, out cw))
            {
                if (msg == 0x0014) // WM_ERASEBKGND
                {
                    Native.RECT rc;
                    if (cw.brush != IntPtr.Zero && Native.GetClientRect(h, out rc))
                        Native.FillRect(w, ref rc, cw.brush);
                    return new IntPtr(1);
                }
                if (msg == 0x000F) // WM_PAINT
                {
                    Native.PAINTSTRUCT ps;
                    IntPtr hdc = Native.BeginPaint(h, out ps);
                    if (hdc != IntPtr.Zero)
                    {
                        if (cw.brush != IntPtr.Zero) Native.FillRect(hdc, ref ps.rcPaint, cw.brush);
                        Native.EndPaint(h, ref ps);
                    }
                    return IntPtr.Zero;
                }
                if (msg == 0x0021) return new IntPtr(3); // MA_NOACTIVATE
            }
            return Native.DefWindowProc(h, msg, w, l);
        }

        internal void ShowOnTop()
        {
            Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, bounds.X, bounds.Y, bounds.Width, bounds.Height, 0x0250);
            Native.InvalidateRect(hwnd, IntPtr.Zero, true);
            Native.UpdateWindow(hwnd);
        }

        internal void ReassertTopmost()
        {
            if (hwnd != IntPtr.Zero)
                Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, bounds.X, bounds.Y, bounds.Width, bounds.Height, 0x0250);
        }

        public void Dispose()
        {
            if (hwnd != IntPtr.Zero)
            {
                Map.Remove(hwnd);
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

    private static class Native
    {
        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        public const uint ZBID_UIACCESS = 2;
        public const uint TOKEN_QUERY = 0x0008;
        public const uint TOKEN_ALL_ACCESS = 0x000F01FF;
        public const uint MAXIMUM_ALLOWED = 0x02000000;
        public const int SecurityImpersonation = 2;
        public const int TokenPrimary = 1;
        public const int TokenSessionId = 12;
        public const int TokenUIAccess = 26;
        public const uint CREATE_NO_WINDOW = 0x08000000;
        public const uint CREATE_UNICODE_ENVIRONMENT = 0x00000400;
        public const uint WAIT_OBJECT_0 = 0x00000000;
        public const uint STARTF_USESTDHANDLES = 0x00000100;
        public const uint HANDLE_FLAG_INHERIT = 0x00000001;
        public const uint DESKTOP_READOBJECTS = 0x0001;
        public const int UOI_NAME = 2;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct STARTUPINFO
        {
            public int cb;
            public string lpReserved;
            public string lpDesktop;
            public string lpTitle;
            public uint dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
            public short wShowWindow, cbReserved2;
            public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public uint dwProcessId, dwThreadId; }

        [StructLayout(LayoutKind.Sequential)]
        public struct SECURITY_ATTRIBUTES { public int nLength; public IntPtr lpSecurityDescriptor; public bool bInheritHandle; }

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        public struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int x, y; }

        [StructLayout(LayoutKind.Sequential)]
        public struct CURSORINFO { public int cbSize, flags; public IntPtr hCursor; public POINT ptScreenPos; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct WNDCLASSEX
        {
            public uint cbSize, style;
            public WndProc lpfnWndProc;
            public int cbClsExtra, cbWndExtra;
            public IntPtr hInstance, hIcon, hCursor, hbrBackground;
            public string lpszMenuName, lpszClassName;
            public IntPtr hIconSm;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct PAINTSTRUCT
        {
            public IntPtr hdc;
            public bool fErase;
            public RECT rcPaint;
            public bool fRestore, fIncUpdate;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] rgbReserved;
        }

        public delegate IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
        public delegate IntPtr KeyboardHook(int code, IntPtr message, IntPtr data);
        public delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, ref RECT lprcMonitor, IntPtr dwData);

        public static void EnableDpiAwareness()
        {
            try { if (SetProcessDpiAwarenessContext(new IntPtr(-4))) return; } catch (EntryPointNotFoundException) { }
            SetProcessDPIAware();
        }

        public static Rectangle[] GetMonitorBounds()
        {
            var result = new List<Rectangle>();
            MonitorEnumProc cb = delegate(IntPtr hMon, IntPtr hdc, ref RECT r, IntPtr data)
            {
                var info = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
                if (GetMonitorInfo(hMon, ref info))
                {
                    int w = info.rcMonitor.Right - info.rcMonitor.Left;
                    int h = info.rcMonitor.Bottom - info.rcMonitor.Top;
                    if (w > 0 && h > 0) result.Add(new Rectangle(info.rcMonitor.Left, info.rcMonitor.Top, w, h));
                }
                return true;
            };
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, cb, IntPtr.Zero);
            return result.ToArray();
        }

        public static IntPtr TryCreateWindowInBand(uint exStyle, string cls, string title, uint style,
            int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param, uint band)
        {
            try { return CreateWindowInBand(exStyle, cls, title, style, x, y, w, h, parent, menu, inst, param, band); }
            catch (EntryPointNotFoundException) { return IntPtr.Zero; }
        }

        public static bool TryGetWindowBand(IntPtr hWnd, out uint band)
        {
            band = 0;
            try { return GetWindowBand(hWnd, out band); }
            catch (EntryPointNotFoundException) { return false; }
        }

        public static uint CapturePixel(Point sample)
        {
            IntPtr src = GetDC(IntPtr.Zero);
            if (src == IntPtr.Zero) return uint.MaxValue;
            IntPtr dst = IntPtr.Zero, bmp = IntPtr.Zero, old = IntPtr.Zero;
            try
            {
                dst = CreateCompatibleDC(src);
                bmp = CreateCompatibleBitmap(src, 1, 1);
                if (dst == IntPtr.Zero || bmp == IntPtr.Zero) return uint.MaxValue;
                old = SelectObject(dst, bmp);
                if (old == IntPtr.Zero || old == new IntPtr(-1) ||
                    !BitBlt(dst, 0, 0, 1, 1, src, sample.X, sample.Y, 0x40CC0020))
                    return uint.MaxValue;
                return GetPixel(dst, 0, 0);
            }
            finally
            {
                if (old != IntPtr.Zero && old != new IntPtr(-1)) SelectObject(dst, old);
                if (bmp != IntPtr.Zero) DeleteObject(bmp);
                if (dst != IntPtr.Zero) DeleteDC(dst);
                ReleaseDC(IntPtr.Zero, src);
            }
        }

        [DllImport("dwmapi.dll")] public static extern int DwmFlush();
        [DllImport("dwmapi.dll")] public static extern int DwmIsCompositionEnabled(out bool composing);
        [DllImport("Magnification.dll", SetLastError = true)] public static extern bool MagInitialize();
        [DllImport("Magnification.dll", SetLastError = true)] public static extern bool MagUninitialize();
        [DllImport("Magnification.dll", SetLastError = true)] public static extern bool MagShowSystemCursor(bool fShowCursor);
        [DllImport("kernel32.dll")] public static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")] public static extern uint WTSGetActiveConsoleSessionId();
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool TerminateProcess(IntPtr h, uint code);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern uint WaitForSingleObject(IntPtr h, uint ms);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool GetExitCodeProcess(IntPtr h, out uint code);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool CreatePipe(out IntPtr r, out IntPtr w, ref SECURITY_ATTRIBUTES sa, uint size);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool SetHandleInformation(IntPtr h, uint mask, uint flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool CreateProcessW(string app, string cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string dir, ref STARTUPINFO si, out PROCESS_INFORMATION pi);
        [DllImport("advapi32.dll", SetLastError = true)] public static extern bool OpenProcessToken(IntPtr proc, uint access, out IntPtr token);
        [DllImport("advapi32.dll", SetLastError = true)] public static extern bool DuplicateTokenEx(IntPtr existing, uint access, IntPtr attr, int impLevel, int tokenType, out IntPtr dup);
        [DllImport("advapi32.dll", SetLastError = true)] public static extern bool SetTokenInformation(IntPtr token, int infoClass, ref uint info, int len);
        [DllImport("advapi32.dll", SetLastError = true)] public static extern bool GetTokenInformation(IntPtr token, int infoClass, out uint info, int len, out int retLen);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool CreateProcessAsUserW(IntPtr token, string app, string cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string dir, ref STARTUPINFO si, out PROCESS_INFORMATION pi);
        [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr val);
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] public static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
        [DllImport("user32.dll")] public static extern bool CloseDesktop(IntPtr desk);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool GetUserObjectInformationW(IntPtr obj, int index, byte[] buf, int len, out int needed);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassNameW(IntPtr hWnd, StringBuilder sb, int max);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool GetCursorInfo(ref CURSORINFO pci);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern ushort RegisterClassEx(ref WNDCLASSEX wc);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateWindowInBand(uint ex, string cls, string title, uint style, int x, int y, int w, int h, IntPtr p, IntPtr m, IntPtr i, IntPtr lp, uint band);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr CreateWindowEx(uint ex, string cls, string title, uint style, int x, int y, int w, int h, IntPtr p, IntPtr m, IntPtr i, IntPtr lp);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool GetWindowBand(IntPtr hWnd, out uint band);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool DestroyWindow(IntPtr hWnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr DefWindowProc(IntPtr hWnd, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] public static extern bool UpdateWindow(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool InvalidateRect(IntPtr hWnd, IntPtr rect, bool erase);
        [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr hWnd, out RECT rc);
        [DllImport("user32.dll")] public static extern IntPtr BeginPaint(IntPtr hWnd, out PAINTSTRUCT ps);
        [DllImport("user32.dll")] public static extern bool EndPaint(IntPtr hWnd, ref PAINTSTRUCT ps);
        [DllImport("user32.dll")] public static extern int FillRect(IntPtr hdc, ref RECT rc, IntPtr brush);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool SetLayeredWindowAttributes(IntPtr hWnd, uint key, byte alpha, uint flags);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint affinity);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool GetWindowDisplayAffinity(IntPtr hWnd, out uint affinity);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int w, int h, uint flags);
        [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr SetWindowsHookEx(int hook, KeyboardHook cb, IntPtr mod, uint thread);
        [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr msg, IntPtr data);
        [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc cb, IntPtr data);
        [DllImport("user32.dll", CharSet = CharSet.Auto)] private static extern bool GetMonitorInfo(IntPtr hMon, ref MONITORINFO info);
        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hdc);
        [DllImport("gdi32.dll", SetLastError = true)] public static extern IntPtr CreateSolidBrush(uint color);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr src);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr src, int w, int h);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);
        [DllImport("gdi32.dll")] private static extern uint GetPixel(IntPtr dc, int x, int y);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    }
}
