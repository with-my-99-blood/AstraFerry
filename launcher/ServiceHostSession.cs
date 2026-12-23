using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Text;

namespace RemoteInput
{
    internal struct ServiceExitResult
    {
        internal int ExitCode;
        internal string StartupError;
    }

    internal sealed class ServiceHostSession : IDisposable
    {
        private readonly object _pipeLock = new object();
        private readonly object _writeLock = new object();
        private NamedPipeClientStream _pipe;
        private int _stopRequested;
        private int _disposed;

        internal ServiceExitResult Run(List<string> args, string enrollmentKey, Action<string, bool> onLine)
        {
            string serviceError;
            if (!EnsureServiceRunning(out serviceError))
                return new ServiceExitResult { ExitCode = 1, StartupError = serviceError };

            if (System.Threading.Volatile.Read(ref _stopRequested) != 0)
                return new ServiceExitResult { ExitCode = 0 };

            NamedPipeClientStream pipe = null;
            string connectError;
            if (!ConnectPipeWithRetry(out pipe, out connectError))
                return new ServiceExitResult { ExitCode = 1, StartupError = connectError };

            lock (_pipeLock)
            {
                if (System.Threading.Volatile.Read(ref _disposed) != 0 || System.Threading.Volatile.Read(ref _stopRequested) != 0)
                {
                    try { pipe.Dispose(); } catch { }
                    return new ServiceExitResult { ExitCode = 0 };
                }
                _pipe = pipe;
            }

            var utf8 = new UTF8Encoding(false);
            try
            {
                if (!String.IsNullOrEmpty(enrollmentKey))
                {
                    string envLine = "ENV_ENROLLMENT " + Convert.ToBase64String(utf8.GetBytes(enrollmentKey));
                    SendRawLine(pipe, utf8, envLine);
                }
                string argsPayload = Convert.ToBase64String(utf8.GetBytes(String.Join("\n", args.ToArray())));
                SendRawLine(pipe, utf8, "START " + argsPayload);
            }
            catch (Exception ex)
            {
                return new ServiceExitResult { ExitCode = 1, StartupError = "向系统服务发送启动指令失败：" + ex.Message };
            }

            int exitCode = -1;
            bool receivedExit = false;
            try
            {
                using (var reader = new StreamReader(pipe, utf8, false, 4096, true))
                {
                    while (true)
                    {
                        string line = reader.ReadLineAsync().GetAwaiter().GetResult();
                        if (line == null)
                            break;
                        if (line.StartsWith("OUT ", StringComparison.Ordinal))
                        {
                            onLine(line.Substring(4), false);
                        }
                        else if (line.StartsWith("ERR ", StringComparison.Ordinal))
                        {
                            onLine(line.Substring(4), true);
                        }
                        else if (line.StartsWith("EXIT ", StringComparison.Ordinal))
                        {
                            int parsed;
                            if (Int32.TryParse(line.Substring(5).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                                exitCode = parsed;
                            else
                                exitCode = 1;
                            receivedExit = true;
                            break;
                        }
                    }
                }
            }
            catch (Exception)
            {
                if (System.Threading.Volatile.Read(ref _stopRequested) != 0)
                    return new ServiceExitResult { ExitCode = 0 };
                return new ServiceExitResult { ExitCode = -1 };
            }

            if (!receivedExit && System.Threading.Volatile.Read(ref _stopRequested) != 0)
                exitCode = 0;

            return new ServiceExitResult { ExitCode = exitCode };
        }

        private bool EnsureServiceRunning(out string error)
        {
            error = null;
            try
            {
                using (var sc = new System.ServiceProcess.ServiceController(Launcher.SystemServiceName))
                {
                    var status = sc.Status;
                    if (status == System.ServiceProcess.ServiceControllerStatus.StopPending)
                    {
                        sc.WaitForStatus(System.ServiceProcess.ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(8));
                        status = sc.Status;
                    }
                    if (status == System.ServiceProcess.ServiceControllerStatus.Stopped)
                    {
                        sc.Start();
                        sc.WaitForStatus(System.ServiceProcess.ServiceControllerStatus.Running, TimeSpan.FromSeconds(10));
                    }
                    else if (status == System.ServiceProcess.ServiceControllerStatus.StartPending)
                    {
                        sc.WaitForStatus(System.ServiceProcess.ServiceControllerStatus.Running, TimeSpan.FromSeconds(10));
                    }
                    sc.Refresh();
                    if (sc.Status != System.ServiceProcess.ServiceControllerStatus.Running)
                    {
                        error = "系统服务 RemoteInputHostService 未能进入运行状态（当前：" + sc.Status + "）。";
                        return false;
                    }
                    return true;
                }
            }
            catch (InvalidOperationException)
            {
                error = "未找到系统服务 RemoteInputHostService，请在「显示与登录」中重新安装锁屏输 PIN 服务。";
                return false;
            }
            catch (System.ServiceProcess.TimeoutException)
            {
                error = "启动系统服务 RemoteInputHostService 超时，请检查系统事件日志或重新安装服务。";
                return false;
            }
            catch (Exception ex)
            {
                error = "无法启动系统服务：" + ex.Message;
                return false;
            }
        }

        private bool ConnectPipeWithRetry(out NamedPipeClientStream pipe, out string error)
        {
            pipe = null;
            error = null;
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 4000 && System.Threading.Volatile.Read(ref _stopRequested) == 0)
            {
                var candidate = new NamedPipeClientStream(".", Launcher.SystemServicePipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
                try
                {
                    candidate.Connect(1000);
                    pipe = candidate;
                    return true;
                }
                catch (UnauthorizedAccessException)
                {
                    candidate.Dispose();
                    error = "无权连接系统服务管道，请以管理员身份运行启动器。";
                    return false;
                }
                catch (TimeoutException)
                {
                    candidate.Dispose();
                    System.Threading.Thread.Sleep(200);
                }
                catch (IOException)
                {
                    candidate.Dispose();
                    System.Threading.Thread.Sleep(200);
                }
                catch (Exception ex)
                {
                    candidate.Dispose();
                    error = "连接系统服务失败：" + ex.Message;
                    return false;
                }
            }
            if (System.Threading.Volatile.Read(ref _stopRequested) != 0)
                return false;
            error = "连接系统服务超时（可能已有另一个主机实例正在运行）。";
            return false;
        }

        private void SendRawLine(NamedPipeClientStream pipe, Encoding utf8, string line)
        {
            lock (_writeLock)
            {
                byte[] bytes = utf8.GetBytes(line + "\n");
                pipe.WriteAsync(bytes, 0, bytes.Length).GetAwaiter().GetResult();
                pipe.FlushAsync().GetAwaiter().GetResult();
            }
        }

        internal void RequestStop()
        {
            System.Threading.Interlocked.Exchange(ref _stopRequested, 1);
            NamedPipeClientStream pipe;
            lock (_pipeLock)
                pipe = _pipe;
            if (pipe == null)
                return;
            try
            {
                if (pipe.IsConnected)
                    SendRawLine(pipe, new UTF8Encoding(false), "STOP");
            }
            catch
            {
                // Pipe may already be closed.
            }
        }

        internal void ForceClose()
        {
            System.Threading.Interlocked.Exchange(ref _stopRequested, 1);
            NamedPipeClientStream pipe;
            lock (_pipeLock)
            {
                pipe = _pipe;
                _pipe = null;
            }
            if (pipe != null)
            {
                try { pipe.Dispose(); } catch { }
            }
        }

        public void Dispose()
        {
            if (System.Threading.Interlocked.Exchange(ref _disposed, 1) != 0)
                return;
            ForceClose();
        }
    }
}
