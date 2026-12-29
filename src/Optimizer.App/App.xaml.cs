using System.Diagnostics;
using System.IO;
using System.Windows;
using Optimizer.Core;
using Optimizer.Native;

namespace Optimizer.App;

public partial class App : System.Windows.Application
{
    private OptimizationEngine? _engine;
    private GameWatcher? _watcher;
    private MainWindow? _window;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        PrivilegeHelper.TryEnableDebugPrivilege();
        PrivilegeHelper.TryEnableMemoryPrivileges();
        ProcessPriorityNative.KeepCurrentProcessResponsive();

        if (e.Args.Any(arg => arg.Equals("--self-test", StringComparison.OrdinalIgnoreCase)))
        {
            var logPath = e.Args.SkipWhile(arg => !arg.Equals("--self-test", StringComparison.OrdinalIgnoreCase))
                .Skip(1)
                .FirstOrDefault() ?? Path.Combine(AppPaths.RootDirectory, "self-test.log");
            var code = SelfTest.Run(logPath);
            Shutdown(code);
            return;
        }

        if (e.Args.Any(arg => arg.Equals("--restore", StringComparison.OrdinalIgnoreCase) ||
                              arg.Equals("--restore-if-orphaned", StringComparison.OrdinalIgnoreCase)))
        {
            var orphanedOnly = e.Args.Any(arg => arg.Equals("--restore-if-orphaned", StringComparison.OrdinalIgnoreCase));
            if (!orphanedOnly || !WatchdogLauncher.IsOptimizerUiOrWatchdogRunning())
            {
                using var restoreEngine = new OptimizationEngine();
                restoreEngine.RecoverIfNeeded();
            }

            Shutdown(0);
            return;
        }

        if (TryGetWatchdogParentId(e.Args, out var parentId))
        {
            WaitForParentThenRestore(parentId);
            Shutdown(0);
            return;
        }

        WatchdogLauncher.EnsureScheduledRestoreTask();

        _engine = new OptimizationEngine();
        var recovery = _engine.RecoverIfNeeded();
        _watcher = new GameWatcher(_engine);

        StartupTask.Sync(_engine.Profile.Settings.StartWithWindows);

        _window = new MainWindow(_engine, _watcher, recovery.Message);
        MainWindow = _window;
        _window.Show();
        if (e.Args.Any(arg => arg.Equals("--startup", StringComparison.OrdinalIgnoreCase)))
        {
            _window.WindowState = WindowState.Minimized;
            _window.Hide();
        }

        _watcher.Start();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _watcher?.Dispose();
        _engine?.Dispose();
        base.OnExit(e);
    }

    private static bool TryGetWatchdogParentId(string[] args, out int parentId)
    {
        parentId = 0;
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (args[i].Equals("--watchdog", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(args[i + 1], out parentId))
            {
                return true;
            }
        }

        return false;
    }

    private static void WaitForParentThenRestore(int parentId)
    {
        try
        {
            using var parent = Process.GetProcessById(parentId);
            parent.WaitForExit();
        }
        catch
        {
            // Parent already exited.
        }

        using var engine = new OptimizationEngine();
        engine.RecoverIfNeeded();
    }
}
