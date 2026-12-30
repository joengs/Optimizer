namespace Optimizer.Core;

public static class StartupTask
{
    public const string TaskName = "O7OptimizerStartup";

    public static bool IsEnabled() => ScheduledTaskService.Exists(TaskName);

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
            ScheduledTaskService.RegisterLogonTask(
                TaskName,
                exe,
                "--startup",
                "Starts O7 Optimizer when you sign in to Windows.");
            if (ScheduledTaskService.Exists(TaskName))
            {
                return true;
            }

            error = "Could not create the Windows startup task.";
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
            ScheduledTaskService.Delete(TaskName);
            if (!IsEnabled())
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
