using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace RemoteInput
{
    internal sealed partial class Launcher
    {
        private void Expect(string code)
        {
            string report = ConnectionReport();
            if (!report.Contains(code) || report.Contains("SENSITIVE") || report.Contains("192.168.84.87"))
                throw new Exception("Report failed for " + code);
        }

        [STAThread]
        public static void Main()
        {
            using (var app = new Launcher(new string[0]))
            using (var fake = new Process())
            {
                app.systemDesktopMode.Checked = false;
                app.demo.Checked = false;
                app.lanMode.Checked = true;
                app.addresses.SelectedIndex = app.addresses.Items.Count - 1;
                app.Expect("N03");
                app.Expect("P00");
                app.port.Value = 65535;
                app.Expect("N08");
                var listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                try {
                    app.port.Value = ((IPEndPoint)listener.LocalEndpoint).Port;
                    app.Expect("N05");
                } finally { listener.Stop(); }
                app.meshMode.Checked = true;
                app.addresses.SelectedIndex = -1;
                app.meshSecret.Text = "SENSITIVE";
                app.Expect("N02");
                app.remoteMode.Checked = true;
                app.relay.Text = "http://192.168.84.87";
                app.enrollment.Text = "SENSITIVE";
                app.Expect("N01");
                app.host = fake;
                app.pairCode.Text = "SENSITIVE";
                app.mobilePin = "SENSITIVE";
                app.pageUrl.Text = "https://192.168.84.87";
                app.Expect("P01");
                app.controlStage = Stage.Paused;
                app.Expect("P03");
                app.controlStage = Stage.Connected;
                app.Expect("P04");
                app.host = null;
            }
            Console.WriteLine("PASS LAN, VPN, relay, occupied port, pairing, input and redaction");
        }
    }
}
