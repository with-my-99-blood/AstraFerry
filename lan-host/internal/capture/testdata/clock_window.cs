// Synthetic content for the opt-in GDI content-age test. It draws only its own
// clock and moving pattern; no desktop pixels or input are read.
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

sealed class ClockWindow : Form {
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    readonly Timer timer = new Timer();
    readonly DateTime epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    readonly DateTime started = DateTime.UtcNow;
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams {
        get { var p = base.CreateParams; p.ExStyle |= 0x08000080; return p; }
    }
    ClockWindow() {
        Text = "Remote Input synthetic latency measurement";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Location = new Point(20, 20);
        ClientSize = new Size(1280, 720);
        DoubleBuffered = true;
        TopMost = true;
        timer.Interval = 15;
        timer.Tick += delegate {
            if ((DateTime.UtcNow - started).TotalSeconds > 60) Close();
            else { Invalidate(); Update(); }
        };
        Shown += delegate { Console.WriteLine(Handle.ToInt64()); Console.Out.Flush(); timer.Start(); };
    }
    protected override void OnPaint(PaintEventArgs e) {
        long milliseconds = (long)(DateTime.UtcNow - epoch).TotalMilliseconds;
        int phase = (int)(milliseconds / 16) % 256;
        for (int y = 32; y < Height; y += 32)
            for (int x = 0; x < Width; x += 32)
                using (var brush = new SolidBrush(Color.FromArgb((x + phase) % 256, (y + phase) % 256, (x + y) % 256)))
                    e.Graphics.FillRectangle(brush, x, y, 32, 32);
        // Forty 32px bars: 1010 sync, uint32 Unix milliseconds LSB first,
        // then XOR parity for each group of eight data bits. Broad binary
        // blocks survive lossy VP8, and parity rejects partial/dirty reads.
        uint stamp = (uint)milliseconds;
        for (int index = 0; index < 40; index++) {
            int bit;
            if (index < 4) bit = index % 2 == 0 ? 1 : 0;
            else if (index < 36) bit = (int)((stamp >> (index - 4)) & 1);
            else {
                uint group = (stamp >> (8 * (index - 36))) & 255;
                bit = 0;
                for (int shift = 0; shift < 8; shift++) bit ^= (int)((group >> shift) & 1);
            }
            int level = bit != 0 ? 235 : 16;
            using (var brush = new SolidBrush(Color.FromArgb(level, level, level)))
                e.Graphics.FillRectangle(brush, index * 32, 0, 32, 32);
        }
    }
    [STAThread] static void Main() {
        SetProcessDPIAware();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new ClockWindow());
    }
}
