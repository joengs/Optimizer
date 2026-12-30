using System.Diagnostics;

namespace Optimizer.Core;

public static class WatchdogLauncher
{
    public static void StartForCurrentProcess()
    {
        var exe = GetOptimizerExePath();
        if (exe is null)
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = exe,
                Arguments = $"--watchdog {Environment.ProcessId}",
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });
        }
        catch
        {
            // The scheduled restore task is the fallback if the watchdog cannot start.
        }
    }

    public static void EnsureScheduledRestoreTask()
    {
        var exe = GetOptimizerExePath();
        if (exe is null)
        {
            return;
        }

        try
        {
            ScheduledTaskService.RegisterMinuteTask(
                "WindowsGameOptimizerRestore",
                exe,
                "--restore-if-orphaned",
                "Restores suspended processes if O7 Optimizer exits during Game Mode.");
        }
        catch
        {
            // Restore still works from the watchdog and the next app launch.
        }
    }

    public static bool IsOptimizerUiOrWatchdogRunning()
    {
        return Process.GetProcessesByName("Optimizer")
            .Any(process => process.Id != Environment.ProcessId);
    }

    private static string? GetOptimizerExePath()
    {
        var path = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        if (path.EndsWith("Optimizer.exe", StringComparison.OrdinalIgnoreCase))
        {
            return path;
        }

        var candidate = Path.Combine(AppContext.BaseDirectory, "Optimizer.exe");
        return File.Exists(candidate) ? candidate : null;
    }
}
