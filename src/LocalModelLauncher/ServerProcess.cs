using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;

namespace LocalModelLauncher;

/// <summary>Locates llama-server.exe in the launcher directory or on PATH.</summary>
public static class ServerLocator
{
    public static string? FindLlamaServer()
    {
        var candidates = new List<string>();
        try
        {
            var processPath = Environment.ProcessPath;
            var baseDir = !string.IsNullOrWhiteSpace(processPath)
                ? Path.GetDirectoryName(processPath)
                : AppContext.BaseDirectory;
            if (!string.IsNullOrWhiteSpace(baseDir))
            {
                candidates.Add(Path.Combine(baseDir, "llama-server.exe"));
                candidates.Add(Path.Combine(baseDir, "bin", "llama-server.exe"));
                candidates.Add(Path.Combine(baseDir, "llama.cpp", "llama-server.exe"));
                candidates.Add(Path.Combine(baseDir, "llama.cpp", "build", "bin", "llama-server.exe"));
            }
        }
        catch
        {
            // Ignore and continue with PATH.
        }

        foreach (var candidate in candidates)
        {
            try
            {
                if (File.Exists(candidate))
                    return Path.GetFullPath(candidate);
            }
            catch
            {
                // Try the next location.
            }
        }

        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var segment in path.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var dir = segment.Trim().Trim('"');
            if (dir.Length == 0) continue;
            try
            {
                var candidate = Path.Combine(dir, "llama-server.exe");
                if (File.Exists(candidate))
                    return Path.GetFullPath(candidate);
            }
            catch
            {
                // Ignore malformed PATH entries.
            }
        }
        return null;
    }
}

/// <summary>Starts, watches and stops detached llama-server processes.</summary>
public static class ServerProcess
{
    public const int DefaultStartupTimeoutSeconds = 300;

    public static RunningServerRecord Start(ModelProfile profile, LaunchPlan plan)
    {
        var logDir = Path.GetDirectoryName(plan.LogPath);
        if (!string.IsNullOrWhiteSpace(logDir))
            Directory.CreateDirectory(logDir);

        var header = new StringBuilder();
        header.AppendLine("LocalModelLauncher · llama-server 启动日志");
        header.AppendLine("开始时间：" + DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture));
        header.AppendLine("模型名称：" + (profile.Name ?? "").Trim());
        header.AppendLine("工作目录：" + plan.WorkingDirectory);
        header.AppendLine("启动命令：" + plan.DisplayCommand);
        header.AppendLine(new string('=', 72));
        File.WriteAllText(plan.LogPath, header.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        var started = NativeProcess.Create(
            plan.ServerPath,
            plan.NativeCommandLine,
            plan.WorkingDirectory,
            plan.LogPath);

        return new RunningServerRecord
        {
            ModelId = profile.Id,
            ModelName = string.IsNullOrWhiteSpace(profile.Remark) ? (profile.Name ?? "").Trim() : profile.Remark.Trim(),
            ProcessId = started.ProcessId,
            StartTimeUtc = started.StartTimeUtc,
            Host = plan.Host,
            Port = plan.Port,
            ServerPath = plan.ServerPath,
            LogPath = plan.LogPath,
        };
    }

    /// <summary>Checks that the process exists and is the same process we started (not a reused PID).</summary>
    public static bool IsRecordAlive(RunningServerRecord record)
    {
        try
        {
            using var process = Process.GetProcessById(record.ProcessId);
            if (process.HasExited)
                return false;
            var actualStart = process.StartTime.ToUniversalTime();
            var expectedStart = AsUtc(record.StartTimeUtc);
            return Math.Abs((actualStart - expectedStart).TotalSeconds) < 5.0;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>Stops a process started by this launcher. Returns true when it is no longer running.</summary>
    public static bool TryStop(RunningServerRecord record, out string? error)
    {
        error = null;
        Process? process = null;
        try
        {
            process = Process.GetProcessById(record.ProcessId);
            if (process.HasExited)
                return true;

            var actualStart = process.StartTime.ToUniversalTime();
            var expectedStart = AsUtc(record.StartTimeUtc);
            if (Math.Abs((actualStart - expectedStart).TotalSeconds) >= 5.0)
            {
                error = "PID 已被其他进程占用，未执行停止操作。";
                return false;
            }

            process.Kill(entireProcessTree: true);
            if (!process.WaitForExit(5000))
            {
                error = "等待模型进程退出超时。";
                return false;
            }
            return true;
        }
        catch (ArgumentException)
        {
            return true;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
        catch (Win32Exception ex)
        {
            try
            {
                if (process is not null && process.HasExited)
                    return true;
            }
            catch
            {
                // Use the original error below.
            }
            error = "无法停止模型进程：" + ex.Message;
            return false;
        }
        catch (NotSupportedException ex)
        {
            error = "无法停止模型进程：" + ex.Message;
            return false;
        }
        finally
        {
            process?.Dispose();
        }
    }

    public static bool IsTcpPortListening(int port)
    {
        try
        {
            return IPGlobalProperties.GetIPGlobalProperties()
                .GetActiveTcpListeners()
                .Any(endpoint => endpoint.Port == port);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Polls llama-server until /health reports success. Loading servers normally answer 503;
    /// older builds without /health fall back to the root web page.
    /// </summary>
    public static async Task WaitUntilReadyAsync(
        LaunchPlan plan,
        RunningServerRecord record,
        HttpClient httpClient,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        string? lastStatus = null;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsRecordAlive(record))
                throw new ModelStartupException("模型进程已退出，服务没有成功启动。");

            try
            {
                using var response = await httpClient
                    .GetAsync(plan.HealthUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                    .ConfigureAwait(false);

                if (response.IsSuccessStatusCode)
                    return;

                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    using var root = await httpClient
                        .GetAsync(plan.BrowserUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                        .ConfigureAwait(false);
                    if ((int)root.StatusCode < 500)
                        return;
                }

                lastStatus = "HTTP " + ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                lastStatus = "请求超时";
            }
            catch (HttpRequestException ex)
            {
                lastStatus = "连接失败";
                _ = ex;
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (!IsRecordAlive(record))
                throw new ModelStartupException("模型进程已退出，服务没有成功启动。");

            if (stopwatch.Elapsed >= timeout)
            {
                var detail = string.IsNullOrWhiteSpace(lastStatus) ? "" : $"（最后一次检查：{lastStatus}）";
                throw new ModelStartupException($"等待服务就绪超时（{timeout.TotalSeconds:0} 秒）{detail}。");
            }

            await Task.Delay(500, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Reads the tail of a log file, tolerating that llama-server still has it open for writing.</summary>
    public static string ReadLogTail(string? path, int maxLines = 18, int maxChars = 3500)
    {
        if (string.IsNullOrWhiteSpace(path))
            return "";
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var content = reader.ReadToEnd();
            var lines = content.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            var selected = new List<string>();
            for (var i = lines.Length - 1; i >= 0 && selected.Count < maxLines; i--)
            {
                var line = lines[i].TrimEnd();
                if (line.Length == 0) continue;
                selected.Add(line);
            }
            selected.Reverse();
            var text = string.Join(Environment.NewLine, selected);
            if (text.Length > maxChars)
                text = "…" + text[^maxChars..];
            return text;
        }
        catch
        {
            return "";
        }
    }

    public static DateTime AsUtc(DateTime value)
    {
        return value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
        };
    }
}

/// <summary>
/// Starts a console program with stdout/stderr redirected to a log file and without opening
/// a console window. Using Win32 CreateProcess directly keeps the log file handles alive in the
/// child after the launcher window has closed.
/// </summary>
internal static class NativeProcess
{
    private const uint FILE_APPEND_DATA = 0x0004;
    private const uint GENERIC_READ = 0x80000000;
    private const uint FILE_SHARE_READ = 0x00000001;
    private const uint FILE_SHARE_WRITE = 0x00000002;
    private const uint FILE_SHARE_DELETE = 0x00000004;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_ATTRIBUTE_NORMAL = 0x80;
    private const uint CREATE_NO_WINDOW = 0x08000000;
    private const uint CREATE_UNICODE_ENVIRONMENT = 0x00000400;
    private const uint STARTF_USESTDHANDLES = 0x00000100;
    private static readonly IntPtr InvalidHandleValue = new(-1);

    internal readonly record struct StartedProcess(int ProcessId, DateTime StartTimeUtc);

    public static StartedProcess Create(string executablePath, string commandLine, string workingDirectory, string logPath)
    {
        var sa = new SECURITY_ATTRIBUTES
        {
            nLength = Marshal.SizeOf<SECURITY_ATTRIBUTES>(),
            lpSecurityDescriptor = IntPtr.Zero,
            bInheritHandle = true,
        };

        var logHandle = CreateFileW(
            logPath,
            FILE_APPEND_DATA,
            FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
            ref sa,
            OPEN_EXISTING,
            FILE_ATTRIBUTE_NORMAL,
            IntPtr.Zero);
        if (logHandle == InvalidHandleValue)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "无法打开模型日志文件：" + logPath);

        var nulHandle = CreateFileW(
            "NUL",
            GENERIC_READ,
            FILE_SHARE_READ | FILE_SHARE_WRITE,
            ref sa,
            OPEN_EXISTING,
            FILE_ATTRIBUTE_NORMAL,
            IntPtr.Zero);
        if (nulHandle == InvalidHandleValue)
        {
            var error = Marshal.GetLastWin32Error();
            CloseHandle(logHandle);
            throw new Win32Exception(error, "无法打开 NUL 设备。");
        }

        try
        {
            var startupInfo = new STARTUPINFO
            {
                cb = Marshal.SizeOf<STARTUPINFO>(),
                dwFlags = (int)STARTF_USESTDHANDLES,
                hStdInput = nulHandle,
                hStdOutput = logHandle,
                hStdError = logHandle,
            };
            var mutableCommandLine = new StringBuilder(commandLine, commandLine.Length + 1);
            var created = CreateProcessW(
                executablePath,
                mutableCommandLine,
                IntPtr.Zero,
                IntPtr.Zero,
                true,
                CREATE_NO_WINDOW | CREATE_UNICODE_ENVIRONMENT,
                IntPtr.Zero,
                workingDirectory,
                ref startupInfo,
                out var processInfo);
            if (!created)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "无法创建 llama-server 进程。");

            try
            {
                var startTimeUtc = DateTime.UtcNow;
                if (GetProcessTimes(processInfo.hProcess, out var creation, out _, out _, out _))
                    startTimeUtc = DateTime.FromFileTimeUtc(((long)creation.dwHighDateTime << 32) | creation.dwLowDateTime);
                return new StartedProcess(processInfo.dwProcessId, startTimeUtc);
            }
            finally
            {
                if (processInfo.hThread != IntPtr.Zero) CloseHandle(processInfo.hThread);
                if (processInfo.hProcess != IntPtr.Zero) CloseHandle(processInfo.hProcess);
            }
        }
        finally
        {
            CloseHandle(logHandle);
            CloseHandle(nulHandle);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SECURITY_ATTRIBUTES
    {
        public int nLength;
        public IntPtr lpSecurityDescriptor;
        [MarshalAs(UnmanagedType.Bool)]
        public bool bInheritHandle;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public uint dwLowDateTime;
        public uint dwHighDateTime;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFO
    {
        public int cb;
        public string? lpReserved;
        public string? lpDesktop;
        public string? lpTitle;
        public int dwX;
        public int dwY;
        public int dwXSize;
        public int dwYSize;
        public int dwXCountChars;
        public int dwYCountChars;
        public int dwFillAttribute;
        public int dwFlags;
        public short wShowWindow;
        public short cbReserved2;
        public IntPtr lpReserved2;
        public IntPtr hStdInput;
        public IntPtr hStdOutput;
        public IntPtr hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION
    {
        public IntPtr hProcess;
        public IntPtr hThread;
        public int dwProcessId;
        public int dwThreadId;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern IntPtr CreateFileW(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        ref SECURITY_ATTRIBUTES lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcessW(
        string? lpApplicationName,
        StringBuilder lpCommandLine,
        IntPtr lpProcessAttributes,
        IntPtr lpThreadAttributes,
        [MarshalAs(UnmanagedType.Bool)] bool bInheritHandles,
        uint dwCreationFlags,
        IntPtr lpEnvironment,
        string? lpCurrentDirectory,
        ref STARTUPINFO lpStartupInfo,
        out PROCESS_INFORMATION lpProcessInformation);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetProcessTimes(
        IntPtr hProcess,
        out FILETIME lpCreationTime,
        out FILETIME lpExitTime,
        out FILETIME lpKernelTime,
        out FILETIME lpUserTime);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);
}
