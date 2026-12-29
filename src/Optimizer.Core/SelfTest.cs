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

    private static Process? StartDummy(string tempRoot)
    {
        try
        {
            var dummyPath = Path.Combine(tempRoot, "OptimizerDummy.exe");
            File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), dummyPath, overwrite: true);
            Process.Start(new ProcessStartInfo
            {
                FileName = dummyPath,
                Arguments = "-t 127.0.0.1",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });

            for (var i = 0; i < 20; i++)
            {
                var match = Process.GetProcessesByName("OptimizerDummy").FirstOrDefault();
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
