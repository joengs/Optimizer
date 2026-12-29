using System.Runtime.InteropServices;

namespace Optimizer.Native;

public sealed class MemoryCleanupResult
{
    public int TrimmedCount { get; init; }
    public int SkippedCount { get; init; }
    public bool StandbyPurged { get; init; }
    public ulong AvailableBeforeBytes { get; init; }
    public ulong AvailableAfterBytes { get; init; }
    public IReadOnlyList<string> Notes { get; init; } = [];
}

public static class MemoryNative
{
    public static ulong GetAvailablePhysicalBytes()
    {
        var memory = new NativeMethods.MemoryStatusEx
        {
            Length = (uint)Marshal.SizeOf<NativeMethods.MemoryStatusEx>()
        };
        return NativeMethods.GlobalMemoryStatusEx(ref memory) ? memory.AvailPhys : 0;
    }

    public static bool TryEmptyWorkingSet(int processId, out string? error)
    {
        error = null;
        var handle = NativeMethods.OpenProcess(
            NativeMethods.ProcessSetQuota | NativeMethods.ProcessQueryInformation | NativeMethods.ProcessQueryLimitedInformation,
            false,
            processId);
        if (handle == IntPtr.Zero)
        {
            error = $"OpenProcess failed ({Marshal.GetLastWin32Error()}).";
            return false;
        }

        try
        {
            if (!NativeMethods.EmptyWorkingSet(handle))
            {
                error = $"EmptyWorkingSet failed ({Marshal.GetLastWin32Error()}).";
                return false;
            }

            return true;
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    public static bool TryPurgeStandbyList(out string? error)
    {
        error = null;
        PrivilegeHelper.TryEnableMemoryPrivileges();

        var flush = NativeMethods.MemoryFlushModifiedList;
        var flushStatus = NativeMethods.NtSetSystemInformation(
            NativeMethods.SystemMemoryListInformation,
            ref flush,
            sizeof(int));
        if (flushStatus != 0)
        {
            error = $"Could not flush modified pages (0x{flushStatus:X8}).";
            return false;
        }

        var purge = NativeMethods.MemoryPurgeStandbyList;
        var purgeStatus = NativeMethods.NtSetSystemInformation(
            NativeMethods.SystemMemoryListInformation,
            ref purge,
            sizeof(int));
        if (purgeStatus != 0)
        {
            error = $"Could not purge standby memory (0x{purgeStatus:X8}).";
            return false;
        }

        return true;
    }
}
