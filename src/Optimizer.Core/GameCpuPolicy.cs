using System.Diagnostics;
using Optimizer.Core.Models;
using Optimizer.Native;

namespace Optimizer.Core;

public readonly record struct GameCpuChoice(bool PhysicalCoresOnly, bool OneCcdOnly)
{
    public bool AnyEnabled => PhysicalCoresOnly || OneCcdOnly;
}

public static class GameCpuPolicy
{
    public static GameCpuChoice Resolve(OptimizerProfile profile, AllowlistEntry? game)
    {
        return new GameCpuChoice(
            game?.PhysicalCoresOnly ?? profile.Settings.PhysicalCoresOnly,
            game?.OneCcdOnly ?? profile.Settings.OneCcdOnly);
    }

    public static bool AnyEnabled(OptimizerProfile profile)
    {
        if (profile.Settings.PhysicalCoresOnly || profile.Settings.OneCcdOnly)
        {
            return true;
        }

        return profile.Games.Any(game => game.PhysicalCoresOnly == true || game.OneCcdOnly == true);
    }

    public static AllowlistEntry? FindGame(NativeProcessInfo process, OptimizerProfile profile)
    {
        var listed = profile.Games.FirstOrDefault(game => ProfileStore.Matches(game, process.Name, process.Path));
        if (listed is not null)
        {
            return listed;
        }

        foreach (var game in profile.Games)
        {
            if (IsUnderGame(process.Path, game))
            {
                return game;
            }
        }

        if (!process.Name.Contains("Launcher", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var running = profile.Games.Where(game => IsGameRunning(game)).ToList();
        if (running.Count == 1)
        {
            return running[0];
        }

        return profile.Games.Count == 1 ? profile.Games[0] : null;
    }

    private static bool IsUnderGame(string? processPath, AllowlistEntry game)
    {
        if (string.IsNullOrWhiteSpace(processPath) || string.IsNullOrWhiteSpace(game.FullPath))
        {
            return false;
        }

        var root = GetGameRoot(game.FullPath);
        return !string.IsNullOrWhiteSpace(root) &&
               processPath.StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsGameRunning(AllowlistEntry game)
    {
        var name = Path.GetFileNameWithoutExtension(ProtectedProcessCatalog.NormalizeName(game.ExeName));
        try
        {
            return Process.GetProcessesByName(name).Any(process =>
            {
                try
                {
                    var processName = process.ProcessName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                        ? process.ProcessName
                        : process.ProcessName + ".exe";
                    return ProfileStore.Matches(game, processName, ProcessNative.TryGetProcessPath(process.Id));
                }
                finally
                {
                    process.Dispose();
                }
            });
        }
        catch
        {
            return false;
        }
    }

    private static string? GetGameRoot(string? fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath))
        {
            return null;
        }

        var folder = Path.GetDirectoryName(fullPath);
        if (string.IsNullOrWhiteSpace(folder))
        {
            return null;
        }

        var name = Path.GetFileName(folder);
        if (name.Equals("Bin64", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("bin", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("Win64", StringComparison.OrdinalIgnoreCase))
        {
            folder = Path.GetDirectoryName(folder) ?? folder;
            name = Path.GetFileName(folder);
        }

        if (name.Equals("LIVE", StringComparison.OrdinalIgnoreCase))
        {
            folder = Path.GetDirectoryName(folder) ?? folder;
        }

        return folder;
    }
}
