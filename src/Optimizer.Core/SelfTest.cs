using System.Diagnostics;
using Optimizer.Core.Models;
using Optimizer.Native;

namespace Optimizer.Core;

public static class SelfTest
{
    public static int Run(string logPath)
    {
        var lines = new List<string>();
        var failed = 0;

        void Check(string name, bool condition, string detail)
        {
            var status = condition ? "PASS" : "FAIL";
            if (!condition) failed++;
            lines.Add($"{status}: {name} — {detail}");
        }

        try
        {
            PrivilegeHelper.TryEnableDebugPrivilege();
            PrivilegeHelper.TryEnableMemoryPrivileges();

            var tempRoot = Path.Combine(Path.GetTempPath(), "OptimizerSelfTest-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
            var profilePath = Path.Combine(tempRoot, "profile.json");
            var snapshotPath = Path.Combine(tempRoot, "snapshot.json");

            var store = new ProfileStore(profilePath);
            var profile = new OptimizerProfile();
            profile.Allowlist.Add(AllowlistEntry.FromProcess("Discord.exe", null));
            profile.Games.Add(AllowlistEntry.FromProcess("notepad.exe", null));
            profile.Settings.AutoBoost = true;
            store.Save(profile);
            var loaded = store.Load();
            Check("profile-roundtrip", loaded.Allowlist.Count == 1 && loaded.Games.Count == 1, "Allowlist and games persist to JSON.");
            loaded.Settings.StartWithWindows = true;
            store.Save(loaded);
            Check("startup-setting", store.Load().Settings.StartWithWindows, "Start with Windows persists in the profile.");
            loaded.Settings.IsolateBackgroundCores = true;
            loaded.Settings.DisableCoreParking = true;
            loaded.Settings.UseHighTimerResolution = true;
            loaded.Settings.KeepGameInRam = true;
            loaded.Settings.RetrimSuspended = true;
            loaded.Settings.PreferHighPerformanceGpu = true;
            loaded.Settings.NvidiaMaxPerformance = true;
            loaded.Settings.DisableFullscreenOptimizations = true;
            store.Save(loaded);
            var fpsSettings = store.Load().Settings;
            Check("fps-settings-roundtrip",
                fpsSettings.IsolateBackgroundCores && fpsSettings.DisableCoreParking && fpsSettings.UseHighTimerResolution &&
                fpsSettings.KeepGameInRam && fpsSettings.RetrimSuspended && fpsSettings.PreferHighPerformanceGpu &&
                fpsSettings.NvidiaMaxPerformance && fpsSettings.DisableFullscreenOptimizations,
                "The optional Game Mode FPS settings persist to JSON.");
            var fakeGame = Path.Combine(tempRoot, "FpsGame.exe");
            File.WriteAllText(fakeGame, "fps");
            var gpuApplied = GpuPreferenceNative.TryPreferHighPerformance(fakeGame, out var previousGpu, out var hadGpu, out var gpuError);
            using (var gpuKey = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(GpuPreferenceNative.KeyPath))
            {
                var gpuValue = gpuKey?.GetValue(fakeGame) as string;
                Check("gpu-preference-apply", gpuApplied && gpuValue == GpuPreferenceNative.HighPerformanceValue, gpuError ?? "High-performance GPU preference was written.");
            }

            GpuPreferenceNative.Restore(fakeGame, previousGpu, hadGpu);
            using (var gpuKey = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(GpuPreferenceNative.KeyPath))
            {
                var restoredGpu = gpuKey?.GetValue(fakeGame) as string;
                Check("gpu-preference-restore", restoredGpu == previousGpu, "GPU preference was restored.");
            }

            var fullscreenApplied = FullscreenCompatNative.TryDisableOptimizations(fakeGame, out var previousLayers, out var hadLayers, out var layersError);
            using (var layersKey = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(FullscreenCompatNative.KeyPath))
            {
                var layersValue = layersKey?.GetValue(fakeGame) as string;
                Check("fullscreen-compat-apply", fullscreenApplied && layersValue is not null && layersValue.Contains(FullscreenCompatNative.DisableFlag),
                    layersError ?? "Fullscreen optimizations were disabled.");
            }

            FullscreenCompatNative.Restore(fakeGame, previousLayers, hadLayers);
            using (var layersKey = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(FullscreenCompatNative.KeyPath))
            {
                var restoredLayers = layersKey?.GetValue(fakeGame) as string;
                Check("fullscreen-compat-restore", restoredLayers == previousLayers, "Fullscreen compatibility flags were restored.");
            }

            var timerApplied = TimerNative.TryRequestOneMillisecond(out _, out var timerError);
            TimerNative.Release();
            Check("timer-resolution", timerApplied, timerError ?? "1 ms timer resolution can be requested and released.");
            Check("update-version-parse", AppVersion.TryParse("v1.2.0", out var parsedUpdate) && parsedUpdate == new Version(1, 2, 0),
                "GitHub release tags parse into versions.");
            Check("update-version-newer", AppVersion.IsNewer(new Version(1, 2, 0), new Version(1, 1, 0)) &&
                                         !AppVersion.IsNewer(new Version(1, 1, 0), new Version(1, 1, 0)),
                "Only a higher GitHub release counts as an update.");

            var evenFrames = Enumerable.Range(0, 61).Select(i => i * (1000.0 / 60.0)).ToArray();
            var evenStats = FrameStatistics.Compute(evenFrames);
            Check("frame-average-fps", evenStats.Available && Math.Abs(evenStats.AverageFps - 60) < 0.2 && evenStats.StutterCount == 0,
                evenStats.Available ? $"Average FPS {evenStats.AverageFps:0.00}, stutters {evenStats.StutterCount}." : "Even frame times produced no stats.");
            var stutterFrames = evenFrames.ToArray();
            stutterFrames[30] = stutterFrames[29] + 50;
            for (var i = 31; i < stutterFrames.Length; i++)
            {
                stutterFrames[i] = stutterFrames[i - 1] + (1000.0 / 60.0);
            }

            var stutterStats = FrameStatistics.Compute(stutterFrames);
            Check("frame-stutter", stutterStats.Available && stutterStats.StutterCount >= 1 && stutterStats.Low1PercentFps < stutterStats.AverageFps,
                stutterStats.Available
                    ? $"Stutters {stutterStats.StutterCount}, 1% low {stutterStats.Low1PercentFps:0.00}, average {stutterStats.AverageFps:0.00}."
                    : "Stutter frame times produced no stats.");
            Check("frame-unavailable", !FrameStatistics.Compute([0, 16]).Available, "Too few frames report FPS as unavailable.");
            using (var processorTimes = new ProcessorTimesNative())
            {
                var usage = new byte[64];
                var first = processorTimes.TrySample(usage);
                Thread.Sleep(200);
                var second = processorTimes.TrySample(usage);
                Check("cpu-core-sample", first && second && processorTimes.ProcessorCount == Environment.ProcessorCount,
                    second ? $"Sampled {processorTimes.ProcessorCount} logical processors." : "Per-processor CPU times were unavailable.");
            }
            var benchmarkPath = Path.Combine(tempRoot, "benchmarks.json");
            var benchmarkStore = new BenchmarkStore(benchmarkPath);
            benchmarkStore.Save(new BenchmarkComparison
            {
                GameName = "Star Citizen",
                Off = new BenchmarkRun { Mode = "Off", FpsAvailable = true, AverageFps = 40 },
                On = new BenchmarkRun { Mode = "On", FpsAvailable = true, AverageFps = 48 }
            });
            var savedBenchmarks = benchmarkStore.Load();
            Check("benchmark-store", savedBenchmarks.Count == 1 && savedBenchmarks[0].On.AverageFps == 48,
                "Benchmark comparisons persist to JSON.");
            loaded.Settings.PhysicalCoresOnly = true;
            loaded.Games[0].PhysicalCoresOnly = false;
            loaded.Games[0].OneCcdOnly = true;
            store.Save(loaded);
            var overridden = store.Load();
            var resolved = GameCpuPolicy.Resolve(overridden, overridden.Games[0]);
            Check("game-cpu-override", overridden.Games[0].PhysicalCoresOnly == false && overridden.Games[0].OneCcdOnly == true &&
                                      !resolved.PhysicalCoresOnly && resolved.OneCcdOnly,
                "A game can override the general physical-cores and CCD settings.");
            var inherited = GameCpuPolicy.Resolve(overridden, new AllowlistEntry { ExeName = "OtherGame.exe" });
            Check("game-cpu-inherit", inherited.PhysicalCoresOnly && !inherited.OneCcdOnly,
                "A game without overrides uses the general CPU settings.");

            Check("protected-csrss", ProtectedProcessCatalog.IsProtected(100, "csrss.exe", @"C:\Windows\System32\csrss.exe", 1), "csrss stays protected.");
            Check("protected-svchost", ProtectedProcessCatalog.IsProtected(200, "svchost.exe", @"C:\Windows\System32\svchost.exe", 0), "svchost stays protected.");
            Check("windows-search-not-locked", !ProtectedProcessCatalog.IsProtected(300, "SearchIndexer.exe", @"C:\Windows\System32\SearchIndexer.exe", 0), "Windows Search is not treated as boot-critical.");
            Check("gameinput-not-locked", !ProtectedProcessCatalog.IsProtected(400, "GameInputRawInputProxy.exe", @"C:\Program Files\Microsoft GameInput\x64\GameInputRawInputProxy.exe", 1), "GameInput is not treated as boot-critical.");
            Check("protected-unknown-path", ProtectedProcessCatalog.IsProtected(500, "MysteryHelper.exe", null, 1), "Processes with an unreadable path stay protected.");
            Check("sunshine-not-locked", !ProtectedProcessCatalog.IsProtected(600, "sunshine.exe", @"C:\Program Files\Sunshine\sunshine.exe", 1), "Sunshine is not treated as boot-critical.");
            Check("afterburner-not-locked", !ProtectedProcessCatalog.IsProtected(700, "MSIAfterburner.exe", @"C:\Program Files (x86)\MSI Afterburner\MSIAfterburner.exe", 1), "MSI Afterburner is not treated as boot-critical.");
            Check("asus-not-locked", !ProtectedProcessCatalog.IsProtected(710, "ArmouryCrate.exe", @"C:\Program Files\ASUS\Armoury Crate\ArmouryCrate.exe", 1), "ASUS utilities are not treated as boot-critical.");
            Check("input-host-not-locked", !ProtectedProcessCatalog.IsProtected(720, "TextInputHost.exe", @"C:\Windows\SystemApps\MicrosoftWindows.Client.CBS_cw5n1h2txyewy\TextInputHost.exe", 1), "Text input helpers are not treated as boot-critical.");
            var inspector = new ProcessInspector();
            var launcher = new Optimizer.Native.NativeProcessInfo { Id = 800, Name = "RSI Launcher.exe", Path = @"E:\Star Citizen\RSI Launcher.exe", SessionId = 1 };
            Check("skip-launcher", !inspector.ShouldSuspend(launcher, new OptimizerProfile()), "Launchers stay running.");
            var audio = new Optimizer.Native.NativeProcessInfo { Id = 810, Name = "audiodg.exe", Path = @"C:\Windows\System32\audiodg.exe", SessionId = 0 };
            Check("keep-audiodg", !inspector.ShouldSuspend(audio, new OptimizerProfile()), "Windows audio stays running.");
            var textInput = new Optimizer.Native.NativeProcessInfo { Id = 820, Name = "TextInputHost.exe", Path = @"C:\Windows\SystemApps\MicrosoftWindows.Client.CBS_cw5n1h2txyewy\TextInputHost.exe", SessionId = 1 };
            Check("keep-text-input", !inspector.ShouldSuspend(textInput, new OptimizerProfile()), "Keyboard input helpers stay running.");
            var steelSeries = new Optimizer.Native.NativeProcessInfo { Id = 830, Name = "SteelSeriesEngine.exe", Path = @"C:\Program Files\SteelSeries\GG\apps\engine\SteelSeriesEngine.exe", SessionId = 1 };
            Check("keep-steelseries", !inspector.ShouldSuspend(steelSeries, new OptimizerProfile()), "SteelSeries keyboard software stays running.");
            var powerToys = new Optimizer.Native.NativeProcessInfo { Id = 840, Name = "PowerToys.KeyboardManagerEngine.exe", Path = @"C:\Program Files\PowerToys\KeyboardManagerEngine\PowerToys.KeyboardManagerEngine.exe", SessionId = 1 };
            Check("keep-powertoys-keyboard", !inspector.ShouldSuspend(powerToys, new OptimizerProfile()), "PowerToys Keyboard Manager stays running.");
            var tobiiRuntime = new Optimizer.Native.NativeProcessInfo { Id = 850, Name = "platform_runtime_IS5LEYETRACKER5_service.exe", Path = @"C:\Program Files\Tobii\Tobii.EyeTracker5.Offline.Installer_4.183.0.30025\Platform\platform_runtime_IS5LEYETRACKER5_service.exe", SessionId = 0 };
            Check("keep-tobii-runtime", !inspector.ShouldSuspend(tobiiRuntime, new OptimizerProfile()), "Tobii eye tracker runtime stays running.");
            var camera = new Optimizer.Native.NativeProcessInfo { Id = 860, Name = "WindowsCamera.exe", Path = @"C:\Program Files\WindowsApps\Microsoft.WindowsCamera\WindowsCamera.exe", SessionId = 1 };
            Check("keep-camera", !inspector.ShouldSuspend(camera, new OptimizerProfile()), "Camera apps stay running.");
            var overlay = new Optimizer.Native.NativeProcessInfo { Id = 870, Name = "NVIDIA Overlay.exe", Path = @"C:\Program Files\NVIDIA Corporation\NVIDIA app\CEF\NVIDIA Overlay.exe", SessionId = 1 };
            Check("keep-nvidia-overlay", !inspector.ShouldSuspend(overlay, new OptimizerProfile()), "NVIDIA Overlay stays running so keyboard hooks are not frozen.");
            var sihost = new Optimizer.Native.NativeProcessInfo { Id = 880, Name = "sihost.exe", Path = @"C:\Windows\System32\sihost.exe", SessionId = 1 };
            Check("keep-sihost", !inspector.ShouldSuspend(sihost, new OptimizerProfile()), "Shell input host stays running.");
            var xbox = new Optimizer.Native.NativeProcessInfo { Id = 890, Name = "XboxService.exe", Path = @"C:\Program Files\XboxService\x64\XboxService.exe", SessionId = 1 };
            Check("keep-xbox-input", !inspector.ShouldSuspend(xbox, new OptimizerProfile()), "Xbox input service stays running.");
            var armoury = new Optimizer.Native.NativeProcessInfo { Id = 900, Name = "asus_framework.exe", Path = @"C:\Program Files (x86)\ASUS\ArmouryDevice\asus_framework.exe", SessionId = 1 };
            Check("keep-asus-hotkeys", !inspector.ShouldSuspend(armoury, new OptimizerProfile()), "ASUS hotkey helpers stay running.");
            var cursorProfile = new OptimizerProfile();
            cursorProfile.Allowlist.Add(AllowlistEntry.FromPath(@"C:\Users\joeng\AppData\Local\Programs\cursor\Cursor.exe"));
            var cursor = new Optimizer.Native.NativeProcessInfo { Id = 10, Name = "Cursor.exe", Path = @"C:\Users\joeng\AppData\Local\Programs\cursor\Cursor.exe", SessionId = 1, ParentId = 1 };
            var node = new Optimizer.Native.NativeProcessInfo { Id = 11, Name = "node.exe", Path = @"C:\Users\joeng\AppData\Local\Programs\cursor\resources\app\node.exe", SessionId = 1, ParentId = 10 };
            var nested = new Optimizer.Native.NativeProcessInfo { Id = 12, Name = "node.exe", Path = @"C:\Program Files\nodejs\node.exe", SessionId = 1, ParentId = 11 };
            var tree = new[] { cursor, node, nested };
            Check("keep-cursor-node", !inspector.ShouldSuspend(node, cursorProfile, null, tree), "Cursor helper processes stay running.");
            Check("keep-cursor-nested-node", !inspector.ShouldSuspend(nested, cursorProfile, null, tree), "Nested Cursor helpers stay running.");
            var companionProfile = new OptimizerProfile();
            companionProfile.Games.Add(AllowlistEntry.FromPath(@"E:\Star Citizen\StarCitizen\LIVE\Bin64\StarCitizen.exe"));
            var game = new Optimizer.Native.NativeProcessInfo { Id = 40, Name = "StarCitizen.exe", Path = @"E:\Star Citizen\StarCitizen\LIVE\Bin64\StarCitizen.exe", SessionId = 1, ParentId = 41 };
            var launcherProcess = new Optimizer.Native.NativeProcessInfo { Id = 41, Name = "StarCitizen_Launcher.exe", Path = @"E:\Star Citizen\StarCitizen\LIVE\StarCitizen_Launcher.exe", SessionId = 1, ParentId = 1 };
            var crashHandler = new Optimizer.Native.NativeProcessInfo { Id = 42, Name = "CrashHandler.exe", Path = @"E:\Star Citizen\StarCitizen\LIVE\Tools\Public\CrashHandler.exe", SessionId = 1, ParentId = 40 };
            var shaderHelper = new Optimizer.Native.NativeProcessInfo { Id = 43, Name = "ShaderCompileWorker.exe", Path = @"C:\Users\joeng\AppData\Local\Temp\ShaderCompileWorker.exe", SessionId = 1, ParentId = 40 };
            var gameTree = new[] { game, launcherProcess, crashHandler, shaderHelper };
            Check("keep-game-child", !inspector.ShouldSuspend(shaderHelper, companionProfile, null, gameTree), "Processes started by a listed game stay running.");
            var companions = GameCompanionFinder.Find(companionProfile, gameTree);
            Check("detect-game-companions", companions.Any(companion => companion.ExeName.Equals("ShaderCompileWorker.exe", StringComparison.OrdinalIgnoreCase)),
                "Game-started processes are offered for the allowlist.");
            var nvidia = new Optimizer.Native.NativeProcessInfo { Id = 44, Name = "nvcontainer.exe", Path = @"C:\Program Files\NVIDIA Corporation\NvContainer\nvcontainer.exe", SessionId = 1 };
            Check("keep-nvcontainer", !inspector.ShouldSuspend(nvidia, new OptimizerProfile()), "NVIDIA container stays running so the game does not hang.");
            var afterburnerProcess = new Optimizer.Native.NativeProcessInfo { Id = 45, Name = "MSIAfterburner.exe", Path = @"C:\Program Files (x86)\MSI Afterburner\MSIAfterburner.exe", SessionId = 1 };
            Check("keep-afterburner", !inspector.ShouldSuspend(afterburnerProcess, new OptimizerProfile()), "MSI Afterburner stays running so overlay hooks are not frozen.");
            var eac = new Optimizer.Native.NativeProcessInfo { Id = 46, Name = "EasyAntiCheat_EOS.exe", Path = @"C:\Program Files (x86)\EasyAntiCheat_EOS\EasyAntiCheat_EOS.exe", SessionId = 1 };
            Check("keep-eac", !inspector.ShouldSuspend(eac, new OptimizerProfile()), "Easy Anti-Cheat stays running.");

            using (var metrics = new SystemMetricsNative())
            {
                var sample = metrics.Sample();
                Thread.Sleep(250);
                sample = metrics.Sample();
                Check("ram-metrics", sample.TotalMemoryBytes > 0 && sample.AvailableMemoryBytes > 0,
                    $"RAM available {sample.AvailableMemoryBytes / (1024 * 1024)} MB of {sample.TotalMemoryBytes / (1024 * 1024)} MB.");
                Check("vram-metrics", sample.DedicatedVideoTotalBytes > 0,
                    $"VRAM used {sample.DedicatedVideoUsedBytes / (1024 * 1024)} MB of {sample.DedicatedVideoTotalBytes / (1024 * 1024)} MB on {sample.GpuName}.");
            }

            var topology = CpuTopologyNative.Read();
            Check("cpu-topology", topology.PhysicalCoreCount > 0 && topology.LogicalProcessorCount > 0 && topology.AllProcessorsMask != 0,
                $"{topology.PhysicalCoreCount} physical cores, {topology.LogicalProcessorCount} logical processors, {topology.CacheGroupCount} cache groups.");
            if (Environment.ProcessorCount == 24)
            {
                Check("cpu-topology-smt", topology.PhysicalCoreCount == 12 && topology.HasSmt,
                    $"This PC reports {topology.PhysicalCoreCount} cores and SMT={(topology.HasSmt ? "on" : "off")}.");
                Check("cpu-topology-ccd", topology.CacheGroupCount == 2 && (topology.OneCcdMask == 0xFFF || topology.OneCcdMask == 0xFFF000),
                    $"One CCD mask is 0x{topology.OneCcdMask:X} across {topology.CacheGroupCount} dies.");
            }

            using var dummy = StartDummy(tempRoot);
            Check("dummy-started", dummy is not null && !dummy.HasExited, dummy is null ? "Could not start dummy process." : $"Dummy PID {dummy.Id}");
            if (dummy is null)
            {
                Write(logPath, lines, failed);
                return 1;
            }

            dummy.Refresh();
            Check("suspend-dummy", ProcessNative.TrySuspend(dummy.Id, out var suspendError), suspendError ?? "Suspended dummy process.");
            Thread.Sleep(400);
            dummy.Refresh();
            Check("dummy-still-alive", !dummy.HasExited, "Suspended process stays in memory.");
            Check("resume-dummy", ProcessNative.TryResume(dummy.Id, out var resumeError), resumeError ?? "Resumed dummy process.");
            Check("trim-dummy", MemoryNative.TryEmptyWorkingSet(dummy.Id, out var trimError), trimError ?? "Trimmed dummy working set.");
            Thread.Sleep(200);
            dummy.Refresh();
            Check("dummy-alive-after-trim", !dummy.HasExited, "Dummy process stays alive after RAM trim.");
            Check("dummy-affinity-read", ProcessNative.TryGetAffinityMask(dummy.Id, out var originalMask), $"Original dummy affinity 0x{originalMask:X}.");
            var physicalMask = topology.BuildGameMask(physicalCoresOnly: true, oneCcd: false);
            if (physicalMask != 0 && physicalMask != originalMask)
            {
                Check("dummy-affinity-set", ProcessNative.TrySetAffinityMask(dummy.Id, physicalMask, out var affinityError), affinityError ?? $"Limited dummy to 0x{physicalMask:X}.");
                Check("dummy-affinity-applied", ProcessNative.TryGetAffinityMask(dummy.Id, out var limitedMask) && limitedMask == physicalMask,
                    $"Dummy affinity is 0x{limitedMask:X}.");
                Check("dummy-affinity-restore", ProcessNative.TrySetAffinityMask(dummy.Id, originalMask, out var restoreAffinityError), restoreAffinityError ?? "Restored dummy affinity.");
            var memoryApplied = GameMemoryNative.TryKeepWorkingSet(dummy.Id, out var previousMemory, out var memoryError);
            var memoryRestored = GameMemoryNative.TryRestoreMemoryPriority(dummy.Id, previousMemory, out var memoryRestoreError);
            Check("game-memory-priority", memoryApplied && memoryRestored, memoryApplied ? memoryRestoreError ?? "Game memory priority can be raised and restored." : memoryError ?? "Could not keep the dummy working set.");
            }
            else
            {
                Check("dummy-affinity-set", true, "Physical-core mask matches the current processor mask.");
            }

            var launcherInfo = new NativeProcessInfo { Id = 801, Name = "OptimizerLauncher.exe", Path = Path.Combine(tempRoot, "OptimizerLauncher.exe"), SessionId = 1 };
            var gameProfile = new OptimizerProfile();
            gameProfile.Games.Add(AllowlistEntry.FromProcess("OptimizerDummy.exe", Path.Combine(tempRoot, "OptimizerDummy.exe")));
            Check("cpu-target-launcher", inspector.IsGameCpuTarget(launcherInfo, gameProfile), "Launcher-named processes are included in the Game Mode CPU apply set.");

            var snapshots = new SnapshotStore(snapshotPath);
            var profiles = new ProfileStore(profilePath);
            var historyPath = Path.Combine(tempRoot, "history.json");
            var history = new SessionHistoryStore(historyPath);
            using var engine = new OptimizationEngine(profiles, snapshots, history) { EnableSafetyWatchdog = false };

            var isolated = engine.Profile;
            isolated.Allowlist.Clear();
            isolated.Games.Clear();
            isolated.Settings.PauseSearch = false;
            isolated.Settings.PauseSysMain = false;
            isolated.Settings.AutoBoost = false;
            isolated.Settings.IsolateBackgroundCores = false;
            isolated.Settings.DisableCoreParking = false;
            isolated.Settings.UseHighTimerResolution = false;
            isolated.Settings.KeepGameInRam = false;
            isolated.Settings.RetrimSuspended = false;
            isolated.Settings.PreferHighPerformanceGpu = false;
            isolated.Settings.NvidiaMaxPerformance = false;
            isolated.Settings.DisableFullscreenOptimizations = false;

            var currentName = Path.GetFileName(Environment.ProcessPath) ?? "Optimizer.exe";
            foreach (var process in ProcessNative.EnumerateProcesses())
            {
                if (process.Id == dummy.Id ||
                    process.Id == Environment.ProcessId ||
                    process.Name.Equals("OptimizerDummy.exe", StringComparison.OrdinalIgnoreCase) ||
                    process.Name.Equals(currentName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                isolated.Allowlist.Add(AllowlistEntry.FromProcess(process.Name, process.Path));
            }

            isolated.Allowlist.Add(AllowlistEntry.FromProcess("Optimizer.exe", Environment.ProcessPath));
            engine.SaveProfile(isolated);

            var boost = engine.Boost();
            Check("engine-boost", boost.Success, boost.Message);
            Thread.Sleep(500);
            dummy.Refresh();
            var suspended = engine.SuspendedIds.Contains(dummy.Id);
            Check("engine-suspended-dummy", suspended, suspended ? "Engine suspended the non-allowlisted dummy." : "Dummy was not suspended. " + string.Join(" | ", boost.Notes.Take(8)));
            Check("snapshot-written", snapshots.Exists, "Boost snapshot is on disk for crash recovery.");

            var restore = engine.Restore();
            Check("engine-restore", restore.Success, restore.Message);
            Thread.Sleep(300);
            dummy.Refresh();
            Check("dummy-resumed", !dummy.HasExited, "Dummy process is still running after restore.");
            Check("snapshot-cleared", !snapshots.Exists, "Snapshot is cleared after restore.");
            Check("engine-idle", !engine.IsBoosted, "Engine left Game Mode.");
            var sessions = history.Load();
            var savedDummy = sessions.SelectMany(session => session.Suspended)
                .Any(record => record.Name.Equals("OptimizerDummy.exe", StringComparison.OrdinalIgnoreCase));
            Check("session-history", sessions.Count == 1 && savedDummy && sessions[0].EndedUtc is not null,
                savedDummy ? "Suspended dummy was saved to session history." : "Session history did not keep the suspended dummy.");
            var dummyRecord = sessions.SelectMany(session => session.Suspended)
                .FirstOrDefault(record => record.Name.Equals("OptimizerDummy.exe", StringComparison.OrdinalIgnoreCase));
            if (dummyRecord is not null)
            {
                ProcessIdentity.Enrich(dummyRecord);
            }

            Check("process-identity", dummyRecord is not null && !string.IsNullOrWhiteSpace(dummyRecord.Path) && !string.IsNullOrWhiteSpace(dummyRecord.WhatItIs),
                dummyRecord is null ? "Dummy history record was missing." : $"{dummyRecord.WhatItIs} @ {dummyRecord.Location}");

            var liveGameRunning = Process.GetProcessesByName("StarCitizen").Length > 0 ||
                                  Process.GetProcessesByName("EasyAntiCheat_EOS").Length > 0;
            if (liveGameRunning)
            {
                Check("cpu-affinity-engine", true, "Skipped engine CPU boost because a game or anti-cheat process is running.");
            }
            else
            {
                using var launcherDummy = StartNamedDummy(tempRoot, "OptimizerLauncher.exe");
                isolated.Games.Clear();
                isolated.Games.Add(AllowlistEntry.FromPath(Path.Combine(tempRoot, "OptimizerDummy.exe")));
                isolated.Settings.PhysicalCoresOnly = true;
                isolated.Settings.OneCcdOnly = false;
                engine.SaveProfile(isolated);
                ProcessNative.TryGetAffinityMask(dummy.Id, out var beforeDummyMask);
                var cpuBoost = engine.Boost();
                Thread.Sleep(300);
                var dummyLimited = ProcessNative.TryGetAffinityMask(dummy.Id, out var boostedDummyMask) &&
                                   boostedDummyMask == topology.BuildGameMask(true, false);
                var launcherLimited = launcherDummy is not null &&
                                      ProcessNative.TryGetAffinityMask(launcherDummy.Id, out var boostedLauncherMask) &&
                                      boostedLauncherMask == topology.BuildGameMask(true, false);
                Check("cpu-affinity-engine", cpuBoost.Success && dummyLimited && launcherLimited,
                    cpuBoost.Success
                        ? $"Dummy limited={dummyLimited}, launcher limited={launcherLimited}."
                        : cpuBoost.Message);
                var cpuRestore = engine.Restore();
                Thread.Sleep(200);
                var dummyRestored = ProcessNative.TryGetAffinityMask(dummy.Id, out var restoredDummyMask) && restoredDummyMask == beforeDummyMask;
                Check("cpu-affinity-engine-restore", cpuRestore.Success && dummyRestored,
                    dummyRestored ? "Dummy affinity was restored after Idle." : "Dummy affinity was not restored.");

                var backgroundRoot = Path.Combine(Path.GetTempPath(), "OptimizerSelfTestBg-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(backgroundRoot);
                using var backgroundDummy = StartNamedDummy(backgroundRoot, "OptimizerBackground.exe");
                isolated.Allowlist.Add(AllowlistEntry.FromPath(Path.Combine(backgroundRoot, "OptimizerBackground.exe")));
                isolated.Settings.IsolateBackgroundCores = true;
                engine.SaveProfile(isolated);
                ProcessNative.TryGetAffinityMask(backgroundDummy?.Id ?? 0, out var beforeBackgroundMask);
                var isolateBoost = engine.Boost();
                Thread.Sleep(300);
                var backgroundMask = topology.AllProcessorsMask & ~topology.BuildGameMask(true, false);
                ProcessNative.TryGetAffinityMask(backgroundDummy?.Id ?? 0, out var isolatedMask);
                var backgroundIsolated = backgroundDummy is not null && isolatedMask == backgroundMask;
                Check("background-core-isolation", isolateBoost.Success && backgroundIsolated,
                    isolateBoost.Success
                        ? $"Background dummy isolated={backgroundIsolated}."
                        : isolateBoost.Message);
                var isolateRestore = engine.Restore();
                Thread.Sleep(200);
                var backgroundRestored = backgroundDummy is not null &&
                                         ProcessNative.TryGetAffinityMask(backgroundDummy.Id, out var restoredBackgroundMask) &&
                                         restoredBackgroundMask == beforeBackgroundMask;
                Check("background-core-isolation-restore", isolateRestore.Success && backgroundRestored,
                    backgroundRestored ? "Background dummy affinity was restored after Idle." : "Background dummy affinity was not restored.");
                try
                {
                    if (backgroundDummy is not null && !backgroundDummy.HasExited)
                    {
                        backgroundDummy.Kill(entireProcessTree: true);
                    }
                }
                catch
                {
                    // Background dummy cleanup is best-effort.
                }

                try { Directory.Delete(backgroundRoot, recursive: true); } catch { /* ignored */ }
                try
                {
                    if (launcherDummy is not null && !launcherDummy.HasExited)
                    {
                        launcherDummy.Kill(entireProcessTree: true);
                    }
                }
                catch
                {
                    // Launcher cleanup is best-effort.
                }
            }

            try
            {
                if (!dummy.HasExited)
                {
                    dummy.Kill(entireProcessTree: true);
                }
            }
            catch
            {
                // Dummy cleanup is best-effort.
            }

            try { Directory.Delete(tempRoot, recursive: true); } catch { /* ignored */ }
        }
        catch (Exception ex)
        {
            failed++;
            lines.Add("FAIL: unhandled — " + ex);
        }

        Write(logPath, lines, failed);
        return failed == 0 ? 0 : 1;
    }

    private static Process? StartDummy(string tempRoot) => StartNamedDummy(tempRoot, "OptimizerDummy.exe");

    private static Process? StartNamedDummy(string tempRoot, string fileName)
    {
        try
        {
            var dummyPath = Path.Combine(tempRoot, fileName);
            File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), dummyPath, overwrite: true);
            Process.Start(new ProcessStartInfo
            {
                FileName = dummyPath,
                Arguments = "-t 127.0.0.1",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });

            var processName = Path.GetFileNameWithoutExtension(fileName);
            for (var i = 0; i < 20; i++)
            {
                var match = Process.GetProcessesByName(processName).FirstOrDefault();
                if (match is not null)
                {
                    return match;
                }

                Thread.Sleep(100);
            }

            return null;
        }
        catch
        {
            return null;
        }
    }

    private static void Write(string logPath, List<string> lines, int failed)
    {
        lines.Add(failed == 0 ? "RESULT: PASS" : $"RESULT: FAIL ({failed})");
        Directory.CreateDirectory(Path.GetDirectoryName(logPath)!);
        File.WriteAllLines(logPath, lines);
    }
}
