using System.Diagnostics;
using System.IO;
using System.Windows;
using ValiantAccountManager.Services;

namespace ValiantAccountManager;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // The license window is the first window; don't quit when it closes.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        var lic = LicenseService.Check();
        if (!lic.Ok)
        {
            var win = new LicenseWindow(lic.Message);
            if (win.ShowDialog() != true)
            {
                Shutdown();
                return;
            }
        }

        // Leftover temporary browser profiles from earlier logins.
        try { if (Directory.Exists(LoginWindow.RootDir)) Directory.Delete(LoginWindow.RootDir, true); } catch { }

        // Must happen BEFORE any Roblox client starts.
        var acquired = MutexManager.Acquire();

        var main = new MainWindow();
        MainWindow = main;
        ShutdownMode = ShutdownMode.OnLastWindowClose;
        main.Show();

        var running = Process.GetProcessesByName("RobloxPlayerBeta").Length;
        if (!acquired || running > 0)
        {
            MessageBox.Show(
                "Roblox is already running (or another multi-instance tool holds the lock).\n\n" +
                "Close every Roblox window, then restart Valiant Account Manager. Until then, launching is disabled.",
                "Valiant Account Manager", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        MutexManager.Release();
        base.OnExit(e);
    }
}
