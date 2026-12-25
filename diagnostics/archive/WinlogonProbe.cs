using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Threading;

internal static class Program
{
    private const string ServiceNameConst = "RemoteInputWinlogonProbe";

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
        Console.Error.WriteLine("Usage: WinlogonProbe.exe --service <logPath> <ffmpegPath> | --worker <logPath> <ffmpegPath>");
        return 2;
    }

    internal static void AppendLog(string logPath, string line)
    {
        try
        {
            string entry = "[" + DateTime.Now.ToString("HH:mm:ss.fff") + "] " + line + Environment.NewLine;
            File.AppendAllText(logPath, entry, Encoding.UTF8);
        }
        catch
        {
        }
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
            {
                _runner.Join(3000);
            }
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

                if (!Native.DuplicateTokenEx(
                    selfToken,
                    Native.MAXIMUM_ALLOWED,
                    IntPtr.Zero,
                    Native.SecurityImpersonation,
                    Native.TokenPrimary,
                    out dupToken))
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
                int uiAccessErr = uiAccessOk ? 0 : Marshal.GetLastWin32Error();
                AppendLog(_logPath, "SET_TOKEN_UIACCESS ok=" + uiAccessOk + " win32=" + uiAccessErr);

                string exePath = Process.GetCurrentProcess().MainModule.FileName;
                string cmdLine = "\"" + exePath + "\" --worker \"" + _logPath + "\" \"" + _ffmpegPath + "\"";
                var si = new Native.STARTUPINFO();
                si.cb = Marshal.SizeOf(typeof(Native.STARTUPINFO));
                si.lpDesktop = "WinSta0\\Default";
                Native.PROCESS_INFORMATION pi;

                if (!Native.CreateProcessAsUserW(
                    dupToken,
                    exePath,
                    cmdLine,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    false,
                    Native.CREATE_NO_WINDOW | Native.CREATE_UNICODE_ENVIRONMENT,
                    IntPtr.Zero,
                    Path.GetDirectoryName(exePath),
                    ref si,
                    out pi))
                {
                    AppendLog(_logPath, "ERROR CreateProcessAsUserW win32=" + Marshal.GetLastWin32Error());
                    return;
                }

                AppendLog(_logPath, "WORKER_SPAWNED pid=" + pi.dwProcessId);
                Native.CloseHandle(pi.hThread);
                _workerProcess = pi.hProcess;

                for (int i = 0; i < 1100 && !_stopEvent.IsSet; i++)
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
                uint uiAccessVal = QuerySelfUIAccess();
                AppendLog(logPath, "WORKER_START identity=" + WindowsIdentity.GetCurrent().Name +
                    " session=" + Process.GetCurrentProcess().SessionId +
                    " uiAccess=" + uiAccessVal);

                string initialDesk = QueryInputDesktopName();
                AppendLog(logPath, "INITIAL_DESKTOP=" + initialDesk);
                AppendLog(logPath, "READY");

                bool dismissedCurtain = false;
                bool testedWinlogon = false;
                bool sawLock = false;
                string lastDesk = initialDesk;
                Stopwatch sw = Stopwatch.StartNew();

                while (sw.ElapsedMilliseconds < 95000)
                {
                    string desk = QueryInputDesktopName();
                    if (!string.Equals(desk, lastDesk, StringComparison.OrdinalIgnoreCase))
                    {
                        AppendLog(logPath, "DESKTOP_CHANGED from=" + lastDesk + " to=" + desk);
                        lastDesk = desk;
                        if (string.Equals(desk, "Winlogon", StringComparison.OrdinalIgnoreCase))
                        {
                            sawLock = true;
                        }
                    }

                    // On Windows 11, Win+L briefly flashes Winlogon then settles on Default (LockApp curtain).
                    // Once LockApp is dismissed (e.g. Space), the active desktop switches stably to Winlogon (LogonUI).
                    if (sawLock && !testedWinlogon)
                    {
                        if (string.Equals(desk, "Default", StringComparison.OrdinalIgnoreCase) && !dismissedCurtain)
                        {
                            Thread.Sleep(500);
                            string fg = RunOnCurrentDesktop(d => DescribeForegroundWindow());
                            AppendLog(logPath, "LOCK_CURTAIN_CHECK desk=" + QueryInputDesktopName() + " " + fg);
                            if (fg.IndexOf("LockApp", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                dismissedCurtain = true;
                                string res = RunOnCurrentDesktop(d => SendKeyTap(0x20, 0x39));
                                AppendLog(logPath, "DISMISS_LOCKAPP_SPACE " + res);
                                Thread.Sleep(1200);
                                continue;
                            }
                        }

                        if (string.Equals(QueryInputDesktopName(), "Winlogon", StringComparison.OrdinalIgnoreCase))
                        {
                            // Wait briefly to confirm Winlogon stays active (not the 100ms Win+L flash)
                            Thread.Sleep(600);
                            if (string.Equals(QueryInputDesktopName(), "Winlogon", StringComparison.OrdinalIgnoreCase))
                            {
                                testedWinlogon = true;
                                RunWinlogonTests(logPath, ffmpegPath);
                            }
                        }
                    }
                    else if (testedWinlogon && string.Equals(desk, "Default", StringComparison.OrdinalIgnoreCase))
                    {
                        AppendLog(logPath, "RETURNED_TO_DEFAULT elapsedMs=" + sw.ElapsedMilliseconds);
                        return 0;
                    }

                    Thread.Sleep(200);
                }

                AppendLog(logPath, "TIMEOUT testedWinlogon=" + testedWinlogon + " lastDesk=" + lastDesk);
                return testedWinlogon ? 0 : 1;
            }
            catch (Exception ex)
            {
                AppendLog(logPath, "WORKER_EXCEPTION " + ex.GetType().Name + ": " + ex.Message);
                return 1;
            }
        }

        private static uint QuerySelfUIAccess()
        {
            IntPtr token;
            if (!Native.OpenProcessToken(Native.GetCurrentProcess(), Native.TOKEN_QUERY, out token))
                return 99;
            try
            {
                uint val = 0;
                int retLen;
                if (!Native.GetTokenInformation(token, Native.TokenUIAccess, out val, sizeof(uint), out retLen))
                    return 98;
                return val;
            }
            finally
            {
                Native.CloseHandle(token);
            }
        }

        private static string QueryInputDesktopName()
        {
            IntPtr hDesk = Native.OpenInputDesktop(0, false, Native.DESKTOP_READOBJECTS);
            if (hDesk == IntPtr.Zero)
            {
                return "ERR(" + Marshal.GetLastWin32Error() + ")";
            }
            try
            {
                return GetDesktopName(hDesk);
            }
            finally
            {
                Native.CloseDesktop(hDesk);
            }
        }

        private static string GetDesktopName(IntPtr hDesk)
        {
            byte[] buf = new byte[512];
            int needed;
            if (!Native.GetUserObjectInformationW(hDesk, Native.UOI_NAME, buf, buf.Length, out needed) || needed <= 0)
            {
                return "UNKNOWN(" + Marshal.GetLastWin32Error() + ")";
            }
            int len = Math.Min(needed, buf.Length);
            string s = Encoding.Unicode.GetString(buf, 0, len);
            int nul = s.IndexOf('\0');
            return nul >= 0 ? s.Substring(0, nul) : s;
        }

        private static string RunOnCurrentDesktop(Func<string, string> action)
        {
            string result = "error";
            var done = new ManualResetEventSlim(false);
            var t = new Thread(() =>
            {
                IntPtr hDesk = IntPtr.Zero;
                try
                {
                    hDesk = Native.OpenInputDesktop(0, false, Native.DESKTOP_ALL_ACCESS);
                    if (hDesk == IntPtr.Zero) { result = "OpenInputDesktop_err=" + Marshal.GetLastWin32Error(); return; }
                    string name = GetDesktopName(hDesk);
                    if (!Native.SetThreadDesktop(hDesk)) { result = "SetThreadDesktop_err=" + Marshal.GetLastWin32Error(); return; }
                    result = action(name);
                }
                catch (Exception ex) { result = "ex=" + ex.Message; }
                finally
                {
                    if (hDesk != IntPtr.Zero) Native.CloseDesktop(hDesk);
                    done.Set();
                }
            });
            t.IsBackground = true;
            t.Start();
            done.Wait(5000);
            return result;
        }

        private static void RunWinlogonTests(string logPath, string ffmpegPath)
        {
            // Run on a brand-new thread with no GUI objects so SetThreadDesktop succeeds cleanly.
            var done = new ManualResetEventSlim(false);
            var t = new Thread(() =>
            {
                IntPtr hDesk = IntPtr.Zero;
                try
                {
                    hDesk = Native.OpenInputDesktop(0, false, Native.DESKTOP_ALL_ACCESS);
                    if (hDesk == IntPtr.Zero)
                    {
                        AppendLog(logPath, "TEST_FAIL OpenInputDesktop(ALL_ACCESS) win32=" + Marshal.GetLastWin32Error());
                        return;
                    }
                    string deskName = GetDesktopName(hDesk);
                    bool attached = Native.SetThreadDesktop(hDesk);
                    AppendLog(logPath, "WINLOGON_ATTACH desk=" + deskName + " ok=" + attached + " win32=" + (attached ? 0 : Marshal.GetLastWin32Error()));
                    if (!attached) return;

                    // Test A: GDI BitBlt capture on TRUE Winlogon desktop
                    byte[] beforeBytes;
                    string gdiSummary = CaptureGdiSummary(out beforeBytes);
                    AppendLog(logPath, "TEST_A_GDI " + gdiSummary);

                    // Test B: ffmpeg gdigrab launched directly on WinSta0\Winlogon
                    string ffSummary = TestFfmpegWinlogon(ffmpegPath);
                    AppendLog(logPath, "TEST_B_FFMPEG " + ffSummary);

                    // Test C: SendInput directly into LogonUI (Windows Hello PIN box) on Winlogon
                    string fgBefore = DescribeForegroundWindow();
                    AppendLog(logPath, "TEST_C_FG_ON_WINLOGON " + fgBefore);

                    byte[] preKeyBytes;
                    CaptureGdiSummary(out preKeyBytes);

                    // Send harmless '1', pause 1.0s so user sees the PIN dot appear, then BackSpace to clear cleanly (no Enter!)
                    string oneRes = SendKeyTap(0x31, 0x02); // '1'
                    AppendLog(logPath, "TEST_C_SEND_DIGIT_1 " + oneRes);
                    Thread.Sleep(900);

                    byte[] afterKeyBytes;
                    string afterGdi = CaptureGdiSummary(out afterKeyBytes);
                    int diffPixels = CountDiffPixels(preKeyBytes, afterKeyBytes);
                    AppendLog(logPath, "TEST_C_AFTER_DIGIT_1 diffPixels=" + diffPixels + " " + afterGdi);

                    Thread.Sleep(400);
                    string bsRes = SendKeyTap(0x08, 0x0E); // VK_BACK
                    AppendLog(logPath, "TEST_C_SEND_BACKSPACE " + bsRes);
                    Thread.Sleep(400);

                    byte[] afterBsBytes;
                    CaptureGdiSummary(out afterBsBytes);
                    int diffAfterBs = CountDiffPixels(afterKeyBytes, afterBsBytes);
                    AppendLog(logPath, "TEST_C_AFTER_BACKSPACE diffPixels=" + diffAfterBs);
                }
                catch (Exception ex)
                {
                    AppendLog(logPath, "WINLOGON_TEST_EX " + ex.GetType().Name + ": " + ex.Message);
                }
                finally
                {
                    if (hDesk != IntPtr.Zero) Native.CloseDesktop(hDesk);
                    done.Set();
                }
            });
            t.IsBackground = true;
            t.Start();
            done.Wait(25000);
        }

        private static string DescribeForegroundWindow()
        {
            IntPtr hwnd = Native.GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return "hwnd=0";
            uint pid;
            Native.GetWindowThreadProcessId(hwnd, out pid);
            string procName = "pid:" + pid;
            try { procName = Process.GetProcessById((int)pid).ProcessName; } catch { }
            var sb = new StringBuilder(128);
            Native.GetClassNameW(hwnd, sb, sb.Capacity);
            return "proc=" + procName + " class=" + sb.ToString();
        }

        private static string SendKeyTap(ushort vk, ushort scan)
        {
            var inputs = new Native.INPUT[2];
            inputs[0].type = Native.INPUT_KEYBOARD;
            inputs[0].u.ki.wVk = vk;
            inputs[0].u.ki.wScan = scan;
            inputs[0].u.ki.dwFlags = 0;

            inputs[1].type = Native.INPUT_KEYBOARD;
            inputs[1].u.ki.wVk = vk;
            inputs[1].u.ki.wScan = scan;
            inputs[1].u.ki.dwFlags = Native.KEYEVENTF_KEYUP;

            uint sent = Native.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(Native.INPUT)));
            int err = sent == inputs.Length ? 0 : Marshal.GetLastWin32Error();
            return "sent=" + sent + "/" + inputs.Length + " win32=" + err;
        }

        private static string CaptureGdiSummary(out byte[] bgraSample)
        {
            bgraSample = null;
            int w = Native.GetSystemMetrics(Native.SM_CXSCREEN);
            int h = Native.GetSystemMetrics(Native.SM_CYSCREEN);
            if (w <= 0 || h <= 0) return "size=" + w + "x" + h + " failed";

            IntPtr screenDc = Native.GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero) return "GetDC_failed win32=" + Marshal.GetLastWin32Error();
            IntPtr memDc = IntPtr.Zero;
            IntPtr bmp = IntPtr.Zero;
            IntPtr old = IntPtr.Zero;
            try
            {
                memDc = Native.CreateCompatibleDC(screenDc);
                bmp = Native.CreateCompatibleBitmap(screenDc, w, h);
                old = Native.SelectObject(memDc, bmp);
                bool ok = Native.BitBlt(memDc, 0, 0, w, h, screenDc, 0, 0, Native.SRCCOPY | Native.CAPTUREBLT);
                if (!ok) return "BitBlt_failed win32=" + Marshal.GetLastWin32Error();

                var bmi = new Native.BITMAPINFO();
                bmi.bmiHeader.biSize = Marshal.SizeOf(typeof(Native.BITMAPINFOHEADER));
                bmi.bmiHeader.biWidth = w;
                bmi.bmiHeader.biHeight = -h; // top-down
                bmi.bmiHeader.biPlanes = 1;
                bmi.bmiHeader.biBitCount = 32;
                bmi.bmiHeader.biCompression = 0;

                byte[] pixels = new byte[w * h * 4];
                int lines = Native.GetDIBits(memDc, bmp, 0, (uint)h, pixels, ref bmi, 0);
                if (lines <= 0) return "GetDIBits_failed win32=" + Marshal.GetLastWin32Error();

                int strideStep = Math.Max(1, (w * h) / 4096);
                int totalSamples = 0;
                int nonBlack = 0;
                var colors = new HashSet<int>();
                var compact = new byte[(w * h / strideStep + 1) * 4];
                int cIdx = 0;
                for (int px = 0; px < w * h; px += strideStep)
                {
                    int off = px * 4;
                    byte b = pixels[off];
                    byte g = pixels[off + 1];
                    byte r = pixels[off + 2];
                    totalSamples++;
                    int rgb = (r << 16) | (g << 8) | b;
                    if (rgb != 0) nonBlack++;
                    if (colors.Count < 256) colors.Add(rgb);
                    if (cIdx + 4 <= compact.Length)
                    {
                        compact[cIdx++] = b;
                        compact[cIdx++] = g;
                        compact[cIdx++] = r;
                        compact[cIdx++] = 0;
                    }
                }
                bgraSample = compact;
                return "size=" + w + "x" + h + " nonBlack=" + nonBlack + "/" + totalSamples + " distinctColors=" + colors.Count;
            }
            finally
            {
                if (old != IntPtr.Zero && memDc != IntPtr.Zero) Native.SelectObject(memDc, old);
                if (bmp != IntPtr.Zero) Native.DeleteObject(bmp);
                if (memDc != IntPtr.Zero) Native.DeleteDC(memDc);
                Native.ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        private static int CountDiffPixels(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return -1;
            int diff = 0;
            for (int i = 0; i + 3 < a.Length; i += 4)
            {
                if (a[i] != b[i] || a[i + 1] != b[i + 1] || a[i + 2] != b[i + 2]) diff++;
            }
            return diff;
        }

        private static string TestFfmpegWinlogon(string ffmpegPath)
        {
            if (!File.Exists(ffmpegPath)) return "skipped (ffmpeg not found: " + ffmpegPath + ")";
            var sa = new Native.SECURITY_ATTRIBUTES();
            sa.nLength = Marshal.SizeOf(typeof(Native.SECURITY_ATTRIBUTES));
            sa.bInheritHandle = true;

            IntPtr hRead, hWrite, hErrRead, hErrWrite;
            if (!Native.CreatePipe(out hRead, out hWrite, ref sa, 0))
                return "CreatePipe_failed win32=" + Marshal.GetLastWin32Error();
            if (!Native.CreatePipe(out hErrRead, out hErrWrite, ref sa, 0))
            {
                Native.CloseHandle(hRead);
                Native.CloseHandle(hWrite);
                return "CreatePipeErr_failed win32=" + Marshal.GetLastWin32Error();
            }

            Native.SetHandleInformation(hRead, Native.HANDLE_FLAG_INHERIT, 0);
            Native.SetHandleInformation(hErrRead, Native.HANDLE_FLAG_INHERIT, 0);

            IntPtr hProc = IntPtr.Zero;
            IntPtr hThread = IntPtr.Zero;
            try
            {
                var si = new Native.STARTUPINFO();
                si.cb = Marshal.SizeOf(typeof(Native.STARTUPINFO));
                si.lpDesktop = "WinSta0\\Winlogon";
                si.dwFlags = Native.STARTF_USESTDHANDLES;
                si.hStdOutput = hWrite;
                si.hStdError = hErrWrite;
                si.hStdInput = IntPtr.Zero;

                string cmd = "\"" + ffmpegPath + "\" -hide_banner -loglevel error -f gdigrab -framerate 5 -i desktop -vframes 1 -f rawvideo -pix_fmt rgb24 -";
                Native.PROCESS_INFORMATION pi;
                if (!Native.CreateProcessW(
                    ffmpegPath,
                    cmd,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    true,
                    Native.CREATE_NO_WINDOW,
                    IntPtr.Zero,
                    Path.GetDirectoryName(ffmpegPath),
                    ref si,
                    out pi))
                {
                    return "CreateProcessW_failed win32=" + Marshal.GetLastWin32Error();
                }

                hProc = pi.hProcess;
                hThread = pi.hThread;
                Native.CloseHandle(hWrite);
                hWrite = IntPtr.Zero;
                Native.CloseHandle(hErrWrite);
                hErrWrite = IntPtr.Zero;

                var ms = new MemoryStream();
                var errMs = new MemoryStream();
                byte[] chunk = new byte[65536];
                var readDone = new ManualResetEventSlim(false);
                var reader = new Thread(() =>
                {
                    try
                    {
                        using (var fs = new FileStream(new Microsoft.Win32.SafeHandles.SafeFileHandle(hRead, false), FileAccess.Read))
                        {
                            int n;
                            while ((n = fs.Read(chunk, 0, chunk.Length)) > 0)
                            {
                                ms.Write(chunk, 0, n);
                                if (ms.Length > 40 * 1024 * 1024) break;
                            }
                        }
                    }
                    catch { }
                    finally { readDone.Set(); }
                }) { IsBackground = true };
                reader.Start();

                var errReader = new Thread(() =>
                {
                    try
                    {
                        byte[] ebuf = new byte[4096];
                        using (var efs = new FileStream(new Microsoft.Win32.SafeHandles.SafeFileHandle(hErrRead, false), FileAccess.Read))
                        {
                            int n;
                            while ((n = efs.Read(ebuf, 0, ebuf.Length)) > 0 && errMs.Length < 4096)
                            {
                                errMs.Write(ebuf, 0, n);
                            }
                        }
                    }
                    catch { }
                }) { IsBackground = true };
                errReader.Start();

                if (!readDone.Wait(8000))
                {
                    try { Native.TerminateProcess(hProc, 1); } catch { }
                    return "timeout bytes=" + ms.Length;
                }

                Native.WaitForSingleObject(hProc, 2000);
                errReader.Join(500);
                uint exitCode;
                Native.GetExitCodeProcess(hProc, out exitCode);
                string errText = Encoding.UTF8.GetString(errMs.ToArray()).Replace("\r", " ").Replace("\n", " | ").Trim();

                byte[] data = ms.ToArray();
                int totalPx = data.Length / 3;
                int step = Math.Max(1, totalPx / 4096);
                int samples = 0, nonBlack = 0;
                var colors = new HashSet<int>();
                for (int p = 0; p < totalPx; p += step)
                {
                    int off = p * 3;
                    int rgb = (data[off] << 16) | (data[off + 1] << 8) | data[off + 2];
                    samples++;
                    if (rgb != 0) nonBlack++;
                    if (colors.Count < 256) colors.Add(rgb);
                }
                return "exit=" + exitCode + " bytes=" + data.Length + " nonBlack=" + nonBlack + "/" + samples + " distinctColors=" + colors.Count +
                    (errText.Length > 0 ? " stderr=[" + errText + "]" : "");
            }
            finally
            {
                if (hWrite != IntPtr.Zero) Native.CloseHandle(hWrite);
                if (hRead != IntPtr.Zero) Native.CloseHandle(hRead);
                if (hErrWrite != IntPtr.Zero) Native.CloseHandle(hErrWrite);
                if (hErrRead != IntPtr.Zero) Native.CloseHandle(hErrRead);
                if (hThread != IntPtr.Zero) Native.CloseHandle(hThread);
                if (hProc != IntPtr.Zero) Native.CloseHandle(hProc);
            }
        }
    }

    private static class Native
    {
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
        public const uint DESKTOP_ALL_ACCESS = 0x000F01FF;
        public const int UOI_NAME = 2;
        public const int SM_CXSCREEN = 0;
        public const int SM_CYSCREEN = 1;
        public const uint SRCCOPY = 0x00CC0020;
        public const uint CAPTUREBLT = 0x40000000;
        public const uint INPUT_KEYBOARD = 1;
        public const uint KEYEVENTF_KEYUP = 0x0002;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct STARTUPINFO
        {
            public int cb;
            public string lpReserved;
            public string lpDesktop;
            public string lpTitle;
            public uint dwX;
            public uint dwY;
            public uint dwXSize;
            public uint dwYSize;
            public uint dwXCountChars;
            public uint dwYCountChars;
            public uint dwFillAttribute;
            public uint dwFlags;
            public short wShowWindow;
            public short cbReserved2;
            public IntPtr lpReserved2;
            public IntPtr hStdInput;
            public IntPtr hStdOutput;
            public IntPtr hStdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct PROCESS_INFORMATION
        {
            public IntPtr hProcess;
            public IntPtr hThread;
            public uint dwProcessId;
            public uint dwThreadId;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct SECURITY_ATTRIBUTES
        {
            public int nLength;
            public IntPtr lpSecurityDescriptor;
            public bool bInheritHandle;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAPINFOHEADER
        {
            public int biSize;
            public int biWidth;
            public int biHeight;
            public short biPlanes;
            public short biBitCount;
            public uint biCompression;
            public uint biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public uint biClrUsed;
            public uint biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAPINFO
        {
            public BITMAPINFOHEADER bmiHeader;
            public uint bmiColors;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct INPUT
        {
            public uint type;
            public InputUnion u;
        }

        [StructLayout(LayoutKind.Explicit)]
        public struct InputUnion
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public UIntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public UIntPtr dwExtraInfo;
        }

        [DllImport("kernel32.dll")]
        public static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll")]
        public static extern uint WTSGetActiveConsoleSessionId();

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CloseHandle(IntPtr hObject);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool TerminateProcess(IntPtr hProcess, uint uExitCode);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GetExitCodeProcess(IntPtr hProcess, out uint lpExitCode);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CreatePipe(out IntPtr hReadPipe, out IntPtr hWritePipe, ref SECURITY_ATTRIBUTES lpPipeAttributes, uint nSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool SetHandleInformation(IntPtr hObject, uint dwMask, uint dwFlags);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern bool CreateProcessW(
            string lpApplicationName, string lpCommandLine, IntPtr lpProcessAttributes, IntPtr lpThreadAttributes,
            bool bInheritHandles, uint dwCreationFlags, IntPtr lpEnvironment, string lpCurrentDirectory,
            ref STARTUPINFO lpStartupInfo, out PROCESS_INFORMATION lpProcessInformation);

        [DllImport("advapi32.dll", SetLastError = true)]
        public static extern bool OpenProcessToken(IntPtr ProcessHandle, uint DesiredAccess, out IntPtr TokenHandle);

        [DllImport("advapi32.dll", SetLastError = true)]
        public static extern bool DuplicateTokenEx(
            IntPtr hExistingToken, uint dwDesiredAccess, IntPtr lpTokenAttributes,
            int ImpersonationLevel, int TokenType, out IntPtr phNewToken);

        [DllImport("advapi32.dll", SetLastError = true)]
        public static extern bool SetTokenInformation(IntPtr TokenHandle, int TokenInformationClass, ref uint TokenInformation, int TokenInformationLength);

        [DllImport("advapi32.dll", SetLastError = true)]
        public static extern bool GetTokenInformation(IntPtr TokenHandle, int TokenInformationClass, out uint TokenInformation, int TokenInformationLength, out int ReturnLength);

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern bool CreateProcessAsUserW(
            IntPtr hToken, string lpApplicationName, string lpCommandLine,
            IntPtr lpProcessAttributes, IntPtr lpThreadAttributes, bool bInheritHandles,
            uint dwCreationFlags, IntPtr lpEnvironment, string lpCurrentDirectory,
            ref STARTUPINFO lpStartupInfo, out PROCESS_INFORMATION lpProcessInformation);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr OpenInputDesktop(uint dwFlags, bool fInherit, uint dwDesiredAccess);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool SetThreadDesktop(IntPtr hDesktop);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool CloseDesktop(IntPtr hDesktop);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern bool GetUserObjectInformationW(IntPtr hObj, int nIndex, byte[] pvInfo, int nLength, out int lpnLengthNeeded);

        [DllImport("user32.dll")]
        public static extern int GetSystemMetrics(int nIndex);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern int GetClassNameW(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("gdi32.dll", SetLastError = true)]
        public static extern IntPtr CreateCompatibleDC(IntPtr hdc);

        [DllImport("gdi32.dll", SetLastError = true)]
        public static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int nWidth, int nHeight);

        [DllImport("gdi32.dll", SetLastError = true)]
        public static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);

        [DllImport("gdi32.dll", SetLastError = true)]
        public static extern bool BitBlt(IntPtr hdcDest, int xDest, int yDest, int w, int h, IntPtr hdcSrc, int xSrc, int ySrc, uint rop);

        [DllImport("gdi32.dll", SetLastError = true)]
        public static extern int GetDIBits(IntPtr hdc, IntPtr hbmp, uint uStartScan, uint cScanLines, byte[] lpvBits, ref BITMAPINFO lpbi, uint uUsage);

        [DllImport("gdi32.dll")]
        public static extern bool DeleteObject(IntPtr hObject);

        [DllImport("gdi32.dll")]
        public static extern bool DeleteDC(IntPtr hdc);
    }
}
