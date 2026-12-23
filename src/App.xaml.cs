using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;

namespace ShadowPlayFix;

public partial class App : Application
{
    private Mutex? _singleInstanceMutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args.Any(a => a.Equals("--patch-toast", StringComparison.OrdinalIgnoreCase)))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var service = new PatcherService();
            service.PatchOverlayToastElevated();
            Shutdown(0);
            return;
        }

        if (e.Args.Any(a => a.Equals("--silent", StringComparison.OrdinalIgnoreCase)))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var service = new PatcherService();
            service.RunSilentWatchdog();
            Shutdown(0);
            return;
        }

        _singleInstanceMutex = new Mutex(true, @"Local\ShadowPlayFix_SingleInstance", out bool isNewInstance);
        if (!isNewInstance)
        {
            FocusExistingWindow();
            Shutdown(0);
            return;
        }

        var mainWindow = new MainWindow();
        MainWindow = mainWindow;
        mainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }

    private static void FocusExistingWindow()
    {
        IntPtr hWnd = FindWindow(null, "ShadowPlay Fix");
        if (hWnd != IntPtr.Zero)
        {
            ShowWindow(hWnd, SW_RESTORE);
            SetForegroundWindow(hWnd);
        }
    }

    private const int SW_RESTORE = 9;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? lpClassName, string lpWindowName);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
}
