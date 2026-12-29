using System.Runtime.InteropServices;

namespace Optimizer.Native;

public static class HotkeyNative
{
    public const int RestoreHotkeyId = 0x4F50;
    public const uint ModControl = 0x0002;
    public const uint ModShift = 0x0004;
    public const uint VkF12 = 0x7B;
    public const int WmHotkey = 0x0312;

    public static bool RegisterRestoreHotkey(IntPtr windowHandle)
        => NativeMethods.RegisterHotKey(windowHandle, RestoreHotkeyId, ModControl | ModShift, VkF12);

    public static void UnregisterRestoreHotkey(IntPtr windowHandle)
        => NativeMethods.UnregisterHotKey(windowHandle, RestoreHotkeyId);
}
