using System;
using System.Collections.Generic;
using System.IO;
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

        private static void CheckPeerConfirmation()
        {
            string file = Path.Combine(Path.GetTempPath(), "AstraFerry-peers-" + Guid.NewGuid().ToString("N") + ".cfg");
            Func<string[], bool> unexpected = delegate { throw new Exception("Unexpected public peer prompt"); };
            const string custom = "tcp://my-own.example:11010";
            const string third = "tcp://et-cn-02.kivotos.online:11010";
            try
            {
                List<string> defaults;
                if (!ParseEasyTierPeers(DefaultEasyTierPeer, out defaults) || defaults.Count != 2)
                    throw new Exception("Expected both bundled defaults");
                if (!ConfirmMeshPeers(new[] { custom, "tcp://10.0.0.1:11010", "tcp://[::1]:11010",
                        "tcp://easytier.weiai.org.cn.example:11010" }, file, unexpected) || File.Exists(file))
                    throw new Exception("Custom peers changed consent");
                if (ConfirmMeshPeers(defaults, file, ids => false) || File.Exists(file))
                    throw new Exception("Cancel must not persist or start");
                int prompts = 0;
                if (!ConfirmMeshPeers(defaults, file, ids => {
                    prompts++;
                    return ids.Length == 2 && ids[0] == defaults[0] && ids[1] == defaults[1];
                }) || prompts != 1 || !File.Exists(file)) throw new Exception("Initial confirmation");
                if (!ConfirmMeshPeers(new[] { "TCP://EASYTIER.WEIAI.ORG.CN.:11010/", custom,
                        defaults[0], defaults[0] }, file, unexpected) ||
                    !ConfirmMeshPeers(new[] { defaults[1] }, file, unexpected)) throw new Exception("Reordered peers");
                var mix = new[] { defaults[0], third, custom, third + "?token=SENSITIVE" };
                if (ConfirmMeshPeers(mix, file, ids => false)) throw new Exception("New peer cancelled");
                if (!ConfirmMeshPeers(mix, file, ids => ids.Length == 1 && ids[0] == third))
                    throw new Exception("Only the new public peer should be displayed");
                if (ConfirmMeshPeers(new[] { "udp://et-cn-02.kivotos.online:11010" }, file, ids => false) ||
                    ConfirmMeshPeers(new[] { "tcp://et-cn-02.kivotos.online:11011" }, file, ids => false))
                    throw new Exception("Protocol and port require new confirmation");
                var saved = File.ReadAllLines(file);
                if (saved.Length != 3 || saved[0] != defaults[0] || saved[1] != defaults[1] || saved[2] != third)
                    throw new Exception("Unexpected stored fields");
                if (!ConfirmMeshPeers(mix, file, unexpected)) throw new Exception("Returning user");
                int retries = 0;
                string blocked = Path.Combine(file, "unwritable.cfg");
                for (int attempt = 0; attempt < 2; attempt++)
                    if (!ConfirmMeshPeers(defaults, blocked, ids => { retries++; return true; }))
                        throw new Exception("Write failure blocked confirmed launch");
                if (retries != 2) throw new Exception("Write failure should prompt again");
                foreach (bool english in new[] { false, true })
                using (var dialog = MeshNotice(defaults.ToArray(), english))
                {
                    var start = (System.Windows.Forms.Button)dialog.AcceptButton;
                    var cancel = (System.Windows.Forms.Button)dialog.CancelButton;
                    if (start.Text != (english ? "Continue" : "继续启动") ||
                        start.DialogResult != System.Windows.Forms.DialogResult.OK ||
                        cancel.DialogResult != System.Windows.Forms.DialogResult.Cancel)
                        throw new Exception("Invalid consent buttons");
                }
            }
            finally { File.Delete(file); }
            Console.WriteLine("PASS public peer confirmation, cancellation, persistence, private peers and both languages");
        }

        [STAThread]
        public static void Main()
        {
            CheckPeerConfirmation();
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
