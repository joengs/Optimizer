using System.Runtime.InteropServices;

namespace Optimizer.Native;

public static class PowerNative
{
    public static Guid? GetActiveScheme()
    {
        var result = NativeMethods.PowerGetActiveScheme(IntPtr.Zero, out var pointer);
        if (result != 0 || pointer == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStructure<Guid>(pointer);
        }
        finally
        {
            NativeMethods.LocalFree(pointer);
        }
    }

    public static bool TrySetScheme(Guid scheme, out string? error)
    {
        error = null;
        var guid = scheme;
        var result = NativeMethods.PowerSetActiveScheme(IntPtr.Zero, ref guid);
        if (result != 0)
        {
            error = $"PowerSetActiveScheme failed ({result}).";
            return false;
        }

        return true;
    }

    public static bool SchemeExists(Guid scheme)
    {
        uint size = 0;
        var guid = scheme;
        NativeMethods.PowerReadFriendlyName(IntPtr.Zero, ref guid, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, ref size);
        return size > 0;
    }

    public static Guid ChoosePerformanceScheme()
    {
        if (SchemeExists(NativeMethods.UltimatePerformanceScheme))
        {
            return NativeMethods.UltimatePerformanceScheme;
        }

        return NativeMethods.HighPerformanceScheme;
    }

    public static string DescribeScheme(Guid scheme)
    {
        if (scheme == NativeMethods.UltimatePerformanceScheme) return "Ultimate Performance";
        if (scheme == NativeMethods.HighPerformanceScheme) return "High performance";
        if (scheme == NativeMethods.BalancedScheme) return "Balanced";
        return scheme.ToString();
    }
}
