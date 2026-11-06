using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace RemoteInputPrivacy
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length != 1 || (args[0] != "--run" && args[0] != "--probe"))
                return 2;

            try
            {
                Native.EnableDpiAwareness();
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
                if (!Native.DesktopSupportsCurtain())
                    throw new InvalidOperationException("The active desktop does not support a composed privacy curtain.");

                if (args[0] == "--probe")
                {
                    VerifyCapture(Screen.AllScreens);
                    Console.WriteLine("compatible");
                    return 0;
                }

                var lease = new ParentLease();
                if (!lease.WaitForParent())
                    return 0;

                Screen[] screens = Screen.AllScreens;
                VerifyCapture(screens);
                if (!lease.Active || !Native.DesktopSupportsCurtain())
                    return 0;

                using (var curtain = new Curtain(lease, screens))
                {
                    curtain.Show();
                    Console.WriteLine("ready");
                    Application.Run(curtain);
                }
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine("Privacy curtain: " + error.Message);
                return 1;
            }
        }

        private static void VerifyCapture(Screen[] screens)
        {
            if (screens.Length == 0)
                throw new InvalidOperationException("No active monitors were found.");
            foreach (Screen screen in screens)
            {
                // Only a synthetic patch is sampled. No image is written or
                // sent anywhere. Use the same BitBlt flags as FFmpeg gdigrab.
                Rectangle bounds = screen.Bounds;
                var patch = new Rectangle(bounds.Left + 4, bounds.Top + 4, 40, 40);
                if (!bounds.Contains(patch))
                    throw new InvalidOperationException("The monitor is too small for the capture probe.");
                var sample = new Point(patch.Left + 20, patch.Top + 20);
                using (var witness = new Cover(patch, Color.Magenta, false))
                {
                    witness.ShowOnTop();
                    RequireColor(sample, Color.Magenta, "the synthetic marker was not visible");
                    using (var plain = new Cover(patch, Color.Black, false))
                    {
                        plain.ShowOnTop();
                        RequireColor(sample, Color.Black, "the black test cover was not visible");
                    }
                    using (var excluded = new Cover(patch, Color.Black, true))
                    {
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

    internal sealed class ParentLease
    {
        private long lastContact;
        private int closed;

        internal ParentLease()
        {
            var reader = new Thread(Read) { IsBackground = true };
            reader.Start();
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
            SpinWait.SpinUntil(() => Interlocked.Read(ref lastContact) != 0 || Volatile.Read(ref closed) != 0, 1000);
            return Active;
        }

        private void Read()
        {
            try
            {
                using (var input = Console.OpenStandardInput())
                {
                    while (input.ReadByte() == 'P')
                        Interlocked.Exchange(ref lastContact, Stopwatch.GetTimestamp());
                }
            }
            catch (System.IO.IOException)
            {
                // A broken parent pipe has the same meaning as EOF.
            }
            finally
            {
                Volatile.Write(ref closed, 1);
            }
        }
    }

    internal sealed class Curtain : ApplicationContext
    {
        private readonly ParentLease lease;
        private readonly List<Cover> windows = new List<Cover>();
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 150 };
        private readonly Native.KeyboardHook onKey;
        private IntPtr hook;
        private int shouldExit;

        internal Curtain(ParentLease lease, Screen[] screens)
        {
            this.lease = lease;
            onKey = OnKey;
            try
            {
                // Set up all covers and the physical Esc handler before any
                // monitor is covered. A failure leaves the desktop visible.
                foreach (Screen screen in screens)
                    windows.Add(new Cover(screen.Bounds, Color.Black, true));
                hook = Native.SetWindowsHookEx(13, onKey, Native.GetModuleHandle(null), 0);
                if (hook == IntPtr.Zero)
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not register the local Esc exit.");
                SystemEvents.DisplaySettingsChanged += DisplayChanged;
                timer.Tick += CheckLease;
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal void Show()
        {
            if (!lease.Active || !Native.DesktopSupportsCurtain())
                throw new InvalidOperationException("The active desktop changed during startup.");
            foreach (Cover window in windows)
                window.ShowOnTop();
            timer.Start();
        }

        private IntPtr OnKey(int code, IntPtr message, IntPtr data)
        {
            const int KeyDown = 0x0100;
            const int SystemKeyDown = 0x0104;
            const int Escape = 0x1B;
            const int InjectedFlags = 0x12;
            if (code >= 0 && (message.ToInt64() == KeyDown || message.ToInt64() == SystemKeyDown) &&
                Marshal.ReadInt32(data) == Escape && (Marshal.ReadInt32(data, 8) & InjectedFlags) == 0)
                Interlocked.Exchange(ref shouldExit, 1);
            return Native.CallNextHookEx(hook, code, message, data);
        }

        private void DisplayChanged(object sender, EventArgs args)
        {
            Interlocked.Exchange(ref shouldExit, 1);
        }

        private void CheckLease(object sender, EventArgs args)
        {
            if (Volatile.Read(ref shouldExit) != 0 || !lease.Active || !Native.DesktopSupportsCurtain())
            {
                ExitThread();
                return;
            }
            foreach (Cover window in windows)
            {
                if (!window.ReassertTopmost())
                {
                    ExitThread();
                    return;
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                timer.Dispose();
                SystemEvents.DisplaySettingsChanged -= DisplayChanged;
                if (hook != IntPtr.Zero)
                {
                    Native.UnhookWindowsHookEx(hook);
                    hook = IntPtr.Zero;
                }
                foreach (Cover window in windows)
                    window.Dispose();
                windows.Clear();
            }
            base.Dispose(disposing);
        }
    }

    internal sealed class Cover : Form
    {
        private readonly Rectangle bounds;

        internal Cover(Rectangle bounds, Color color, bool exclude)
        {
            this.bounds = bounds;
            StartPosition = FormStartPosition.Manual;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            BackColor = color;
            Bounds = bounds;
            try
            {
                // A layered, transparent-to-hit-testing window passes input
                // through to the desktop while it is still visually opaque.
                if (!Native.SetLayeredWindowAttributes(Handle, 0, 255, 2))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not set cover opacity.");
                const uint ExcludeFromCapture = 0x11;
                uint actual;
                if (exclude && (!Native.SetWindowDisplayAffinity(Handle, ExcludeFromCapture) ||
                    !Native.GetWindowDisplayAffinity(Handle, out actual) || actual != ExcludeFromCapture))
                    throw new InvalidOperationException("This Windows desktop does not support capture exclusion.");
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                const int Layered = 0x80000, Transparent = 0x20, ToolWindow = 0x80, NoActivate = 0x08000000;
                CreateParams style = base.CreateParams;
                style.ExStyle |= Layered | Transparent | ToolWindow | NoActivate;
                return style;
            }
        }

        internal void ShowOnTop()
        {
            Show();
            if (!Native.SetWindowPos(Handle, new IntPtr(-1), bounds.X, bounds.Y, bounds.Width, bounds.Height, 0x0050))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not place the privacy cover.");
            Update();
        }

        internal bool ReassertTopmost()
        {
            return Visible && Native.SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0013);
        }
    }

    internal static class Native
    {
        internal delegate IntPtr KeyboardHook(int code, IntPtr message, IntPtr data);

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

        internal static bool DesktopSupportsCurtain()
        {
            bool composing;
            int notificationState;
            if (DwmIsCompositionEnabled(out composing) != 0 || !composing ||
                SHQueryUserNotificationState(out notificationState) != 0 ||
                notificationState == 1 || notificationState == 3)
                return false;
            IntPtr desktop = OpenInputDesktop(0, false, 1);
            if (desktop == IntPtr.Zero)
                return false;
            try
            {
                var name = new StringBuilder(64);
                uint required;
                int receivesInput;
                return GetUserObjectInformation(desktop, 2, name, 128, out required) &&
                    String.Equals(name.ToString(), "Default", StringComparison.OrdinalIgnoreCase) &&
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
        [DllImport("user32.dll", SetLastError = true)] internal static extern bool SetLayeredWindowAttributes(IntPtr window, uint key, byte alpha, uint flags);
        [DllImport("user32.dll", SetLastError = true)] internal static extern bool SetWindowDisplayAffinity(IntPtr window, uint affinity);
        [DllImport("user32.dll", SetLastError = true)] internal static extern bool GetWindowDisplayAffinity(IntPtr window, out uint affinity);
        [DllImport("user32.dll", SetLastError = true)] internal static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll", SetLastError = true)] internal static extern IntPtr SetWindowsHookEx(int hook, KeyboardHook callback, IntPtr module, uint thread);
        [DllImport("user32.dll")] internal static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
        [DllImport("user32.dll")] internal static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] internal static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll")] private static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
        [DllImport("user32.dll")] private static extern bool CloseDesktop(IntPtr desktop);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetUserObjectInformation(IntPtr obj, int index, StringBuilder data, uint bytes, out uint needed);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetUserObjectInformation(IntPtr obj, int index, out int data, uint bytes, out uint needed);
        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr dc);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr source);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr source, int width, int height);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr target, int x, int y, int width, int height, IntPtr source, int sx, int sy, uint rop);
        [DllImport("gdi32.dll")] private static extern uint GetPixel(IntPtr dc, int x, int y);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    }
}
