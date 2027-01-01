using Optimizer.Core.Models;
using Optimizer.Native;

namespace Optimizer.Core;

public sealed class ProcessInspector
{
    public IReadOnlyList<LiveProcess> Enumerate(
        OptimizerProfile profile,
        IReadOnlySet<int>? suspendedIds = null)
    {
        suspendedIds ??= new HashSet<int>();
        var processes = ProcessNative.EnumerateProcesses();
        var live = new List<LiveProcess>(processes.Count);

        foreach (var process in processes)
        {
            live.Add(new LiveProcess
            {
                Id = process.Id,
                Name = process.Name,
                Path = process.Path,
                SessionId = process.SessionId,
                ParentId = process.ParentId,
                StartTimeUtc = process.StartTimeUtc,
                WorkingSetBytes = process.WorkingSetBytes,
                Classification = Classify(process, profile, suspendedIds)
            });
        }

        return live
            .OrderBy(p => p.Classification)
            .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public ProcessClassification Classify(
        NativeProcessInfo process,
        OptimizerProfile profile,
        IReadOnlySet<int> suspendedIds)
    {
        if (suspendedIds.Contains(process.Id))
        {
            return ProcessClassification.Suspended;
        }

        if (ProtectedProcessCatalog.IsProtected(process.Id, process.Name, process.Path, process.SessionId))
        {
            return ProcessClassification.Protected;
        }

        if (ProfileStore.IsListed(profile.Games, process.Name, process.Path))
        {
            return ProcessClassification.Game;
        }

        if (ProfileStore.IsListed(profile.Allowlist, process.Name, process.Path))
        {
            return ProcessClassification.Allowed;
        }

        if (IsUnderAllowlistInstallFolder(process.Path, profile))
        {
            return ProcessClassification.Allowed;
        }

        return ProcessClassification.Background;
    }

    public bool ShouldSuspend(
        NativeProcessInfo process,
        OptimizerProfile profile,
        IReadOnlySet<int>? visibleWindowPids = null,
        IReadOnlyList<NativeProcessInfo>? allProcesses = null)
    {
        var classification = Classify(process, profile, new HashSet<int>());
        if (classification != ProcessClassification.Background)
        {
            return false;
        }

        // Windowed apps often install mouse hooks. Suspending them can freeze the cursor.
        if (visibleWindowPids is not null && visibleWindowPids.Contains(process.Id))
        {
            return false;
        }

        if (process.Name.Contains("Launcher", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (MustKeepRunning(process.Name, process.Path))
        {
            return false;
        }

        if (IsUnderGameInstallFolder(process.Path, profile))
        {
            return false;
        }

        if (allProcesses is not null && GameCompanionFinder.IsCompanion(process, profile, allProcesses))
        {
            return false;
        }

        if (allProcesses is not null && HasAllowedOrGameAncestor(process, profile, allProcesses))
        {
            return false;
        }

        return true;
    }

    public bool IsBackgroundCpuTarget(NativeProcessInfo process, OptimizerProfile profile)
    {
        if (process.Id == Environment.ProcessId || IsGameCpuTarget(process, profile))
        {
            return false;
        }

        if (ProfileStore.IsListed(profile.Allowlist, process.Name, process.Path))
        {
            return true;
        }

        if (ProtectedProcessCatalog.IsProtected(process.Id, process.Name, process.Path, process.SessionId))
        {
            return false;
        }

        return MustKeepRunning(process.Name, process.Path);
    }

    public bool IsGameCpuTarget(NativeProcessInfo process, OptimizerProfile profile)
    {
        if (process.Id == Environment.ProcessId)
        {
            return false;
        }

        if (ProfileStore.IsListed(profile.Games, process.Name, process.Path))
        {
            return true;
        }

        if (process.Name.Contains("Launcher", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return IsUnderGameInstallFolder(process.Path, profile);
    }

    private bool HasAllowedOrGameAncestor(
        NativeProcessInfo process,
        OptimizerProfile profile,
        IReadOnlyList<NativeProcessInfo> allProcesses)
    {
        var seen = new HashSet<int>();
        var parentId = process.ParentId;
        while (parentId != 0 && seen.Add(parentId))
        {
            var parent = allProcesses.FirstOrDefault(candidate => candidate.Id == parentId);
            if (parent is null)
            {
                return false;
            }

            var parentClass = Classify(parent, profile, new HashSet<int>());
            if (parentClass is ProcessClassification.Allowed or ProcessClassification.Game)
            {
                return true;
            }

            // Stop at Windows/session processes so every desktop app is not treated as a helper.
            if (parentClass == ProcessClassification.Protected)
            {
                return false;
            }

            parentId = parent.ParentId;
        }

        return false;
    }

    private static bool MustKeepRunning(string name, string? path)
    {
        var exeName = ProtectedProcessCatalog.NormalizeName(name);
        if (exeName.Equals("audiodg.exe", StringComparison.OrdinalIgnoreCase) ||
            IsInputDeviceProcess(exeName, path) ||
            IsGameRuntimeProcess(exeName, path))
        {
            return true;
        }

        return false;
    }

    private static bool IsGameRuntimeProcess(string exeName, string? path)
    {
        if (exeName.StartsWith("EasyAntiCheat", StringComparison.OrdinalIgnoreCase) ||
            exeName.StartsWith("BEService", StringComparison.OrdinalIgnoreCase) ||
            exeName.StartsWith("BattlEye", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("CrashHandler.exe", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("nvcontainer.exe", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("NVDisplay.Container.exe", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("NVIDIA Share.exe", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("nvsphelper64.exe", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("MSIAfterburner.exe", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("RTSS.exe", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("EncoderServer.exe", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("RTSSHooksLoader64.exe", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("WmiPrvSE.exe", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        return path.Contains(@"\EasyAntiCheat", StringComparison.OrdinalIgnoreCase) ||
               path.Contains(@"\BattlEye\", StringComparison.OrdinalIgnoreCase) ||
               path.Contains(@"\NVIDIA Corporation\", StringComparison.OrdinalIgnoreCase) ||
               path.Contains(@"\MSI Afterburner\", StringComparison.OrdinalIgnoreCase) ||
               path.Contains(@"\RivaTuner\", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsInputDeviceProcess(string exeName, string? path)
    {
        if (exeName.Equals("ctfmon.exe", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("TextInputHost.exe", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("TabTip.exe", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("WindowsCamera.exe", StringComparison.OrdinalIgnoreCase) ||
            exeName.StartsWith("GameInput", StringComparison.OrdinalIgnoreCase) ||
            exeName.StartsWith("SteelSeries", StringComparison.OrdinalIgnoreCase) ||
            exeName.StartsWith("PowerToys", StringComparison.OrdinalIgnoreCase) ||
            exeName.StartsWith("lghub", StringComparison.OrdinalIgnoreCase) ||
            exeName.StartsWith("logi", StringComparison.OrdinalIgnoreCase) ||
            exeName.StartsWith("Razer", StringComparison.OrdinalIgnoreCase) ||
            exeName.StartsWith("iCUE", StringComparison.OrdinalIgnoreCase) ||
            exeName.StartsWith("Corsair", StringComparison.OrdinalIgnoreCase) ||
            exeName.StartsWith("Tobii", StringComparison.OrdinalIgnoreCase) ||
            exeName.StartsWith("EyeX", StringComparison.OrdinalIgnoreCase) ||
            exeName.Contains("EyeTracker", StringComparison.OrdinalIgnoreCase) ||
            exeName.Contains("IS5LEYETRACKER", StringComparison.OrdinalIgnoreCase) ||
            exeName.Contains("Camera", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("NVIDIA Overlay.exe", StringComparison.OrdinalIgnoreCase) ||
            exeName.StartsWith("GameBar", StringComparison.OrdinalIgnoreCase) ||
            exeName.StartsWith("Overwolf", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("sihost.exe", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("ShellHost.exe", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("RuntimeBroker.exe", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("taskhostw.exe", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("XboxService.exe", StringComparison.OrdinalIgnoreCase) ||
            exeName.StartsWith("Armoury", StringComparison.OrdinalIgnoreCase) ||
            exeName.StartsWith("asus", StringComparison.OrdinalIgnoreCase) ||
            exeName.StartsWith("Aac", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        return path.Contains(@"\SteelSeries\", StringComparison.OrdinalIgnoreCase) ||
               path.Contains(@"\PowerToys\", StringComparison.OrdinalIgnoreCase) ||
               path.Contains(@"\LGHUB\", StringComparison.OrdinalIgnoreCase) ||
               path.Contains(@"\Logitech\", StringComparison.OrdinalIgnoreCase) ||
               path.Contains(@"\Razer\", StringComparison.OrdinalIgnoreCase) ||
               path.Contains(@"\Corsair\", StringComparison.OrdinalIgnoreCase) ||
               path.Contains(@"\Tobii\", StringComparison.OrdinalIgnoreCase) ||
               path.Contains(@"\Windows Camera\", StringComparison.OrdinalIgnoreCase) ||
               path.Contains(@"\ASUS\", StringComparison.OrdinalIgnoreCase) ||
               path.Contains(@"\XboxService\", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsUnderAllowlistInstallFolder(string? processPath, OptimizerProfile profile)
    {
        if (string.IsNullOrWhiteSpace(processPath))
        {
            return false;
        }

        foreach (var entry in profile.Allowlist)
        {
            var folder = string.IsNullOrWhiteSpace(entry.FullPath) ? null : Path.GetDirectoryName(entry.FullPath);
            if (!string.IsNullOrWhiteSpace(folder) &&
                !IsSharedFolder(folder) &&
                processPath.StartsWith(folder, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsUnderGameInstallFolder(string? processPath, OptimizerProfile profile)
    {
        if (string.IsNullOrWhiteSpace(processPath))
        {
            return false;
        }

        foreach (var entry in profile.Games)
        {
            var root = GetGameRoot(entry.FullPath);
            if (!string.IsNullOrWhiteSpace(root) &&
                processPath.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsSharedFolder(string folder)
    {
        var name = Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        return name.Equals("Temp", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("AppData", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("Local", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("Roaming", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("Users", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("Program Files", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("Program Files (x86)", StringComparison.OrdinalIgnoreCase);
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
