using Optimizer.Core.Models;
using Optimizer.Native;

namespace Optimizer.Core;

public static class GameCompanionFinder
{
    public static IReadOnlyList<GameCompanion> Find(
        OptimizerProfile profile,
        IReadOnlyList<NativeProcessInfo> processes)
    {
        var companions = new List<GameCompanion>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var process in processes)
        {
            if (!TryGetCompanion(process, profile, processes, out var gameName, out var reason))
            {
                continue;
            }

            if (ProfileStore.IsListed(profile.Allowlist, process.Name, process.Path) ||
                ProfileStore.IsListed(profile.Games, process.Name, process.Path))
            {
                continue;
            }

            var key = ProtectedProcessCatalog.NormalizeName(process.Name);
            if (!seen.Add(key))
            {
                continue;
            }

            companions.Add(new GameCompanion
            {
                ExeName = key,
                FullPath = process.Path,
                DisplayName = Path.GetFileNameWithoutExtension(key),
                GameName = gameName,
                Reason = reason
            });
        }

        return companions
            .OrderBy(companion => companion.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static bool IsCompanion(
        NativeProcessInfo process,
        OptimizerProfile profile,
        IReadOnlyList<NativeProcessInfo> processes)
        => TryGetCompanion(process, profile, processes, out _, out _);

    private static bool TryGetCompanion(
        NativeProcessInfo process,
        OptimizerProfile profile,
        IReadOnlyList<NativeProcessInfo> processes,
        out string gameName,
        out string reason)
    {
        gameName = "";
        reason = "";

        if (process.Id == Environment.ProcessId)
        {
            return false;
        }

        if (ProtectedProcessCatalog.IsProtected(process.Id, process.Name, process.Path, process.SessionId))
        {
            return false;
        }

        if (ProfileStore.IsListed(profile.Games, process.Name, process.Path))
        {
            return false;
        }

        var seeds = BuildSeedIds(profile, processes);
        if (seeds.Count == 0)
        {
            return false;
        }

        if (seeds.Contains(process.Id))
        {
            gameName = FindRelatedGameName(process, profile, processes) ?? "the listed game";
            reason = "This process belongs to the game or its launcher.";
            return true;
        }

        if (HasSeedAncestor(process, seeds, processes))
        {
            gameName = FindRelatedGameName(process, profile, processes) ?? "the listed game";
            reason = "This process was started by the game or its launcher.";
            return true;
        }

        return false;
    }

    private static HashSet<int> BuildSeedIds(OptimizerProfile profile, IReadOnlyList<NativeProcessInfo> processes)
    {
        var seeds = new HashSet<int>();
        foreach (var process in processes)
        {
            if (ProfileStore.IsListed(profile.Games, process.Name, process.Path) ||
                IsUnderGameInstallFolder(process.Path, profile))
            {
                seeds.Add(process.Id);
            }
        }

        foreach (var process in processes)
        {
            if (!ProfileStore.IsListed(profile.Games, process.Name, process.Path))
            {
                continue;
            }

            var parentId = process.ParentId;
            var seen = new HashSet<int>();
            while (parentId != 0 && seen.Add(parentId))
            {
                var parent = processes.FirstOrDefault(candidate => candidate.Id == parentId);
                if (parent is null)
                {
                    break;
                }

                if (ProtectedProcessCatalog.IsProtected(parent.Id, parent.Name, parent.Path, parent.SessionId))
                {
                    break;
                }

                seeds.Add(parent.Id);
                parentId = parent.ParentId;
            }
        }

        return seeds;
    }

    private static bool HasSeedAncestor(
        NativeProcessInfo process,
        HashSet<int> seeds,
        IReadOnlyList<NativeProcessInfo> processes)
    {
        var seen = new HashSet<int>();
        var parentId = process.ParentId;
        while (parentId != 0 && seen.Add(parentId))
        {
            if (seeds.Contains(parentId))
            {
                return true;
            }

            var parent = processes.FirstOrDefault(candidate => candidate.Id == parentId);
            if (parent is null)
            {
                return false;
            }

            if (ProtectedProcessCatalog.IsProtected(parent.Id, parent.Name, parent.Path, parent.SessionId))
            {
                return false;
            }

            parentId = parent.ParentId;
        }

        return false;
    }

    private static string? FindRelatedGameName(
        NativeProcessInfo process,
        OptimizerProfile profile,
        IReadOnlyList<NativeProcessInfo> processes)
    {
        foreach (var game in profile.Games)
        {
            if (ProfileStore.IsListed([game], process.Name, process.Path) ||
                IsUnderGame(process.Path, game))
            {
                return game.DisplayName;
            }
        }

        var seen = new HashSet<int>();
        var current = process;
        while (current.ParentId != 0 && seen.Add(current.ParentId))
        {
            var parent = processes.FirstOrDefault(candidate => candidate.Id == current.ParentId);
            if (parent is null)
            {
                break;
            }

            var match = profile.Games.FirstOrDefault(game =>
                ProfileStore.IsListed([game], parent.Name, parent.Path) || IsUnderGame(parent.Path, game));
            if (match is not null)
            {
                return match.DisplayName;
            }

            current = parent;
        }

        return profile.Games.FirstOrDefault()?.DisplayName;
    }

    private static bool IsUnderGameInstallFolder(string? processPath, OptimizerProfile profile)
        => profile.Games.Any(game => IsUnderGame(processPath, game));

    private static bool IsUnderGame(string? processPath, AllowlistEntry game)
    {
        if (string.IsNullOrWhiteSpace(processPath) || string.IsNullOrWhiteSpace(game.FullPath))
        {
            return false;
        }

        var folder = Path.GetDirectoryName(game.FullPath);
        if (string.IsNullOrWhiteSpace(folder))
        {
            return false;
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

        return processPath.StartsWith(folder, StringComparison.OrdinalIgnoreCase);
    }
}
