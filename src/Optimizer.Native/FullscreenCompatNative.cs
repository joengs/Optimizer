using Microsoft.Win32;

namespace Optimizer.Native;

public static class FullscreenCompatNative
{
    public const string KeyPath = @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers";
    public const string DisableFlag = "DISABLEDXMAXIMIZEDWINDOWEDMODE";

    public static bool TryDisableOptimizations(string exePath, out string? previous, out bool hadValue, out string? error)
    {
        previous = null;
        hadValue = false;
        error = null;
        if (string.IsNullOrWhiteSpace(exePath))
        {
            error = "The game path is missing.";
            return false;
        }

        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(KeyPath);
            if (key is null)
            {
                error = "Could not open the fullscreen compatibility key.";
                return false;
            }

            previous = key.GetValue(exePath) as string;
            hadValue = previous is not null;
            key.SetValue(exePath, MergeFlag(previous), RegistryValueKind.String);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public static void Restore(string exePath, string? previous, bool hadValue)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(KeyPath);
            if (key is null)
            {
                return;
            }

            if (hadValue && previous is not null)
            {
                key.SetValue(exePath, previous, RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(exePath, throwOnMissingValue: false);
            }
        }
        catch
        {
            // Restoring a compatibility flag is best-effort.
        }
    }

    private static string MergeFlag(string? previous)
    {
        if (string.IsNullOrWhiteSpace(previous))
        {
            return "~ " + DisableFlag;
        }

        return previous.Contains(DisableFlag, StringComparison.OrdinalIgnoreCase)
            ? previous
            : previous.Trim() + " " + DisableFlag;
    }
}
