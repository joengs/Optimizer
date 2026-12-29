using System.Runtime.InteropServices;

namespace Optimizer.Native;

public static class PrivilegeHelper
{
    public static bool TryEnableDebugPrivilege() => TryEnablePrivilege("SeDebugPrivilege");

    public static bool TryEnableMemoryPrivileges()
    {
        var quota = TryEnablePrivilege("SeIncreaseQuotaPrivilege");
        var profile = TryEnablePrivilege("SeProfileSingleProcessPrivilege");
        return quota && profile;
    }

    public static bool TryEnablePrivilege(string privilegeName)
    {
        if (!NativeMethods.OpenProcessToken(
                NativeMethods.GetCurrentProcess(),
                NativeMethods.TokenAdjustPrivileges | NativeMethods.TokenQuery,
                out var token))
        {
            return false;
        }

        try
        {
            if (!NativeMethods.LookupPrivilegeValue(null, privilegeName, out var luid))
            {
                return false;
            }

            var privileges = new NativeMethods.TokenPrivileges
            {
                PrivilegeCount = 1,
                Luid = luid,
                Attributes = NativeMethods.SePrivilegeEnabled
            };

            if (!NativeMethods.AdjustTokenPrivileges(token, false, ref privileges, 0, IntPtr.Zero, IntPtr.Zero))
            {
                return false;
            }

            return Marshal.GetLastWin32Error() != NativeMethods.ErrorNotAllAssigned;
        }
        finally
        {
            NativeMethods.CloseHandle(token);
        }
    }
}
