using System.Diagnostics;

namespace Optimizer.Core;

public static class StartupTask
{
    public const string TaskName = "O7OptimizerStartup";

    public static bool IsEnabled()
    {
        try
        {
            var start = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = $"/Query /TN \"{TaskName}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var process = Process.Start(start);
            process?.WaitForExit(5000);
            return process?.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    public static bool TrySetEnabled(bool enabled, out string? error)
    {
        error = null;
        return enabled ? TryEnable(out error) : TryDisable(out error);
    }

    public static void Sync(bool enabled)
    {
        TrySetEnabled(enabled, out _);
    }

    private static bool TryEnable(out string? error)
    {
        error = null;
        var exe = GetOptimizerExePath();
        if (exe is null)
        {
            error = "Could not find Optimizer.exe to start with Windows.";
            return false;
        }

        try
        {
            var start = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = $"/Create /TN \"{TaskName}\" /SC ONLOGON /RL HIGHEST /F /TR \"\\\"{exe}\\\" --startup\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var process = Process.Start(start);
            process?.WaitForExit(8000);
            if (process?.ExitCode == 0)
            {
                return true;
            }

            error = process?.StandardError.ReadToEnd().Trim();
            if (string.IsNullOrWhiteSpace(error))
            {
                error = "Could not create the Windows startup task.";
            }

            return false;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static bool TryDisable(out string? error)
    {
        error = null;
        if (!IsEnabled())
        {
            return true;
        }

        try
        {
            var start = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = $"/Delete /TN \"{TaskName}\" /F",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var process = Process.Start(start);
            process?.WaitForExit(8000);
            if (process?.ExitCode == 0 || !IsEnabled())
            {
                return true;
            }

            error = "Could not remove the Windows startup task.";
            return false;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static string? GetOptimizerExePath()
    {
        var path = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(path) && path.EndsWith("Optimizer.exe", StringComparison.OrdinalIgnoreCase))
        {
            return path;
        }

        var candidate = Path.Combine(AppContext.BaseDirectory, "Optimizer.exe");
        return File.Exists(candidate) ? candidate : null;
    }
}
