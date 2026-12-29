using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Optimizer.Native;

public sealed class NativeProcessInfo
{
    public int Id { get; init; }
    public string Name { get; init; } = "";
    public string? Path { get; init; }
    public int SessionId { get; init; }
    public int ParentId { get; init; }
    public DateTime? StartTimeUtc { get; init; }
    public long WorkingSetBytes { get; init; }
}

public static class ProcessNative
{
    public static IReadOnlyList<NativeProcessInfo> EnumerateProcesses()
    {
        var results = new List<NativeProcessInfo>();
        foreach (var process in Process.GetProcesses())
        {
            try
            {
                results.Add(new NativeProcessInfo
                {
                    Id = process.Id,
                    Name = process.ProcessName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                        ? process.ProcessName
                        : process.ProcessName + ".exe",
                    Path = TryGetProcessPath(process.Id),
                    SessionId = SafeSessionId(process),
                    ParentId = TryGetParentId(process.Id),
                    StartTimeUtc = SafeStartTimeUtc(process),
                    WorkingSetBytes = SafeWorkingSet(process)
                });
            }
            catch
            {
                // Process exited while enumerating.
            }
            finally
            {
                process.Dispose();
            }
        }

        return results;
    }

    public static int TryGetParentId(int processId)
    {
        var handle = NativeMethods.OpenProcess(NativeMethods.ProcessQueryLimitedInformation, false, processId);
        if (handle == IntPtr.Zero)
        {
            return 0;
        }

        try
        {
            var info = new NativeMethods.ProcessBasicInformation();
            var status = NativeMethods.NtQueryInformationProcess(
                handle,
                0,
                ref info,
                Marshal.SizeOf<NativeMethods.ProcessBasicInformation>(),
                out _);
            return status == 0 ? info.InheritedFromUniqueProcessId.ToInt32() : 0;
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    public static long TryGetWorkingSet(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return process.WorkingSet64;
        }
        catch
        {
            return 0;
        }
    }

    public static string? TryGetProcessPath(int processId)
    {
        var handle = NativeMethods.OpenProcess(NativeMethods.ProcessQueryLimitedInformation, false, processId);
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var builder = new StringBuilder(1024);
            var size = builder.Capacity;
            if (!NativeMethods.QueryFullProcessImageName(handle, 0, builder, ref size))
            {
                return null;
            }

            return builder.ToString();
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    public static bool TrySuspend(int processId, out string? error)
    {
        return TryNtProcess(processId, NativeMethods.NtSuspendProcess, out error);
    }

    public static bool TryResume(int processId, out string? error)
    {
        return TryNtProcess(processId, NativeMethods.NtResumeProcess, out error);
    }

    public static bool TryGetAffinityMask(int processId, out ulong mask)
    {
        mask = 0;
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
            if (!NativeMethods.GetProcessAffinityMask(handle, out var processMask, out _))
            {
                return false;
            }

            mask = processMask.ToUInt64();
            return mask != 0;
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    public static bool TrySetAffinityMask(int processId, ulong mask, out string? error)
    {
        error = null;
        if (mask == 0)
        {
            error = "Affinity mask is empty.";
            return false;
        }

        var handle = NativeMethods.OpenProcess(
            NativeMethods.ProcessSetInformation | NativeMethods.ProcessQueryInformation | NativeMethods.ProcessQueryLimitedInformation | NativeMethods.ProcessSetLimitedInformation,
            false,
            processId);
        if (handle == IntPtr.Zero)
        {
            error = $"OpenProcess failed ({Marshal.GetLastWin32Error()}).";
            return false;
        }

        try
        {
            if (NativeMethods.SetProcessAffinityMask(handle, new UIntPtr(mask)) && AffinityMatches(processId, mask))
            {
                return true;
            }

            var affinityError = Marshal.GetLastWin32Error();
            if (TrySetThreadAffinity(processId, mask) && AffinityMatches(processId, mask))
            {
                return true;
            }

            var cpuSetIds = CpuTopologyNative.Read().GetCpuSetIds(mask);
            if (cpuSetIds.Length > 0 && NativeMethods.SetProcessDefaultCpuSets(handle, cpuSetIds, (uint)cpuSetIds.Length) && AffinityMatches(processId, mask))
            {
                return true;
            }

            error = $"Could not set CPU affinity ({affinityError}).";
            return false;
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    private static bool AffinityMatches(int processId, ulong mask) =>
        TryGetAffinityMask(processId, out var actual) && actual == mask;

    private static bool TrySetThreadAffinity(int processId, ulong mask)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            var changed = false;
            foreach (ProcessThread thread in process.Threads)
            {
                var handle = NativeMethods.OpenThread(NativeMethods.ThreadSetInformation | NativeMethods.ThreadQueryInformation, false, thread.Id);
                if (handle == IntPtr.Zero)
                {
                    continue;
                }

                try
                {
                    var previous = NativeMethods.SetThreadAffinityMask(handle, new UIntPtr(mask));
                    if (previous != UIntPtr.Zero)
                    {
                        changed = true;
                    }
                }
                finally
                {
                    NativeMethods.CloseHandle(handle);
                }
            }

            return changed;
        }
        catch
        {
            return false;
        }
    }

    public static bool TryClearCpuSets(int processId)
    {
        var handle = NativeMethods.OpenProcess(
            NativeMethods.ProcessSetLimitedInformation | NativeMethods.ProcessQueryLimitedInformation,
            false,
            processId);
        if (handle == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            return NativeMethods.SetProcessDefaultCpuSets(handle, null, 0);
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    public static bool TryGetPriorityClass(int processId, out uint priorityClass)
    {
        priorityClass = 0;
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
            priorityClass = NativeMethods.GetPriorityClass(handle);
            return priorityClass != 0;
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    public static bool TrySetPriorityClass(int processId, uint priorityClass, out string? error)
    {
        error = null;
        var handle = NativeMethods.OpenProcess(
            NativeMethods.ProcessSetInformation | NativeMethods.ProcessQueryLimitedInformation,
            false,
            processId);
        if (handle == IntPtr.Zero)
        {
            error = $"OpenProcess failed ({Marshal.GetLastWin32Error()}).";
            return false;
        }

        try
        {
            if (!NativeMethods.SetPriorityClass(handle, priorityClass))
            {
                error = $"SetPriorityClass failed ({Marshal.GetLastWin32Error()}).";
                return false;
            }

            return true;
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    public static bool ProcessMatches(int processId, string expectedName, DateTime? expectedStartUtc)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            var name = process.ProcessName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                ? process.ProcessName
                : process.ProcessName + ".exe";
            if (!name.Equals(expectedName, StringComparison.OrdinalIgnoreCase) &&
                !process.ProcessName.Equals(Path.GetFileNameWithoutExtension(expectedName), StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (expectedStartUtc is DateTime expected)
            {
                var actual = SafeStartTimeUtc(process);
                if (actual is null)
                {
                    return true;
                }

                return Math.Abs((actual.Value - expected).TotalSeconds) < 2;
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    public static uint HighPriorityClass => NativeMethods.HighPriorityClass;
    public static uint NormalPriorityClass => NativeMethods.NormalPriorityClass;

    public static HashSet<int> GetPidsWithVisibleWindows()
    {
        var pids = new HashSet<int>();
        NativeMethods.EnumWindows((hWnd, _) =>
        {
            if (!NativeMethods.IsWindowVisible(hWnd))
            {
                return true;
            }

            NativeMethods.GetWindowThreadProcessId(hWnd, out var pid);
            if (pid != 0)
            {
                pids.Add((int)pid);
            }

            return true;
        }, IntPtr.Zero);
        return pids;
    }

    private static bool TryNtProcess(int processId, Func<IntPtr, int> operation, out string? error)
    {
        error = null;
        var handle = NativeMethods.OpenProcess(
            NativeMethods.ProcessSuspendResume | NativeMethods.ProcessQueryLimitedInformation,
            false,
            processId);
        if (handle == IntPtr.Zero)
        {
            error = $"OpenProcess failed ({Marshal.GetLastWin32Error()}).";
            return false;
        }

        try
        {
            var status = operation(handle);
            if (status != 0)
            {
                error = $"NT process call failed (0x{status:X8}).";
                return false;
            }

            return true;
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    private static int SafeSessionId(Process process)
    {
        try { return process.SessionId; }
        catch { return -1; }
    }

    private static DateTime? SafeStartTimeUtc(Process process)
    {
        try { return process.StartTime.ToUniversalTime(); }
        catch { return null; }
    }

    private static long SafeWorkingSet(Process process)
    {
        try { return process.WorkingSet64; }
        catch { return 0; }
    }
}
