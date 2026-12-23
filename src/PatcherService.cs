using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace ShadowPlayFix;

public enum FixState
{
    Inactive,
    WaitingOrWarning,
    Active
}

public sealed class PatcherService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "ShadowPlayFix";
    private const string WatchdogProcessName = "Nvidia_Instant_Replay_Fix";

    public string AppDataDir { get; }
    public string BinDir { get; }
    public string PatcherExePath { get; }
    public string NeuterDllPath { get; }
    public string LogPath { get; }

    public PatcherService()
    {
        AppDataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Nvidia_SP_Patcher");
        BinDir = Path.Combine(AppDataDir, "bin");
        PatcherExePath = Path.Combine(BinDir, "Nvidia_Instant_Replay_Fix.exe");
        NeuterDllPath = Path.Combine(BinDir, "neuter_wda.dll");
        LogPath = Path.Combine(AppDataDir, "patcher.log");
    }

    public void EnsureBinariesExtracted()
    {
        Directory.CreateDirectory(BinDir);
        ExtractIfNeeded("ShadowPlayFix.Assets.Nvidia_Instant_Replay_Fix.exe", PatcherExePath);
        ExtractIfNeeded("ShadowPlayFix.Assets.neuter_wda.dll", NeuterDllPath);
    }

    private static void ExtractIfNeeded(string resourceName, string targetPath)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Missing embedded resource: {resourceName}");

        if (File.Exists(targetPath))
        {
            var existingLen = new FileInfo(targetPath).Length;
            if (existingLen == stream.Length)
                return;
        }

        try
        {
            using var fs = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.Read);
            stream.CopyTo(fs);
        }
        catch (IOException)
        {
            // Binary is currently in use by a running watchdog instance.
        }
    }

    public bool IsFixActive()
    {
        var procs = Process.GetProcessesByName(WatchdogProcessName);
        foreach (var p in procs)
            p.Dispose();
        return procs.Length > 0;
    }

    public bool IsNvidiaRunning()
    {
        var procs = Process.GetProcessesByName("nvcontainer");
        foreach (var p in procs)
            p.Dispose();
        return procs.Length > 0;
    }

    public FixState GetFixState()
    {
        if (!IsFixActive())
            return FixState.Inactive;

        var logTail = ReadRecentLog(35);
        if (string.IsNullOrWhiteSpace(logTail))
            return FixState.WaitingOrWarning;

        bool hasSuccess = logTail.Contains("hook placed and verified", StringComparison.OrdinalIgnoreCase)
                       || logTail.Contains("already patched", StringComparison.OrdinalIgnoreCase)
                       || logTail.Contains("auto-located", StringComparison.OrdinalIgnoreCase);

        if (hasSuccess)
            return FixState.Active;

        return FixState.WaitingOrWarning;
    }

    public void RunSilentWatchdog()
    {
        EnsureBinariesExtracted();
        if (IsFixActive())
            return;

        var (_, modified) = TrySuppressProtectedToast();
        if (modified)
            RestartNvidiaOverlay();

        RunOneShotAndLog(waitSeconds: 60);
        StartWatchdogProcess(waitSeconds: 60);
    }

    public async Task<(bool Success, string Message)> EnableFixAsync()
    {
        EnsureBinariesExtracted();

        if (IsFixActive())
            return (true, "Watchdog is already running.");

        var (canWrite, modified) = TrySuppressProtectedToast();
        if (!canWrite)
            RequestElevatedToastPatch();
        else if (modified)
            RestartNvidiaOverlay();

        await Task.Run(() => RunOneShotAndLog(waitSeconds: 10));

        var proc = StartWatchdogProcess(waitSeconds: 10);
        if (proc is null)
            return (false, "Failed to launch patcher process.");

        await Task.Delay(800);

        if (proc.HasExited)
        {
            var exitCode = proc.ExitCode;
            proc.Dispose();
            return (false, $"Patcher exited early (code {exitCode}).");
        }

        proc.Dispose();
        return (true, "Instant Replay protection bypass is active.");
    }

    private void RunOneShotAndLog(int waitSeconds)
    {
        try
        {
            Directory.CreateDirectory(AppDataDir);
            var psi = new ProcessStartInfo
            {
                FileName = PatcherExePath,
                Arguments = $"--wait {waitSeconds} --no-wait-for-keypress",
                WorkingDirectory = BinDir,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using var proc = Process.Start(psi);
            if (proc is null) return;

            string stdout = proc.StandardOutput.ReadToEnd();
            string stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit(15000);

            File.WriteAllText(LogPath, stdout + Environment.NewLine + stderr);
        }
        catch
        {
            // Ignore logging errors
        }
    }

    public void PatchOverlayToastElevated()
    {
        var (canWrite, modified) = TrySuppressProtectedToast();
        if (canWrite && modified)
            RestartNvidiaOverlay();
    }

    private static void RestartNvidiaOverlay()
    {
        foreach (var p in Process.GetProcessesByName("NVIDIA Overlay"))
        {
            try { p.Kill(); } catch { } finally { p.Dispose(); }
        }
    }

    private static void RequestElevatedToastPatch()
    {
        var selfExe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(selfExe) || !File.Exists(selfExe))
            return;

        try
        {
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = selfExe,
                Arguments = "--patch-toast",
                UseShellExecute = true,
                Verb = "runas"
            });
            proc?.WaitForExit(10000);
        }
        catch
        {
            // User declined UAC; continue with in-memory bypass.
        }
    }

    private static (bool CanWrite, bool Modified) TrySuppressProtectedToast()
    {
        string oscDir = @"C:\Program Files\NVIDIA Corporation\NVIDIA app\osc";
        if (!Directory.Exists(oscDir)) return (true, false);

        bool anyModified = false;
        try
        {
            foreach (string jsFile in Directory.GetFiles(oscDir, "main.*.js"))
            {
                string raw = File.ReadAllText(jsFile, System.Text.Encoding.UTF8);
                string updated = System.Text.RegularExpressions.Regex.Replace(
                    raw, @"this\.oscNotificationService\.show\([^)]*ProtectedContentWarning[^)]*\)", "void 0");

                if (updated != raw)
                {
                    string bak = jsFile + ".original";
                    if (!File.Exists(bak)) File.Copy(jsFile, bak);
                    File.WriteAllText(jsFile, updated, new System.Text.UTF8Encoding(false));
                    anyModified = true;
                }
            }
            return (true, anyModified);
        }
        catch (UnauthorizedAccessException)
        {
            return (false, false);
        }
        catch
        {
            return (true, false);
        }
    }

    private Process? StartWatchdogProcess(int waitSeconds)
    {
        var psi = new ProcessStartInfo
        {
            FileName = PatcherExePath,
            Arguments = $"--watchdog --wait {waitSeconds}",
            WorkingDirectory = BinDir,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        return Process.Start(psi);
    }

    private static void StopWatchdogProcesses()
    {
        foreach (var p in Process.GetProcessesByName(WatchdogProcessName))
        {
            try
            {
                p.Kill(entireProcessTree: true);
                p.WaitForExit(2000);
            }
            catch { }
            finally { p.Dispose(); }
        }
    }

    public async Task<(bool Success, string Message)> DisableFixAsync()
    {
        StopWatchdogProcesses();

        // Restart the user-session SPUser nvcontainer so in-memory hooks are cleared immediately
        await RestartUserNvContainerAsync();
        return (true, "Bypass disabled and NVIDIA Overlay refreshed.");
    }

    private static async Task RestartUserNvContainerAsync()
    {
        var targets = new List<(Process Proc, string? CmdLine)>();

        foreach (var p in Process.GetProcessesByName("nvcontainer"))
        {
            try
            {
                var cmdLine = TryGetCommandLine(p);
                if (cmdLine is not null && cmdLine.Contains("SPUser", StringComparison.OrdinalIgnoreCase))
                {
                    targets.Add((p, cmdLine));
                    continue;
                }
            }
            catch
            {
                // SYSTEM-owned nvcontainer processes throw access denied; skip them.
            }
            p.Dispose();
        }

        if (targets.Count == 0)
            return;

        foreach (var (proc, _) in targets)
        {
            try
            {
                proc.Kill();
                proc.WaitForExit(2000);
            }
            catch
            {
                // Ignore
            }
            finally
            {
                proc.Dispose();
            }
        }

        await Task.Delay(1500);

        // If NVIDIA App didn't auto-respawn SPUser, relaunch with original command line
        bool anySpUserAlive = false;
        foreach (var p in Process.GetProcessesByName("nvcontainer"))
        {
            try
            {
                var cmd = TryGetCommandLine(p);
                if (cmd is not null && cmd.Contains("SPUser", StringComparison.OrdinalIgnoreCase))
                    anySpUserAlive = true;
            }
            catch { }
            finally { p.Dispose(); }
        }

        if (!anySpUserAlive)
        {
            foreach (var (_, cmdLine) in targets)
            {
                if (string.IsNullOrWhiteSpace(cmdLine)) continue;
                var (exe, args) = SplitCommandLine(cmdLine);
                if (File.Exists(exe))
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = exe,
                        Arguments = args,
                        UseShellExecute = false,
                        CreateNoWindow = true
                    })?.Dispose();
                }
            }
        }
    }

    private static (string Exe, string Args) SplitCommandLine(string cmdLine)
    {
        cmdLine = cmdLine.Trim();
        if (cmdLine.StartsWith('"'))
        {
            int endQuote = cmdLine.IndexOf('"', 1);
            if (endQuote > 1)
                return (cmdLine[1..endQuote], cmdLine[(endQuote + 1)..].TrimStart());
        }

        int space = cmdLine.IndexOf(' ');
        return space > 0 ? (cmdLine[..space], cmdLine[(space + 1)..].TrimStart()) : (cmdLine, string.Empty);
    }

    private static string? TryGetCommandLine(Process process)
    {
        const int ProcessCommandLineInformation = 60;
        IntPtr handle = process.Handle;
        int size = 0;
        int status = NtQueryInformationProcess(handle, ProcessCommandLineInformation, IntPtr.Zero, 0, out size);
        if (size <= 0) return null;

        IntPtr buffer = Marshal.AllocHGlobal(size);
        try
        {
            status = NtQueryInformationProcess(handle, ProcessCommandLineInformation, buffer, size, out _);
            if (status != 0) return null;

            var unicodeString = Marshal.PtrToStructure<UNICODE_STRING>(buffer);
            return unicodeString.Buffer == IntPtr.Zero
                ? null
                : Marshal.PtrToStringUni(unicodeString.Buffer, unicodeString.Length / 2);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(
        IntPtr processHandle,
        int processInformationClass,
        IntPtr processInformation,
        int processInformationLength,
        out int returnLength);

    [StructLayout(LayoutKind.Sequential)]
    private struct UNICODE_STRING
    {
        public ushort Length;
        public ushort MaximumLength;
        public IntPtr Buffer;
    }

    public bool IsAutoStartEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
        var val = key?.GetValue(RunValueName) as string;
        return !string.IsNullOrWhiteSpace(val);
    }

    public (bool Success, string Message) EnableAutoStart()
    {
        EnsureBinariesExtracted();
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
            ?? Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);

        var selfExe = Environment.ProcessPath;
        var cmd = !string.IsNullOrWhiteSpace(selfExe) && File.Exists(selfExe)
            ? $"\"{selfExe}\" --silent"
            : $"\"{PatcherExePath}\" --watchdog --wait 60 --log \"{LogPath}\"";

        key.SetValue(RunValueName, cmd, RegistryValueKind.String);
        return (true, "Silent auto-start enabled.");
    }

    public (bool Success, string Message) DisableAutoStart()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
        if (key?.GetValue(RunValueName) is not null)
            key.DeleteValue(RunValueName, throwOnMissingValue: false);
        return (true, "Auto-start removed.");
    }

    public string ReadRecentLog(int maxLines = 40)
    {
        if (!File.Exists(LogPath))
            return string.Empty;

        try
        {
            using var fs = new FileStream(LogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var sr = new StreamReader(fs);
            var content = sr.ReadToEnd();
            var lines = content.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            if (lines.Length <= maxLines)
                return content.TrimEnd();

            return string.Join(Environment.NewLine, lines.Skip(lines.Length - maxLines)).TrimEnd();
        }
        catch
        {
            return string.Empty;
        }
    }
}
