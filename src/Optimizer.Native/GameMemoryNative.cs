using System.Runtime.InteropServices;

namespace Optimizer.Native;

public static class GameMemoryNative
{
    public static bool TryGetMemoryPriority(int processId, out uint priority)
    {
        priority = NativeMethods.MemoryPriorityNormal;
        var handle = NativeMethods.OpenProcess(
            NativeMethods.ProcessQueryInformation | NativeMethods.ProcessQueryLimitedInformation,
            false,
            processId);
        if (handle == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            var info = new NativeMethods.MemoryPriorityInformation();
            if (!NativeMethods.GetProcessInformation(handle, NativeMethods.ProcessMemoryPriority, ref info, Marshal.SizeOf<NativeMethods.MemoryPriorityInformation>()))
            {
                return false;
            }

            priority = info.MemoryPriority;
            return true;
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    public static bool TryKeepWorkingSet(int processId, out uint previous, out string? error)
    {
        previous = NativeMethods.MemoryPriorityNormal;
        error = null;
        TryGetMemoryPriority(processId, out previous);
        var handle = NativeMethods.OpenProcess(
            NativeMethods.ProcessSetInformation | NativeMethods.ProcessQueryInformation | NativeMethods.ProcessQueryLimitedInformation | NativeMethods.ProcessSetQuota,
            false,
            processId);
        if (handle == IntPtr.Zero)
        {
            error = $"OpenProcess failed ({Marshal.GetLastWin32Error()}).";
            return false;
        }

        try
        {
            var info = new NativeMethods.MemoryPriorityInformation { MemoryPriority = NativeMethods.MemoryPriorityNormal };
            if (!NativeMethods.SetProcessInformation(handle, NativeMethods.ProcessMemoryPriority, ref info, Marshal.SizeOf<NativeMethods.MemoryPriorityInformation>()))
            {
                error = $"Could not set memory priority ({Marshal.GetLastWin32Error()}).";
                return false;
            }

            NativeMethods.SetProcessWorkingSetSizeEx(
                handle,
                new IntPtr(32 * 1024 * 1024),
                new IntPtr(-1),
                NativeMethods.QuotaLimitsHardWsMinEnable);
            return true;
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    public static bool TryRestoreMemoryPriority(int processId, uint previous, out string? error)
    {
        error = null;
        var handle = NativeMethods.OpenProcess(
            NativeMethods.ProcessSetInformation | NativeMethods.ProcessQueryInformation | NativeMethods.ProcessQueryLimitedInformation | NativeMethods.ProcessSetQuota,
            false,
            processId);
        if (handle == IntPtr.Zero)
        {
            error = $"OpenProcess failed ({Marshal.GetLastWin32Error()}).";
            return false;
        }

        try
        {
            var info = new NativeMethods.MemoryPriorityInformation { MemoryPriority = previous == 0 ? NativeMethods.MemoryPriorityNormal : previous };
            NativeMethods.SetProcessWorkingSetSizeEx(handle, new IntPtr(-1), new IntPtr(-1), NativeMethods.QuotaLimitsHardWsMinDisable);
            if (!NativeMethods.SetProcessInformation(handle, NativeMethods.ProcessMemoryPriority, ref info, Marshal.SizeOf<NativeMethods.MemoryPriorityInformation>()))
            {
                error = $"Could not restore memory priority ({Marshal.GetLastWin32Error()}).";
                return false;
            }

            return true;
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }
}
