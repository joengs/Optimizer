using Microsoft.Win32;

namespace Optimizer.Native;

public static class GpuPreferenceNative
{
    public const string KeyPath = @"Software\Microsoft\DirectX\UserGpuPreferences";
    public const string HighPerformanceValue = "GpuPreference=2;";

    public static bool TryPreferHighPerformance(string exePath, out string? previous, out bool hadValue, out string? error)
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
                error = "Could not open the Windows GPU preference key.";
                return false;
            }

            previous = key.GetValue(exePath) as string;
            hadValue = previous is not null;
            key.SetValue(exePath, HighPerformanceValue, RegistryValueKind.String);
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
            // Restoring a GPU preference is best-effort.
        }
    }
}
