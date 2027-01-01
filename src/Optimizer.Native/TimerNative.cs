namespace Optimizer.Native;

public static class TimerNative
{
    public const uint OneMillisecond = 10000;

    public static bool TryRequestOneMillisecond(out uint previous, out string? error)
    {
        previous = 0;
        error = null;
        NativeMethods.NtQueryTimerResolution(out _, out _, out previous);
        var status = NativeMethods.NtSetTimerResolution(OneMillisecond, true, out _);
        if (status != 0)
        {
            error = $"Could not set 1 ms timer resolution (0x{status:X8}).";
            return false;
        }

        return true;
    }

    public static void Release()
    {
        NativeMethods.NtSetTimerResolution(OneMillisecond, false, out _);
    }
}
