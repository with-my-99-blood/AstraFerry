using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Principal;
using System.Text;

[assembly: System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]

class Setup {
    static readonly string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "RemoteInput", "Setup");

    static void Log(string line) {
        File.AppendAllText(Path.Combine(root, "install.log"), DateTime.Now.ToString("s") + " " + line + Environment.NewLine, Encoding.UTF8);
    }

    static void Extract(string name) {
        using (var source = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
        using (var file = File.Create(Path.Combine(root, name))) {
            source.CopyTo(file);
        }
    }

    static string QuotePowerShellArg(string value) {
        string trimmed = value.TrimEnd('\\');
        if (trimmed.Length == 2 && trimmed[1] == ':') {
            trimmed += @"\\";
        }
        return "\"" + trimmed.Replace("\"", "\\\"") + "\"";
    }

    static int Run(string name, string extraArgs) {
        Log("Begin " + name);
        Extract(name);
        string arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"" + Path.Combine(root, name) + "\"";
        if (!string.IsNullOrEmpty(extraArgs)) {
            arguments += " " + extraArgs;
        }
        var config = new ProcessStartInfo(
            Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
            arguments) {
            WorkingDirectory = root,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        using (var p = Process.Start(config)) {
            var error = p.StandardError.ReadToEndAsync();
            var output = p.StandardOutput.ReadToEndAsync();
            p.WaitForExit();
            Log(output.Result + error.Result);
            Log(name + " exit " + p.ExitCode);
            return p.ExitCode;
        }
    }

    static int Run(string name) {
        return Run(name, null);
    }

    static bool IsValidAction(string[] args) {
        if (args.Length == 1) {
            return args[0] == "display" || args[0] == "login" || args[0] == "both" ||
                args[0] == "refresh" || args[0] == "undo-login" ||
                args[0] == "service" || args[0] == "undo-service";
        }
        return args.Length == 2 && args[0] == "service";
    }

    static int Main(string[] args) {
        if (!IsValidAction(args)) return 2;
        if (!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator)) return 5;
        // Reject redirected paths before writing even the first log entry.
        try {
            foreach (string dir in new[] { Path.GetDirectoryName(root), root }) {
                Directory.CreateDirectory(dir);
                if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) return 5;
            }
            foreach (string entry in Directory.GetFileSystemEntries(root)) {
                if ((File.GetAttributes(entry) & FileAttributes.ReparsePoint) != 0) return 5;
            }
        } catch (IOException) { return 5; }
          catch (UnauthorizedAccessException) { return 5; }
        try {
            Log("Start " + args[0]);
            if (args[0] == "refresh") return Run("Refresh-MeshLogin.ps1");
            if (args[0] == "undo-login") return Run("Disable-MeshLogin.ps1");
            if (args[0] == "undo-service") {
                Extract("ServicePayload.ps1");
                return Run("Uninstall-SystemService.ps1");
            }
            if (args[0] == "service") {
                string rawHostDir = args.Length == 2 ? args[1] : AppDomain.CurrentDomain.BaseDirectory;
                if (string.IsNullOrWhiteSpace(rawHostDir) || rawHostDir.IndexOfAny(new[] { '"', '\r', '\n', '\0' }) >= 0) {
                    Log("Invalid host directory argument.");
                    return 2;
                }
                string fullHostDir = Path.GetFullPath(rawHostDir).TrimEnd('\\');
                Extract("ServicePayload.ps1");
                Extract("service.sha256");
                return Run("Install-SystemService.ps1", "-HostDirectory " + QuotePowerShellArg(fullHostDir));
            }
            int video = 0, login = 0;
            if (args[0] != "login") {
                Extract("vdd-x64-26.12.3.zip");
                video = Run("Install-Display.ps1");
            }
            if (args[0] != "display") login = Run("Enable-MeshLogin.ps1");
            return login != 0 ? login : video;
        } catch (Exception ex) {
            Log(ex.ToString());
            return 1;
        }
    }
}
