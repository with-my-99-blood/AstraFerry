using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace RemoteInputService
{
    internal static class Program
    {
        internal const string ServiceNameConst = "RemoteInputHostService";
        internal const string PipeNameConst = "RemoteInputHostService";
        private const string EnrollmentVariable = "REMOTE_INPUT_ENROLLMENT_KEY";
        private const string GameVariable = "REMOTE_INPUT_GAME";
        private const int GracefulStopTimeoutMs = 7000;
        private const int TerminateWaitTimeoutMs = 2000;
        private const int MaxBase64PayloadLength = 8192;
        private const int MaxEnrollmentLength = 1024;
        private const int MaxArgumentCount = 64;

        private static readonly string ServiceDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "RemoteInput", "Service");


        private static readonly string LogFile = Path.Combine(ServiceDir, "service.log");
        private static readonly object LogLock = new object();

        private static int Main(string[] args)
        {
            if ((args.Length > 0 && String.Equals(args[0], "--service", StringComparison.OrdinalIgnoreCase)) ||
                !Environment.UserInteractive)
            {
                ServiceBase.Run(new RemoteInputHostService());
                return 0;
            }
            Console.Error.WriteLine("RemoteInputHostService is a Windows Service. Install it via remote-input-setup.exe service.");
            return 2;
        }

        internal static void Log(string message)
        {
            try
            {
                lock (LogLock)
                {
                    if (!Directory.Exists(ServiceDir))
                        return;
                    string line = DateTime.Now.ToString("s", CultureInfo.InvariantCulture) + " " + message + Environment.NewLine;
                    File.AppendAllText(LogFile, line, new UTF8Encoding(false));
                }
            }
            catch
            {
                // Logging must never interrupt service execution.
            }
        }

        internal static bool TryLoadTrustedHostDirectory(out string hostDir, out string hostExe, out string error)
        {
            hostDir = null;
            hostExe = null;
            error = null;

            string runtime = Path.Combine(ServiceDir, "Runtime");
            try
            {
                RequirePlainPath(Directory.GetParent(ServiceDir).FullName);
                RequirePlainPath(ServiceDir);
                VerifyPayload(runtime);
                hostDir = runtime;
                hostExe = Path.Combine(runtime, "remote-input-host.exe");
                return true;
            }
            catch (Exception ex)
            {
                error = "Protected components rejected: " + ex.Message;
                return false;
            }
        }

        private static void RequirePlainPath(string path)
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Linked runtime path.");
        }

        internal static void VerifyPayload(string directory)
        {
            RequirePlainPath(directory);
            string manifest = Path.Combine(directory, "service.sha256");
            RequirePlainPath(manifest);
            string[] hashes = File.ReadAllLines(manifest);
            string[] names = { "remote-input-service.exe", "remote-input-host.exe",
                "remote-input-bridge.exe", "remote-input-privacy.exe", "remote-input-capture.exe", "ffmpeg.exe" };
            if (hashes.Length != names.Length || Directory.GetFileSystemEntries(directory).Length != names.Length + 1)
                throw new InvalidDataException("Unexpected component set.");
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                for (int i = 0; i < names.Length; ++i)
                {
                    string path = Path.Combine(directory, names[i]);
                    RequirePlainPath(path);
                    using (var stream = File.OpenRead(path))
                    {
                        string actual = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
                        if (!String.Equals(actual, hashes[i], StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("Modified component: " + names[i]);
                    }
                }
            }
        }

        internal static bool TryDecodeAndValidateArgs(string base64Payload, out List<string> validatedArgs, out string error)
        {
            validatedArgs = null;
            error = null;

            if (base64Payload == null || base64Payload.Length > MaxBase64PayloadLength)
            {
                error = "START payload is missing or exceeds size limit.";
                return false;
            }

            string decoded;
            try
            {
                byte[] bytes = base64Payload.Length == 0 ? new byte[0] : Convert.FromBase64String(base64Payload);
                decoded = new UTF8Encoding(false, true).GetString(bytes);
            }
            catch (FormatException)
            {
                error = "START payload is not valid base64.";
                return false;
            }
            catch (DecoderFallbackException)
            {
                error = "START payload is not valid UTF-8.";
                return false;
            }

            var rawTokens = new List<string>();
            if (decoded.Length > 0)
            {
                string[] lines = decoded.Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    string token = lines[i];
                    if (token.EndsWith("\r", StringComparison.Ordinal))
                        token = token.Substring(0, token.Length - 1);
                    if (token.Length == 0)
                        continue;
                    if (token.IndexOf('\0') >= 0)
                    {
                        error = "Argument contains NUL character.";
                        return false;
                    }
                    rawTokens.Add(token);
                    if (rawTokens.Count > MaxArgumentCount)
                    {
                        error = "Too many arguments.";
                        return false;
                    }
                }
            }

            return TryValidateArgumentList(rawTokens, out validatedArgs, out error);
        }

        private static readonly HashSet<string> AllowedBoolFlags = new HashSet<string>(StringComparer.Ordinal)
        {
            "--stop-on-stdin",
            "--mobile",
            "--mesh-login",
            "--dry-run",
            "--test-pattern",
            "--no-video",
            "--audio",
            "--allow-speaker-mute",
            "--privacy",
            "--virtual-screen",
            "--system-desktop",
        };

        private static readonly HashSet<string> AllowedValueFlags = new HashSet<string>(StringComparer.Ordinal)
        {
            "--listen",
            "--advertise",
            "--profile",
            "--encoder",
            "--fps",
            "--width",
            "--bitrate",
            "--relay",
            "--devices-dir",
        };

        private static readonly HashSet<string> AllowedProfiles = new HashSet<string>(StringComparer.Ordinal)
        {
            "balanced", "quality", "ultra", "data-saver", "compatible", "custom",
        };

        private static readonly HashSet<string> AllowedEncoders = new HashSet<string>(StringComparer.Ordinal)
        {
            "auto", "software", "vp8",
        };

        internal static bool TryValidateArgumentList(List<string> rawTokens, out List<string> validatedArgs, out string error)
        {
            validatedArgs = new List<string>();
            error = null;

            var seenBool = new HashSet<string>(StringComparer.Ordinal);
            var seenValue = new HashSet<string>(StringComparer.Ordinal);
            string relayValue = null;

            for (int i = 0; i < rawTokens.Count; i++)
            {
                string flag = rawTokens[i];
                if (AllowedBoolFlags.Contains(flag))
                {
                    if (seenBool.Add(flag))
                        validatedArgs.Add(flag);
                    continue;
                }

                if (!AllowedValueFlags.Contains(flag))
                {
                    error = "Disallowed argument: " + flag;
                    return false;
                }

                if (!seenValue.Add(flag))
                {
                    error = "Duplicate argument: " + flag;
                    return false;
                }

                if (i + 1 >= rawTokens.Count)
                {
                    error = "Missing value for argument: " + flag;
                    return false;
                }

                string val = rawTokens[++i];
                if (val.Length == 0 || val.StartsWith("-", StringComparison.Ordinal) || HasControlChars(val))
                {
                    error = "Invalid value for argument: " + flag;
                    return false;
                }

                if (flag == "--listen")
                {
                    if (!IsValidListenAddress(val))
                    {
                        error = "Invalid --listen address.";
                        return false;
                    }
                }
                else if (flag == "--advertise")
                {
                    if (!IsValidIpAddress(val))
                    {
                        error = "Invalid --advertise IP address.";
                        return false;
                    }
                }
                else if (flag == "--profile")
                {
                    if (!AllowedProfiles.Contains(val))
                    {
                        error = "Invalid --profile value.";
                        return false;
                    }
                }
                else if (flag == "--encoder")
                {
                    if (!AllowedEncoders.Contains(val))
                    {
                        error = "Invalid --encoder value.";
                        return false;
                    }
                }
                else if (flag == "--fps")
                {
                    int n;
                    if (!Int32.TryParse(val, NumberStyles.None, CultureInfo.InvariantCulture, out n) || n < 1 || n > 240)
                    {
                        error = "Invalid --fps value.";
                        return false;
                    }
                }
                else if (flag == "--width")
                {
                    int n;
                    if (!Int32.TryParse(val, NumberStyles.None, CultureInfo.InvariantCulture, out n) || n < 320 || n > 7680)
                    {
                        error = "Invalid --width value.";
                        return false;
                    }
                }
                else if (flag == "--bitrate")
                {
                    int n;
                    if (!Int32.TryParse(val, NumberStyles.None, CultureInfo.InvariantCulture, out n) || n < 100 || n > 100000)
                    {
                        error = "Invalid --bitrate value.";
                        return false;
                    }
                }
                else if (flag == "--relay")
                {
                    relayValue = val;
                }
                else if (flag == "--devices-dir")
                {
                    string canonicalDir;
                    if (!TryValidateDevicesDir(val, out canonicalDir))
                    {
                        error = "Invalid --devices-dir path; must be an absolute path ending with \\RemoteInput\\devices without traversal.";
                        return false;
                    }
                    val = canonicalDir;
                }

                validatedArgs.Add(flag);
                validatedArgs.Add(val);
            }

            if (relayValue != null)
            {
                if (!IsValidRelayOrigin(relayValue, seenBool.Contains("--dry-run")))
                {
                    error = "Invalid --relay URL.";
                    return false;
                }
                if (seenBool.Contains("--virtual-screen"))
                {
                    error = "--virtual-screen cannot be combined with --relay.";
                    return false;
                }
            }
            if (seenBool.Contains("--no-video") && seenBool.Contains("--test-pattern"))
            {
                error = "--no-video cannot be combined with --test-pattern.";
                return false;
            }

            if (!seenBool.Contains("--stop-on-stdin"))
                validatedArgs.Add("--stop-on-stdin");
            if (!seenBool.Contains("--system-desktop"))
                validatedArgs.Add("--system-desktop");

            return true;
        }

        private static bool HasControlChars(string value)
        {
            for (int i = 0; i < value.Length; i++)
            {
                if (Char.IsControl(value[i]))
                    return true;
            }
            return false;
        }

        private static bool IsValidIpAddress(string value)
        {
            if (value.IndexOfAny(new[] { ' ', '\t', '"', '\\', '/', '%' }) >= 0)
                return false;
            IPAddress ip;
            return IPAddress.TryParse(value, out ip);
        }

        private static bool IsValidListenAddress(string value)
        {
            if (value.IndexOfAny(new[] { ' ', '\t', '"', '\\', '/', '%' }) >= 0)
                return false;
            string hostPart;
            string portPart;
            if (value.StartsWith("[", StringComparison.Ordinal))
            {
                int close = value.IndexOf("]:", StringComparison.Ordinal);
                if (close <= 1)
                    return false;
                hostPart = value.Substring(1, close - 1);
                portPart = value.Substring(close + 2);
            }
            else
            {
                int colon = value.LastIndexOf(':');
                if (colon <= 0 || value.IndexOf(':') != colon)
                    return false;
                hostPart = value.Substring(0, colon);
                portPart = value.Substring(colon + 1);
            }

            IPAddress ip;
            int port;
            if (!IPAddress.TryParse(hostPart, out ip))
                return false;
            if (!Int32.TryParse(portPart, NumberStyles.None, CultureInfo.InvariantCulture, out port) ||
                port < 1 || port > 65535)
                return false;
            return true;
        }

        private static bool IsValidRelayOrigin(string value, bool allowLoopbackHttp)
        {
            if (value.IndexOfAny(new[] { '"', '\\', ' ', '\r', '\n', '\t' }) >= 0)
                return false;
            Uri uri;
            if (!Uri.TryCreate(value, UriKind.Absolute, out uri) ||
                String.IsNullOrEmpty(uri.Host) || uri.UserInfo.Length != 0 ||
                uri.AbsolutePath != "/" || uri.Query.Length != 0 || uri.Fragment.Length != 0)
                return false;

            IPAddress ip;
            bool isIp = IPAddress.TryParse(uri.DnsSafeHost, out ip);
            bool loopback = isIp
                ? IPAddress.IsLoopback(ip)
                : String.Equals(uri.DnsSafeHost, "localhost", StringComparison.OrdinalIgnoreCase);
            if (uri.Scheme != Uri.UriSchemeHttps &&
                !(uri.Scheme == Uri.UriSchemeHttp && allowLoopbackHttp && loopback))
                return false;

            string origin = uri.GetLeftPart(UriPartial.Authority);
            return String.Equals(origin, value, StringComparison.Ordinal) &&
                Regex.IsMatch(origin, @"\Ahttps?://[A-Za-z0-9.\[\]:-]+\z");
        }

        private static bool TryValidateDevicesDir(string value, out string canonicalDir)
        {
            canonicalDir = null;
            if (String.IsNullOrEmpty(value) || value.Length > 260)
                return false;
            if (value.IndexOfAny(new[] { '"', '/', '?', '*', '<', '>', '|', '\0', '\r', '\n' }) >= 0)
                return false;
            if (value.IndexOf("..", StringComparison.Ordinal) >= 0)
                return false;
            if (!Regex.IsMatch(value, @"\A[A-Za-z]:\\"))
                return false;

            string trimmed = value.TrimEnd('\\');
            string full;
            try
            {
                full = Path.GetFullPath(trimmed).TrimEnd('\\');
            }
            catch (Exception)
            {
                return false;
            }

            if (!String.Equals(full, trimmed, StringComparison.OrdinalIgnoreCase))
                return false;

            const string requiredSuffix = @"\RemoteInput\devices";
            if (full.Length <= requiredSuffix.Length + 2 ||
                !full.EndsWith(requiredSuffix, StringComparison.OrdinalIgnoreCase))
                return false;

            canonicalDir = full;
            return true;
        }

        internal static bool TryDecodeEnrollment(string base64Payload, out string enrollmentKey, out string error)
        {
            enrollmentKey = null;
            error = null;
            if (String.IsNullOrEmpty(base64Payload) || base64Payload.Length > 2048)
            {
                error = "Invalid ENV_ENROLLMENT payload.";
                return false;
            }
            try
            {
                byte[] bytes = Convert.FromBase64String(base64Payload);
                string decoded = new UTF8Encoding(false, true).GetString(bytes);
                if (decoded.Length == 0 || decoded.Length > MaxEnrollmentLength ||
                    decoded.IndexOfAny(new[] { '\0', '\r', '\n' }) >= 0)
                {
                    error = "Invalid enrollment key format.";
                    return false;
                }
                enrollmentKey = decoded;
                return true;
            }
            catch (FormatException)
            {
                error = "ENV_ENROLLMENT payload is not valid base64.";
                return false;
            }
            catch (DecoderFallbackException)
            {
                error = "ENV_ENROLLMENT payload is not valid UTF-8.";
                return false;
            }
        }

        internal static string QuoteArgument(string arg)
        {
            if (String.IsNullOrEmpty(arg))
                return "\"\"";
            bool needsQuotes = false;
            for (int i = 0; i < arg.Length; i++)
            {
                char c = arg[i];
                if (c == ' ' || c == '\t' || c == '"')
                {
                    needsQuotes = true;
                    break;
                }
            }
            if (!needsQuotes)
                return arg;

            var sb = new StringBuilder();
            sb.Append('"');
            int backslashes = 0;
            for (int i = 0; i < arg.Length; i++)
            {
                char c = arg[i];
                if (c == '\\')
                {
                    backslashes++;
                }
                else if (c == '"')
                {
                    sb.Append('\\', backslashes * 2 + 1);
                    sb.Append('"');
                    backslashes = 0;
                }
                else
                {
                    if (backslashes > 0)
                    {
                        sb.Append('\\', backslashes);
                        backslashes = 0;
                    }
                    sb.Append(c);
                }
            }
            if (backslashes > 0)
                sb.Append('\\', backslashes * 2);
            sb.Append('"');
            return sb.ToString();
        }

        internal static IntPtr BuildUnicodeEnvironmentBlock(string enrollmentKey, out int byteLength)
        {
            var env = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
            {
                string key = entry.Key as string;
                string val = entry.Value as string;
                if (String.IsNullOrEmpty(key) || val == null)
                    continue;
                if (String.Equals(key, GameVariable, StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(key, EnrollmentVariable, StringComparison.OrdinalIgnoreCase))
                    continue;
                env[key] = val;
            }
            if (!String.IsNullOrEmpty(enrollmentKey))
                env[EnrollmentVariable] = enrollmentKey;

            var sb = new StringBuilder();
            foreach (KeyValuePair<string, string> pair in env)
            {
                sb.Append(pair.Key).Append('=').Append(pair.Value).Append('\0');
            }
            sb.Append('\0');

            byte[] bytes = Encoding.Unicode.GetBytes(sb.ToString());
            byteLength = bytes.Length;
            IntPtr ptr = Marshal.AllocHGlobal(bytes.Length);
            Marshal.Copy(bytes, 0, ptr, bytes.Length);
            Array.Clear(bytes, 0, bytes.Length);
            return ptr;
        }

        internal static void FreeAndZero(IntPtr ptr, int byteLength)
        {
            if (ptr == IntPtr.Zero)
                return;
            if (byteLength > 0)
            {
                byte[] zeros = new byte[byteLength];
                Marshal.Copy(zeros, 0, ptr, byteLength);
            }
            Marshal.FreeHGlobal(ptr);
        }

        internal static PipeSecurity CreatePipeSecurity()
        {
            var security = new PipeSecurity();
            security.SetAccessRuleProtection(true, false);
            security.AddAccessRule(new PipeAccessRule(
                new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                PipeAccessRights.FullControl,
                AccessControlType.Allow));
            security.AddAccessRule(new PipeAccessRule(
                new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                PipeAccessRights.FullControl,
                AccessControlType.Allow));
            return security;
        }

        private sealed class RemoteInputHostService : ServiceBase
        {
            private readonly ManualResetEventSlim _stopEvent = new ManualResetEventSlim(false);
            private readonly object _activeHostLock = new object();
            private ActiveHostProcess _activeHost;
            private Thread _serverThread;

            public RemoteInputHostService()
            {
                ServiceName = ServiceNameConst;
                CanStop = true;
                CanShutdown = true;
            }

            protected override void OnStart(string[] args)
            {
                Log("SERVICE_START identity=" + WindowsIdentity.GetCurrent().Name +
                    " session=" + Process.GetCurrentProcess().SessionId);
                _stopEvent.Reset();
                _serverThread = new Thread(ServerLoop) { IsBackground = true, Name = "PipeServerLoop" };
                _serverThread.Start();
            }

            protected override void OnStop()
            {
                StopServiceCore("OnStop");
            }

            protected override void OnShutdown()
            {
                StopServiceCore("OnShutdown");
            }

            private void StopServiceCore(string reason)
            {
                Log("SERVICE_STOP_BEGIN reason=" + reason);
                try { RequestAdditionalTime(15000); } catch { }
                _stopEvent.Set();

                ActiveHostProcess current;
                lock (_activeHostLock)
                    current = _activeHost;
                if (current != null)
                    current.RequestGracefulStop();

                if (_serverThread != null && !_serverThread.Join(11000))
                {
                    Log("SERVICE_STOP server thread still active after 11s");
                }
                Log("SERVICE_STOP_DONE");
            }

            private void ServerLoop()
            {
                PipeSecurity security = CreatePipeSecurity();
                while (!_stopEvent.IsSet)
                {
                    NamedPipeServerStream pipe = null;
                    try
                    {
                        pipe = new NamedPipeServerStream(
                            PipeNameConst,
                            PipeDirection.InOut,
                            1,
                            PipeTransmissionMode.Byte,
                            PipeOptions.Asynchronous,
                            65536,
                            65536,
                            security);

                        IAsyncResult waitResult = pipe.BeginWaitForConnection(null, null);
                        int signaled = WaitHandle.WaitAny(new[] { waitResult.AsyncWaitHandle, _stopEvent.WaitHandle });
                        if (signaled != 0 || _stopEvent.IsSet)
                        {
                            try { pipe.Dispose(); } catch { }
                            break;
                        }

                        pipe.EndWaitForConnection(waitResult);
                        HandleClient(pipe);
                    }
                    catch (ObjectDisposedException)
                    {
                        if (_stopEvent.IsSet)
                            break;
                    }
                    catch (IOException ex)
                    {
                        Log("PIPE_IO_ERROR " + ex.Message);
                        if (_stopEvent.IsSet)
                            break;
                        Thread.Sleep(200);
                    }
                    catch (Exception ex)
                    {
                        Log("PIPE_SERVER_ERROR " + ex.GetType().Name + ": " + ex.Message);
                        if (_stopEvent.IsSet)
                            break;
                        Thread.Sleep(500);
                    }
                    finally
                    {
                        if (pipe != null)
                        {
                            try { pipe.Dispose(); } catch { }
                        }
                    }
                }
            }

            private void HandleClient(NamedPipeServerStream pipe)
            {
                var utf8 = new UTF8Encoding(false);
                var writeLock = new object();
                Action<string> sendLine = delegate(string text)
                {
                    lock (writeLock)
                    {
                        if (!pipe.IsConnected)
                            return;
                        try
                        {
                            byte[] data = utf8.GetBytes(text + "\n");
                            pipe.WriteAsync(data, 0, data.Length).GetAwaiter().GetResult();
                            pipe.FlushAsync().GetAwaiter().GetResult();
                        }
                        catch
                        {
                            // Client may have disconnected.
                        }
                    }
                };

                using (var reader = new StreamReader(pipe, utf8, false, 4096, true))
                {
                    string enrollmentKey = null;
                    List<string> validatedArgs = null;

                    while (!_stopEvent.IsSet)
                    {
                        string line = ReadLineWithStop(reader, _stopEvent);
                        if (line == null)
                            return;

                        if (line.StartsWith("ENV_ENROLLMENT ", StringComparison.Ordinal))
                        {
                            string err;
                            if (!TryDecodeEnrollment(line.Substring("ENV_ENROLLMENT ".Length).Trim(), out enrollmentKey, out err))
                            {
                                Log("REJECT_ENROLLMENT " + err);
                                sendLine("ERR " + err);
                                sendLine("EXIT 1");
                                return;
                            }
                            continue;
                        }

                        if (line.Equals("STOP", StringComparison.Ordinal))
                        {
                            sendLine("EXIT 0");
                            return;
                        }

                        if (line.StartsWith("START ", StringComparison.Ordinal) || line.Equals("START", StringComparison.Ordinal))
                        {
                            string payload = line.Length > 6 ? line.Substring(6).Trim() : "";
                            string err;
                            if (!TryDecodeAndValidateArgs(payload, out validatedArgs, out err))
                            {
                                Log("REJECT_START " + err);
                                sendLine("ERR " + err);
                                sendLine("EXIT 1");
                                return;
                            }
                            break;
                        }

                        Log("REJECT_COMMAND unknown command");
                        sendLine("ERR Unknown command.");
                        sendLine("EXIT 1");
                        return;
                    }

                    if (_stopEvent.IsSet || validatedArgs == null)
                        return;

                    string hostDir;
                    string hostExe;
                    string dirErr;
                    if (!TryLoadTrustedHostDirectory(out hostDir, out hostExe, out dirErr))
                    {
                        Log("TRUSTED_DIR_ERROR " + dirErr);
                        sendLine("ERR " + dirErr);
                        sendLine("EXIT 1");
                        return;
                    }

                    ActiveHostProcess hostProc = null;
                    string launchErr;
                    try
                    {
                        hostProc = ActiveHostProcess.Launch(hostDir, hostExe, validatedArgs, enrollmentKey, sendLine, out launchErr);
                    }
                    finally
                    {
                        enrollmentKey = null;
                    }

                    if (hostProc == null)
                    {
                        Log("LAUNCH_FAILED " + launchErr);
                        sendLine("ERR " + launchErr);
                        sendLine("EXIT 1");
                        return;
                    }

                    lock (_activeHostLock)
                        _activeHost = hostProc;

                    try
                    {
                        Log("HOST_STARTED pid=" + hostProc.ProcessId);

                        var commandDone = new ManualResetEventSlim(false);
                        var commandThread = new Thread(delegate()
                        {
                            try
                            {
                                while (!hostProc.HasExited && !_stopEvent.IsSet)
                                {
                                    string cmd = ReadLineWithStop(reader, _stopEvent);
                                    if (cmd == null || cmd.Equals("STOP", StringComparison.Ordinal))
                                    {
                                        Log(cmd == null ? "CLIENT_DISCONNECTED stopping host" : "CLIENT_STOP_REQUESTED");
                                        hostProc.RequestGracefulStop();
                                        break;
                                    }
                                }
                            }
                            catch
                            {
                                hostProc.RequestGracefulStop();
                            }
                            finally
                            {
                                commandDone.Set();
                            }
                        })
                        { IsBackground = true, Name = "PipeCommandReader" };
                        commandThread.Start();

                        int exitCode = hostProc.WaitForExitWithStop(_stopEvent);
                        Log("HOST_EXITED pid=" + hostProc.ProcessId + " code=" + exitCode);
                        sendLine("EXIT " + exitCode.ToString(CultureInfo.InvariantCulture));
                        commandDone.Wait(500);
                    }
                    finally
                    {
                        lock (_activeHostLock)
                        {
                            if (_activeHost == hostProc)
                                _activeHost = null;
                        }
                        hostProc.Dispose();
                    }
                }
            }

            private static string ReadLineWithStop(StreamReader reader, ManualResetEventSlim stopEvent)
            {
                try
                {
                    Task<string> task = reader.ReadLineAsync();
                    while (!task.IsCompleted)
                    {
                        if (stopEvent.IsSet)
                            return null;
                        if (task.Wait(150))
                            break;
                    }
                    return task.Result;
                }
                catch
                {
                    return null;
                }
            }
        }

        private sealed class ActiveHostProcess : IDisposable
        {
            private readonly ManualResetEventSlim _stopRequested = new ManualResetEventSlim(false);
            private readonly Thread _stdoutThread;
            private readonly Thread _stderrThread;
            private IntPtr _hProcess;
            private IntPtr _hStdinWrite;
            private IntPtr _hJob;
            private int _exited;

            internal uint ProcessId { get; private set; }
            internal bool HasExited { get { return Volatile.Read(ref _exited) != 0; } }

            private ActiveHostProcess(
                uint pid,
                IntPtr hProcess,
                IntPtr hStdinWrite,
                IntPtr hJob,
                SafeFileHandle stdoutRead,
                SafeFileHandle stderrRead,
                Action<string> sendLine)
            {
                ProcessId = pid;
                _hProcess = hProcess;
                _hStdinWrite = hStdinWrite;
                _hJob = hJob;

                _stdoutThread = new Thread(delegate() { PumpStream(stdoutRead, "OUT ", sendLine); })
                { IsBackground = true, Name = "HostStdoutPump" };
                _stderrThread = new Thread(delegate() { PumpStream(stderrRead, "ERR ", sendLine); })
                { IsBackground = true, Name = "HostStderrPump" };
                _stdoutThread.Start();
                _stderrThread.Start();
            }

            internal static ActiveHostProcess Launch(
                string hostDir,
                string hostExe,
                List<string> args,
                string enrollmentKey,
                Action<string> sendLine,
                out string error)
            {
                error = null;
                uint sessionId = Native.WTSGetActiveConsoleSessionId();
                if (sessionId == 0xFFFFFFFF)
                {
                    error = "No active console session available.";
                    return null;
                }

                IntPtr selfToken = IntPtr.Zero;
                IntPtr dupToken = IntPtr.Zero;
                IntPtr stdinRead = IntPtr.Zero;
                IntPtr stdinWrite = IntPtr.Zero;
                IntPtr stdoutRead = IntPtr.Zero;
                IntPtr stdoutWrite = IntPtr.Zero;
                IntPtr stderrRead = IntPtr.Zero;
                IntPtr stderrWrite = IntPtr.Zero;
                IntPtr hJob = IntPtr.Zero;
                IntPtr envPtr = IntPtr.Zero;
                int envLen = 0;

                try
                {
                    if (!Native.OpenProcessToken(Native.GetCurrentProcess(), Native.TOKEN_ALL_ACCESS, out selfToken))
                    {
                        error = "OpenProcessToken failed (win32=" + Marshal.GetLastWin32Error() + ").";
                        return null;
                    }

                    if (!Native.DuplicateTokenEx(
                        selfToken,
                        Native.MAXIMUM_ALLOWED,
                        IntPtr.Zero,
                        Native.SecurityImpersonation,
                        Native.TokenPrimary,
                        out dupToken))
                    {
                        error = "DuplicateTokenEx failed (win32=" + Marshal.GetLastWin32Error() + ").";
                        return null;
                    }

                    if (!Native.SetTokenInformation(dupToken, Native.TokenSessionId, ref sessionId, sizeof(uint)))
                    {
                        error = "SetTokenInformation(TokenSessionId) failed (win32=" + Marshal.GetLastWin32Error() + ").";
                        return null;
                    }

                    uint uiAccess = 1;
                    if (!Native.SetTokenInformation(dupToken, Native.TokenUIAccess, ref uiAccess, sizeof(uint)))
                    {
                        error = "SetTokenInformation(TokenUIAccess) failed (win32=" + Marshal.GetLastWin32Error() + ").";
                        return null;
                    }

                    var sa = new Native.SECURITY_ATTRIBUTES
                    {
                        nLength = Marshal.SizeOf(typeof(Native.SECURITY_ATTRIBUTES)),
                        lpSecurityDescriptor = IntPtr.Zero,
                        bInheritHandle = true,
                    };

                    if (!Native.CreatePipe(out stdinRead, out stdinWrite, ref sa, 0) ||
                        !Native.CreatePipe(out stdoutRead, out stdoutWrite, ref sa, 0) ||
                        !Native.CreatePipe(out stderrRead, out stderrWrite, ref sa, 0))
                    {
                        error = "CreatePipe failed (win32=" + Marshal.GetLastWin32Error() + ").";
                        return null;
                    }

                    if (!Native.SetHandleInformation(stdinWrite, Native.HANDLE_FLAG_INHERIT, 0) ||
                        !Native.SetHandleInformation(stdoutRead, Native.HANDLE_FLAG_INHERIT, 0) ||
                        !Native.SetHandleInformation(stderrRead, Native.HANDLE_FLAG_INHERIT, 0))
                    {
                        error = "SetHandleInformation failed (win32=" + Marshal.GetLastWin32Error() + ").";
                        return null;
                    }

                    var cmdLine = new StringBuilder();
                    cmdLine.Append(QuoteArgument(hostExe));
                    for (int i = 0; i < args.Count; i++)
                    {
                        cmdLine.Append(' ').Append(QuoteArgument(args[i]));
                    }

                    envPtr = BuildUnicodeEnvironmentBlock(enrollmentKey, out envLen);

                    var si = new Native.STARTUPINFO();
                    si.cb = Marshal.SizeOf(typeof(Native.STARTUPINFO));
                    si.lpDesktop = "WinSta0\\Default";
                    si.dwFlags = Native.STARTF_USESTDHANDLES | Native.STARTF_USESHOWWINDOW;
                    si.wShowWindow = Native.SW_HIDE;
                    si.hStdInput = stdinRead;
                    si.hStdOutput = stdoutWrite;
                    si.hStdError = stderrWrite;

                    hJob = CreateKillOnCloseJob();
                    if (hJob == IntPtr.Zero)
                    {
                        error = "Process cleanup unavailable. Host start refused.";
                        return null;
                    }
                    Native.PROCESS_INFORMATION pi;
                    if (!Native.CreateProcessAsUserW(
                        dupToken,
                        hostExe,
                        cmdLine,
                        IntPtr.Zero,
                        IntPtr.Zero,
                        true,
                        Native.CREATE_NO_WINDOW | Native.CREATE_UNICODE_ENVIRONMENT | Native.CREATE_SUSPENDED,
                        envPtr,
                        hostDir,
                        ref si,
                        out pi))
                    {
                        error = "CreateProcessAsUserW failed (win32=" + Marshal.GetLastWin32Error() + ").";
                        return null;
                    }

                    bool startedSafely = false;
                    try
                    {
                        if (!Native.AssignProcessToJobObject(hJob, pi.hProcess))
                        {
                            error = "Process cleanup binding failed. Host start refused.";
                            return null;
                        }
                        if (Native.ResumeThread(pi.hThread) == uint.MaxValue)
                        {
                            error = "Host start cancelled.";
                            return null;
                        }
                        startedSafely = true;
                    }
                    finally
                    {
                        Native.CloseHandle(pi.hThread);
                        if (!startedSafely)
                        {
                            Native.TerminateProcess(pi.hProcess, 1);
                            Native.WaitForSingleObject(pi.hProcess, TerminateWaitTimeoutMs);
                            Native.CloseHandle(pi.hProcess);
                        }
                    }
                    Native.CloseHandle(stdinRead);
                    stdinRead = IntPtr.Zero;
                    Native.CloseHandle(stdoutWrite);
                    stdoutWrite = IntPtr.Zero;
                    Native.CloseHandle(stderrWrite);
                    stderrWrite = IntPtr.Zero;

                    var safeStdout = new SafeFileHandle(stdoutRead, true);
                    stdoutRead = IntPtr.Zero;
                    var safeStderr = new SafeFileHandle(stderrRead, true);
                    stderrRead = IntPtr.Zero;

                    IntPtr ownedStdinWrite = stdinWrite;
                    stdinWrite = IntPtr.Zero;
                    IntPtr ownedJob = hJob;
                    hJob = IntPtr.Zero;

                    return new ActiveHostProcess(
                        pi.dwProcessId,
                        pi.hProcess,
                        ownedStdinWrite,
                        ownedJob,
                        safeStdout,
                        safeStderr,
                        sendLine);
                }
                finally
                {
                    FreeAndZero(envPtr, envLen);
                    if (stdinRead != IntPtr.Zero) Native.CloseHandle(stdinRead);
                    if (stdinWrite != IntPtr.Zero) Native.CloseHandle(stdinWrite);
                    if (stdoutRead != IntPtr.Zero) Native.CloseHandle(stdoutRead);
                    if (stdoutWrite != IntPtr.Zero) Native.CloseHandle(stdoutWrite);
                    if (stderrRead != IntPtr.Zero) Native.CloseHandle(stderrRead);
                    if (stderrWrite != IntPtr.Zero) Native.CloseHandle(stderrWrite);
                    if (hJob != IntPtr.Zero) Native.CloseHandle(hJob);
                    if (dupToken != IntPtr.Zero) Native.CloseHandle(dupToken);
                    if (selfToken != IntPtr.Zero) Native.CloseHandle(selfToken);
                }
            }

            private static IntPtr CreateKillOnCloseJob()
            {
                IntPtr job = Native.CreateJobObjectW(IntPtr.Zero, null);
                if (job == IntPtr.Zero)
                    return IntPtr.Zero;

                var info = new Native.JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
                info.BasicLimitInformation.LimitFlags = Native.JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
                int size = Marshal.SizeOf(typeof(Native.JOBOBJECT_EXTENDED_LIMIT_INFORMATION));
                IntPtr ptr = Marshal.AllocHGlobal(size);
                try
                {
                    Marshal.StructureToPtr(info, ptr, false);
                    if (!Native.SetInformationJobObject(job, Native.JobObjectExtendedLimitInformation, ptr, (uint)size))
                    {
                        Native.CloseHandle(job);
                        return IntPtr.Zero;
                    }
                    return job;
                }
                finally
                {
                    Marshal.FreeHGlobal(ptr);
                }
            }

            private static void PumpStream(SafeFileHandle handle, string prefix, Action<string> sendLine)
            {
                try
                {
                    using (var fs = new FileStream(handle, FileAccess.Read, 4096, false))
                    using (var sr = new StreamReader(fs, Encoding.UTF8))
                    {
                        string line;
                        while ((line = sr.ReadLine()) != null)
                            sendLine(prefix + line);
                    }
                }
                catch
                {
                    // Pipe closed on exit.
                }
            }

            internal void RequestGracefulStop()
            {
                _stopRequested.Set();
                CloseStdinPipe();
            }

            private void CloseStdinPipe()
            {
                IntPtr h = Interlocked.Exchange(ref _hStdinWrite, IntPtr.Zero);
                if (h != IntPtr.Zero)
                    Native.CloseHandle(h);
            }

            internal int WaitForExitWithStop(ManualResetEventSlim serviceStopEvent)
            {
                bool stopTriggered = false;
                Stopwatch stopWatch = null;

                while (true)
                {
                    IntPtr proc = _hProcess;
                    if (proc == IntPtr.Zero)
                        break;

                    uint wait = Native.WaitForSingleObject(proc, 100);
                    if (wait == Native.WAIT_OBJECT_0)
                        break;

                    if (!stopTriggered && (_stopRequested.IsSet || serviceStopEvent.IsSet))
                    {
                        stopTriggered = true;
                        CloseStdinPipe();
                        stopWatch = Stopwatch.StartNew();
                    }

                    if (stopTriggered && stopWatch != null && stopWatch.ElapsedMilliseconds >= GracefulStopTimeoutMs)
                    {
                        Log("HOST_STOP_TIMEOUT terminating pid=" + ProcessId);
                        Native.TerminateProcess(proc, 1);
                        Native.WaitForSingleObject(proc, TerminateWaitTimeoutMs);
                        break;
                    }
                }

                Interlocked.Exchange(ref _exited, 1);
                CloseStdinPipe();

                uint rawExit = 0;
                if (_hProcess != IntPtr.Zero)
                    Native.GetExitCodeProcess(_hProcess, out rawExit);

                // Give stdout/stderr pumps a brief window to flush final lines before terminating any lingering child tree.
                _stdoutThread.Join(500);
                _stderrThread.Join(500);

                IntPtr job = Interlocked.Exchange(ref _hJob, IntPtr.Zero);
                if (job != IntPtr.Zero)
                    Native.CloseHandle(job);

                _stdoutThread.Join(1000);
                _stderrThread.Join(1000);

                return unchecked((int)rawExit);
            }

            public void Dispose()
            {
                CloseStdinPipe();
                IntPtr job = Interlocked.Exchange(ref _hJob, IntPtr.Zero);
                if (job != IntPtr.Zero)
                    Native.CloseHandle(job);
                IntPtr proc = Interlocked.Exchange(ref _hProcess, IntPtr.Zero);
                if (proc != IntPtr.Zero)
                    Native.CloseHandle(proc);
                _stopRequested.Dispose();
            }
        }

        private static class Native
        {
            public const uint TOKEN_ALL_ACCESS = 0x000F01FF;
            public const uint MAXIMUM_ALLOWED = 0x02000000;
            public const int SecurityImpersonation = 2;
            public const int TokenPrimary = 1;
            public const int TokenSessionId = 12;
            public const int TokenUIAccess = 26;
            public const uint CREATE_NO_WINDOW = 0x08000000;
            public const uint CREATE_UNICODE_ENVIRONMENT = 0x00000400;
            public const uint WAIT_OBJECT_0 = 0x00000000;
            public const uint STARTF_USESHOWWINDOW = 0x00000001;
            public const uint STARTF_USESTDHANDLES = 0x00000100;
            public const short SW_HIDE = 0;
            public const uint HANDLE_FLAG_INHERIT = 0x00000001;
            // No child code may execute before kill-on-close containment is in force.
            public const uint CREATE_SUSPENDED = 4;
            [DllImport("kernel32.dll", SetLastError = true)]
            public static extern uint ResumeThread(IntPtr thread);

            public const int JobObjectExtendedLimitInformation = 9;
            public const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x00002000;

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
            public struct JOBOBJECT_BASIC_LIMIT_INFORMATION
            {
                public long PerProcessUserTimeLimit;
                public long PerJobUserTimeLimit;
                public uint LimitFlags;
                public UIntPtr MinimumWorkingSetSize;
                public UIntPtr MaximumWorkingSetSize;
                public uint ActiveProcessLimit;
                public UIntPtr Affinity;
                public uint PriorityClass;
                public uint SchedulingClass;
            }

            [StructLayout(LayoutKind.Sequential)]
            public struct IO_COUNTERS
            {
                public ulong ReadOperationCount;
                public ulong WriteOperationCount;
                public ulong OtherOperationCount;
                public ulong ReadTransferCount;
                public ulong WriteTransferCount;
                public ulong OtherTransferCount;
            }

            [StructLayout(LayoutKind.Sequential)]
            public struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
            {
                public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
                public IO_COUNTERS IoInfo;
                public UIntPtr ProcessMemoryLimit;
                public UIntPtr JobMemoryLimit;
                public UIntPtr PeakProcessMemoryUsed;
                public UIntPtr PeakJobMemoryUsed;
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
            public static extern IntPtr CreateJobObjectW(IntPtr lpJobAttributes, string lpName);

            [DllImport("kernel32.dll", SetLastError = true)]
            public static extern bool SetInformationJobObject(IntPtr hJob, int infoType, IntPtr lpJobObjectInfo, uint cbJobObjectInfoLength);

            [DllImport("kernel32.dll", SetLastError = true)]
            public static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);

            [DllImport("advapi32.dll", SetLastError = true)]
            public static extern bool OpenProcessToken(IntPtr ProcessHandle, uint DesiredAccess, out IntPtr TokenHandle);

            [DllImport("advapi32.dll", SetLastError = true)]
            public static extern bool DuplicateTokenEx(
                IntPtr hExistingToken, uint dwDesiredAccess, IntPtr lpTokenAttributes,
                int ImpersonationLevel, int TokenType, out IntPtr phNewToken);

            [DllImport("advapi32.dll", SetLastError = true)]
            public static extern bool SetTokenInformation(IntPtr TokenHandle, int TokenInformationClass, ref uint TokenInformation, int TokenInformationLength);

            [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
            public static extern bool CreateProcessAsUserW(
                IntPtr hToken, string lpApplicationName, StringBuilder lpCommandLine,
                IntPtr lpProcessAttributes, IntPtr lpThreadAttributes, bool bInheritHandles,
                uint dwCreationFlags, IntPtr lpEnvironment, string lpCurrentDirectory,
                ref STARTUPINFO lpStartupInfo, out PROCESS_INFORMATION lpProcessInformation);
        }
    }
}
