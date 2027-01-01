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

    public static bool TryReadMinCores(Guid scheme, out uint ac, out uint dc)
    {
        ac = 0;
        dc = 0;
        var schemeGuid = scheme;
        var subgroup = NativeMethods.ProcessorPowerSubgroup;
        var setting = NativeMethods.ProcessorMinCoresSetting;
        return NativeMethods.PowerReadAcValueIndex(IntPtr.Zero, ref schemeGuid, ref subgroup, ref setting, out ac) == 0 &&
               NativeMethods.PowerReadDcValueIndex(IntPtr.Zero, ref schemeGuid, ref subgroup, ref setting, out dc) == 0;
    }

    public static bool TryWriteMinCores(Guid scheme, uint ac, uint dc, out string? error)
    {
        error = null;
        var schemeGuid = scheme;
        var subgroup = NativeMethods.ProcessorPowerSubgroup;
        var setting = NativeMethods.ProcessorMinCoresSetting;
        if (NativeMethods.PowerWriteAcValueIndex(IntPtr.Zero, ref schemeGuid, ref subgroup, ref setting, ac) != 0 ||
            NativeMethods.PowerWriteDcValueIndex(IntPtr.Zero, ref schemeGuid, ref subgroup, ref setting, dc) != 0)
        {
            error = "Could not update processor core parking.";
            return false;
        }

        return TrySetScheme(scheme, out error);
    }

    public static string DescribeScheme(Guid scheme)
    {
        if (scheme == NativeMethods.UltimatePerformanceScheme) return "Ultimate Performance";
        if (scheme == NativeMethods.HighPerformanceScheme) return "High performance";
        if (scheme == NativeMethods.BalancedScheme) return "Balanced";
        return scheme.ToString();
    }
}
