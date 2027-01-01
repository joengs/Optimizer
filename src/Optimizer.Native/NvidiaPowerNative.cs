using System.Diagnostics;
using Microsoft.Win32;

namespace Optimizer.Native;

public sealed class NvidiaPowerState
{
    public string KeyPath { get; init; } = "";
    public int? PerfLevelSrc { get; init; }
    public int? PowerMizerEnable { get; init; }
    public int? PowerMizerLevel { get; init; }
    public int? PowerMizerLevelAc { get; init; }
    public bool PersistenceWasEnabled { get; init; }
    public bool ChangedPersistence { get; init; }
}

public static class NvidiaPowerNative
{
    private const string DisplayClass = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

    public static bool TryEnableMaxPerformance(out NvidiaPowerState? state, out string? error)
    {
        state = null;
        error = null;
        var keyPath = FindNvidiaKey();
        if (keyPath is null)
        {
            error = "No NVIDIA display adapter key was found.";
            return false;
        }

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(keyPath, writable: true);
            if (key is null)
            {
                error = "Could not open the NVIDIA adapter key.";
                return false;
            }

            var persistenceWasEnabled = ReadPersistenceMode();
            var changedPersistence = TrySetPersistence(true);
            state = new NvidiaPowerState
            {
                KeyPath = keyPath,
                PerfLevelSrc = ReadInt(key, "PerfLevelSrc"),
                PowerMizerEnable = ReadInt(key, "PowerMizerEnable"),
                PowerMizerLevel = ReadInt(key, "PowerMizerLevel"),
                PowerMizerLevelAc = ReadInt(key, "PowerMizerLevelAC"),
                PersistenceWasEnabled = persistenceWasEnabled,
                ChangedPersistence = changedPersistence && !persistenceWasEnabled
            };

            key.SetValue("PerfLevelSrc", 0x2222, RegistryValueKind.DWord);
            key.SetValue("PowerMizerEnable", 0, RegistryValueKind.DWord);
            key.SetValue("PowerMizerLevel", 1, RegistryValueKind.DWord);
            key.SetValue("PowerMizerLevelAC", 1, RegistryValueKind.DWord);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public static void Restore(NvidiaPowerState state)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(state.KeyPath, writable: true);
            if (key is not null)
            {
                RestoreInt(key, "PerfLevelSrc", state.PerfLevelSrc);
                RestoreInt(key, "PowerMizerEnable", state.PowerMizerEnable);
                RestoreInt(key, "PowerMizerLevel", state.PowerMizerLevel);
                RestoreInt(key, "PowerMizerLevelAC", state.PowerMizerLevelAc);
            }
        }
        catch
        {
            // Restoring NVIDIA power values is best-effort.
        }

        if (state.ChangedPersistence)
        {
            TrySetPersistence(false);
        }
    }

    private static string? FindNvidiaKey()
    {
        using var root = Registry.LocalMachine.OpenSubKey(DisplayClass);
        if (root is null)
        {
            return null;
        }

        foreach (var name in root.GetSubKeyNames())
        {
            if (name.Equals("Properties", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            using var child = root.OpenSubKey(name);
            var driver = child?.GetValue("DriverDesc") as string ?? child?.GetValue("ProviderName") as string;
            if (!string.IsNullOrWhiteSpace(driver) && driver.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase))
            {
                return DisplayClass + "\\" + name;
            }
        }

        return null;
    }

    private static int? ReadInt(RegistryKey key, string name)
    {
        var value = key.GetValue(name);
        return value is int number ? number : null;
    }

    private static void RestoreInt(RegistryKey key, string name, int? value)
    {
        if (value is int number)
        {
            key.SetValue(name, number, RegistryValueKind.DWord);
        }
        else
        {
            key.DeleteValue(name, throwOnMissingValue: false);
        }
    }

    private static bool ReadPersistenceMode()
    {
        var output = RunNvidiaSmi("--query-gpu=persistence_mode --format=csv,noheader");
        return output.Contains("Enabled", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TrySetPersistence(bool enabled)
    {
        var output = RunNvidiaSmi(enabled ? "-pm 1" : "-pm 0");
        return output is not null;
    }

    private static string RunNvidiaSmi(string arguments)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = "nvidia-smi",
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            });
            if (process is null)
            {
                return "";
            }

            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit(4000);
            return process.ExitCode == 0 ? output : "";
        }
        catch
        {
            return "";
        }
    }
}
