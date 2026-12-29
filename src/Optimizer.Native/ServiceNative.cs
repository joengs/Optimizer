using System.ServiceProcess;

namespace Optimizer.Native;

public sealed class ServiceState
{
    public string Name { get; init; } = "";
    public bool Exists { get; init; }
    public bool WasRunning { get; init; }
}

public static class ServiceNative
{
    public static ServiceState Query(string serviceName)
    {
        try
        {
            using var controller = new ServiceController(serviceName);
            var status = controller.Status;
            return new ServiceState
            {
                Name = serviceName,
                Exists = true,
                WasRunning = status is ServiceControllerStatus.Running or ServiceControllerStatus.StartPending
            };
        }
        catch
        {
            return new ServiceState { Name = serviceName, Exists = false, WasRunning = false };
        }
    }

    public static bool TryStop(string serviceName, out string? error)
    {
        error = null;
        try
        {
            using var controller = new ServiceController(serviceName);
            if (controller.Status is ServiceControllerStatus.Stopped or ServiceControllerStatus.StopPending)
            {
                return true;
            }

            if (!controller.CanStop)
            {
                error = $"{serviceName} cannot be stopped.";
                return false;
            }

            controller.Stop();
            controller.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(15));
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public static bool TryStart(string serviceName, out string? error)
    {
        error = null;
        try
        {
            using var controller = new ServiceController(serviceName);
            if (controller.Status is ServiceControllerStatus.Running or ServiceControllerStatus.StartPending)
            {
                return true;
            }

            controller.Start();
            controller.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(15));
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }
}
