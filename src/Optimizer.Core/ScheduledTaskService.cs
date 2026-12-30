using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Optimizer.Core;

public static class ScheduledTaskService
{
    private const int TaskTriggerLogon = 9;
    private const int TaskTriggerTime = 1;
    private const int TaskActionExec = 0;
    private const int TaskRunLevelHighest = 1;
    private const int TaskCreateOrUpdate = 6;
    private const int TaskLogonInteractiveToken = 3;

    public static bool Exists(string taskName)
    {
        try
        {
            _ = Call(GetRootFolder(), "GetTask", taskName);
            return true;
        }
        catch
        {
            return QueryWithSchtasks(taskName);
        }
    }

    public static void Delete(string taskName)
    {
        try
        {
            Call(GetRootFolder(), "DeleteTask", taskName, 0);
            return;
        }
        catch
        {
            // Fall back to schtasks if the task is already gone or COM is unavailable.
        }

        RunSchtasks($"/Delete /TN \"{taskName}\" /F");
    }

    public static void RegisterLogonTask(string taskName, string exe, string arguments, string description)
    {
        try
        {
            var task = CreateTask(description);
            var trigger = Call(Get(task, "Triggers")!, "Create", TaskTriggerLogon);
            Set(trigger!, "Enabled", true);
            AddExecAction(task, exe, arguments);
            Register(taskName, task);
            return;
        }
        catch (Exception comError)
        {
            try
            {
                if (RunSchtasks($"/Create /TN \"{taskName}\" /SC ONLOGON /RL HIGHEST /F /TR \"\\\"{exe}\\\" {arguments}\"") == 0)
                {
                    return;
                }
            }
            catch
            {
                // schtasks.exe is a fallback only. Some PCs block that command line.
            }

            throw new InvalidOperationException($"Could not create the Windows startup task. {comError.Message}".Trim());
        }
    }

    public static void RegisterMinuteTask(string taskName, string exe, string arguments, string description)
    {
        try
        {
            var task = CreateTask(description);
            var trigger = Call(Get(task, "Triggers")!, "Create", TaskTriggerTime);
            Set(trigger!, "StartBoundary", DateTime.Now.AddMinutes(1).ToString("yyyy-MM-ddTHH:mm:ss"));
            Set(trigger!, "Enabled", true);
            var repetition = Get(trigger!, "Repetition")!;
            Set(repetition, "Interval", "PT1M");
            Set(repetition, "StopAtDurationEnd", false);
            AddExecAction(task, exe, arguments);
            Register(taskName, task);
        }
        catch
        {
            try
            {
                RunSchtasks($"/Create /TN \"{taskName}\" /SC MINUTE /MO 1 /RL HIGHEST /F /TR \"\\\"{exe}\\\" {arguments}\"");
            }
            catch
            {
                // The watchdog process is the primary restore path if the minute task cannot be created.
            }
        }
    }

    private static object CreateTask(string description)
    {
        var service = Connect();
        var task = Call(service, "NewTask", 0)!;
        Set(Get(task, "RegistrationInfo")!, "Description", description);
        Set(Get(task, "Principal")!, "RunLevel", TaskRunLevelHighest);
        var settings = Get(task, "Settings")!;
        Set(settings, "DisallowStartIfOnBatteries", false);
        Set(settings, "StopIfGoingOnBatteries", false);
        Set(settings, "Enabled", true);
        Set(settings, "StartWhenAvailable", true);
        Set(settings, "MultipleInstances", 2);
        return task;
    }

    private static void AddExecAction(object task, string exe, string arguments)
    {
        var action = Call(Get(task, "Actions")!, "Create", TaskActionExec)!;
        Set(action, "Path", exe);
        Set(action, "Arguments", arguments);
        Set(action, "WorkingDirectory", Path.GetDirectoryName(exe) ?? string.Empty);
    }

    private static void Register(string taskName, object task)
    {
        Call(GetRootFolder(), "RegisterTaskDefinition", taskName, task, TaskCreateOrUpdate, null, null, TaskLogonInteractiveToken);
    }

    private static object GetRootFolder() => Call(Connect(), "GetFolder", "\\")!;

    private static object Connect()
    {
        var type = Type.GetTypeFromProgID("Schedule.Service")
            ?? throw new InvalidOperationException("Windows Task Scheduler is not available.");
        var service = Activator.CreateInstance(type)
            ?? throw new InvalidOperationException("Windows Task Scheduler could not be started.");
        Call(service, "Connect");
        return service;
    }

    private static bool QueryWithSchtasks(string taskName)
    {
        try
        {
            return RunSchtasks($"/Query /TN \"{taskName}\"") == 0;
        }
        catch
        {
            return false;
        }
    }

    private static int RunSchtasks(string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "schtasks.exe"),
            Arguments = arguments,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Environment.SystemDirectory
        });
        process?.WaitForExit(8000);
        return process?.ExitCode ?? 1;
    }

    private static object? Call(object target, string name, params object?[] args)
        => Invoke(target, name, BindingFlags.InvokeMethod, args);

    private static object? Get(object target, string name)
        => Invoke(target, name, BindingFlags.GetProperty, null);

    private static void Set(object target, string name, object? value)
        => Invoke(target, name, BindingFlags.SetProperty, [value]);

    private static object? Invoke(object target, string name, BindingFlags flags, object?[]? args)
    {
        try
        {
            return target.GetType().InvokeMember(name, flags, null, target, args);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            throw ex.InnerException;
        }
        catch (COMException)
        {
            throw;
        }
    }
}
