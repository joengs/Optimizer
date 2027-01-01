using System.Diagnostics;
using Optimizer.Core.Models;
using Optimizer.Native;

namespace Optimizer.Core;

public sealed class OptimizationEngine : IDisposable
{
    private readonly ProfileStore _profiles;
    private readonly SnapshotStore _snapshots;
    private readonly SessionHistoryStore _history;
    private readonly ProcessInspector _inspector = new();
    private readonly object _gate = new();
    private readonly System.Timers.Timer _guardTimer;
    private OptimizerProfile _profile;
    private BoostSnapshot? _active;
    private DateTime _lastRetrimUtc = DateTime.MinValue;
    private bool _disposed;

    public bool EnableSafetyWatchdog { get; set; } = true;
    public bool BenchmarkRunning { get; set; }

    public OptimizationEngine(ProfileStore? profiles = null, SnapshotStore? snapshots = null, SessionHistoryStore? history = null)
    {
        _profiles = profiles ?? new ProfileStore();
        _snapshots = snapshots ?? new SnapshotStore();
        _history = history ?? new SessionHistoryStore();
        _profile = _profiles.Load();
        _guardTimer = new System.Timers.Timer(3000) { AutoReset = true };
        _guardTimer.Elapsed += (_, _) => GuardNewProcesses();
        PrivilegeHelper.TryEnableDebugPrivilege();
        PrivilegeHelper.TryEnableMemoryPrivileges();
        ProcessPriorityNative.KeepCurrentProcessResponsive();
    }

    public event EventHandler? StateChanged;

    public bool IsBoosted
    {
        get
        {
            lock (_gate) return _active is not null;
        }
    }

    public string? ActiveGameName
    {
        get
        {
            lock (_gate) return _active?.ActiveGameName;
        }
    }

    public OptimizerProfile Profile
    {
        get
        {
            lock (_gate) return _profile;
        }
    }

    public IReadOnlySet<int> SuspendedIds
    {
        get
        {
            lock (_gate)
            {
                return _active?.Suspended.Select(s => s.Id).ToHashSet() ?? new HashSet<int>();
            }
        }
    }

    public IReadOnlyList<LiveProcess> GetSuspendedProcesses()
    {
        List<SuspendedProcessRecord> records;
        lock (_gate)
        {
            records = _active?.Suspended.ToList() ?? [];
        }

        if (records.Count == 0)
        {
            return [];
        }

        return records
            .Select(record => new LiveProcess
            {
                Id = record.Id,
                Name = record.Name,
                Path = record.Path,
                StartTimeUtc = record.StartTimeUtc,
                WorkingSetBytes = ProcessNative.TryGetWorkingSet(record.Id),
                Classification = ProcessClassification.Suspended
            })
            .OrderBy(process => process.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(process => process.Id)
            .ToList();
    }

    public void ReloadProfile()
    {
        lock (_gate)
        {
            _profile = _profiles.Load();
        }
    }

    public void SaveProfile(OptimizerProfile profile)
    {
        lock (_gate)
        {
            _profile = profile;
            _profiles.Save(profile);
            if (_active is not null)
            {
                ResumeNewlyAllowedLocked();
                ApplyGameCpuMasks(_active, _active.Notes);
                ApplyBackgroundCpuMasks(_active, _active.Notes);
                _snapshots.Save(_active);
            }
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public BoostResult RecoverIfNeeded()
    {
        var leftover = _snapshots.Load();
        if (leftover is null)
        {
            return new BoostResult { Success = true, Message = "No leftover boost session." };
        }

        lock (_gate)
        {
            _active = leftover;
            _history.SaveFromSnapshot(leftover);
        }

        var result = Restore();
        return new BoostResult
        {
            Success = result.Success,
            Message = result.Success
                ? "Recovered a previous Game Mode session and restored the PC."
                : result.Message,
            Notes = result.Notes
        };
    }

    public BoostResult Boost(AllowlistEntry? game = null)
    {
        BoostResult result;
        var notify = false;
        lock (_gate)
        {
            if (_active is not null)
            {
                return new BoostResult { Success = true, Message = "Game Mode is already on.", SuspendedCount = _active.Suspended.Count };
            }

            var notes = new List<string>();
            var snapshot = new BoostSnapshot
            {
                CreatedUtc = DateTime.UtcNow,
                PreviousPowerScheme = PowerNative.GetActiveScheme(),
                ActiveGameName = game?.DisplayName ?? DetectRunningGameName(_profile)
            };

            _snapshots.Save(snapshot);
            _active = snapshot;

            try
            {
                ApplyPowerPlan(notes);
                ApplyCoreParking(snapshot, notes);
                ApplyTimerResolution(snapshot, notes);
                BoostGameProcesses(snapshot, notes);
                ApplyBackgroundCpuMasks(snapshot, notes);
                ApplyGameMemoryPriority(snapshot, notes);
                ApplyGpuPreferences(snapshot, notes);
                PauseServices(snapshot, notes);
                SuspendBackground(snapshot, notes);
                CleanMemoryLocked(notes);
                _lastRetrimUtc = DateTime.UtcNow;
                _snapshots.Save(snapshot);
                _history.SaveFromSnapshot(snapshot);
                _guardTimer.Start();
                if (EnableSafetyWatchdog)
                {
                    WatchdogLauncher.StartForCurrentProcess();
                }

                result = new BoostResult
                {
                    Success = true,
                    Message = $"Game Mode on. Suspended {snapshot.Suspended.Count} background processes.",
                    SuspendedCount = snapshot.Suspended.Count,
                    Notes = notes
                };
            }
            catch (Exception ex)
            {
                notes.Add(ex.Message);
                RestoreLocked(notes);
                result = new BoostResult
                {
                    Success = false,
                    Message = "Boost failed and the PC was restored.",
                    Notes = notes
                };
            }

            notify = true;
        }

        if (notify)
        {
            StateChanged?.Invoke(this, EventArgs.Empty);
        }

        return result;
    }

    public BoostResult Restore()
    {
        BoostResult result;
        lock (_gate)
        {
            var notes = new List<string>();
            var restored = RestoreLocked(notes);
            result = new BoostResult
            {
                Success = restored,
                Message = restored ? "Restored background apps, services, and power plan." : "Restore finished with some errors.",
                Notes = notes
            };
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
        return result;
    }

    public IReadOnlyList<SuspendedSessionRecord> GetSessionHistory()
    {
        var sessions = _history.Load();
        foreach (var session in sessions)
        {
            foreach (var record in session.Suspended)
            {
                ProcessIdentity.Enrich(record);
            }
        }

        return sessions;
    }

    public IReadOnlyList<LiveProcess> GetLiveProcesses()
    {
        OptimizerProfile profile;
        HashSet<int> suspended;
        lock (_gate)
        {
            profile = _profile;
            suspended = _active?.Suspended.Select(s => s.Id).ToHashSet() ?? [];
        }

        return _inspector.Enumerate(profile, suspended);
    }

    public AllowlistEntry? FindRunningGame() => FindRunningGames().FirstOrDefault();

    public int? FindRunningGameProcessId(AllowlistEntry? game = null)
    {
        game ??= FindRunningGame();
        if (game is null)
        {
            return null;
        }

        var visible = ProcessNative.GetPidsWithVisibleWindows();
        int? fallback = null;
        foreach (var process in ProcessNative.EnumerateProcesses())
        {
            if (!ProfileStore.IsListed([game], process.Name, process.Path))
            {
                continue;
            }

            if (visible.Contains(process.Id))
            {
                return process.Id;
            }

            fallback ??= process.Id;
        }

        return fallback;
    }

    public bool GameHasVisibleWindow(AllowlistEntry game)
    {
        var visible = ProcessNative.GetPidsWithVisibleWindows();
        foreach (var process in ProcessNative.EnumerateProcesses())
        {
            if (ProfileStore.IsListed([game], process.Name, process.Path) && visible.Contains(process.Id))
            {
                return true;
            }
        }

        return false;
    }

    public IReadOnlyList<GameCompanion> FindGameCompanions()
    {
        OptimizerProfile profile;
        lock (_gate) profile = _profile;
        return GameCompanionFinder.Find(profile, ProcessNative.EnumerateProcesses());
    }

    public IReadOnlyList<AllowlistEntry> FindRunningGames()
    {
        OptimizerProfile profile;
        lock (_gate) profile = _profile;

        return profile.Games.Where(IsGameRunning).ToList();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _guardTimer.Stop();
        _guardTimer.Dispose();
        if (IsBoosted)
        {
            Restore();
        }
    }

    private void GuardNewProcesses()
    {
        lock (_gate)
        {
            if (_active is null)
            {
                return;
            }

            var notes = new List<string>();
            var added = SuspendBackground(_active, notes);
            var affinityAdded = ApplyGameCpuMasks(_active, notes);
            affinityAdded += ApplyBackgroundCpuMasks(_active, notes);
            var retrimmed = false;
            if (_profile.Settings.RetrimSuspended && DateTime.UtcNow - _lastRetrimUtc >= TimeSpan.FromSeconds(30))
            {
                CleanMemoryLocked(notes, purgeStandby: false);
                _lastRetrimUtc = DateTime.UtcNow;
                retrimmed = true;
            }

            if (added == 0 && affinityAdded == 0 && !retrimmed)
            {
                return;
            }

            if (notes.Count > 0)
            {
                _active.Notes.AddRange(notes);
            }

            _snapshots.Save(_active);
            _history.SaveFromSnapshot(_active);
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void CleanMemoryLocked(List<string> notes, bool purgeStandby = true)
    {
        PrivilegeHelper.TryEnableMemoryPrivileges();
        var before = MemoryNative.GetAvailablePhysicalBytes();
        var processes = ProcessNative.EnumerateProcesses();
        var visibleWindowPids = ProcessNative.GetPidsWithVisibleWindows();
        var suspended = _active?.Suspended.Select(record => record.Id).ToHashSet() ?? [];
        var trimmed = 0;
        var skipped = 0;

        foreach (var process in processes)
        {
            if (process.Id == Environment.ProcessId)
            {
                continue;
            }

            var shouldTrim = suspended.Contains(process.Id) ||
                             _inspector.ShouldSuspend(process, _profile, visibleWindowPids, processes);
            if (!shouldTrim)
            {
                continue;
            }

            if (MemoryNative.TryEmptyWorkingSet(process.Id, out _))
            {
                trimmed++;
            }
            else
            {
                skipped++;
            }
        }

        string? standbyError = null;
        var standby = purgeStandby && MemoryNative.TryPurgeStandbyList(out standbyError);
        var after = MemoryNative.GetAvailablePhysicalBytes();
        GpuMemorySample gpu;
        using (var reader = new GpuMemoryNative())
        {
            gpu = reader.Sample();
        }

        notes.Add($"Trimmed RAM for {trimmed} background processes. Available RAM {FormatBytes(before)} -> {FormatBytes(after)}.");
        if (purgeStandby)
        {
            notes.Add(standby
                ? "Purged standby memory."
                : standbyError ?? "Could not purge standby memory.");
        }
        notes.Add(gpu.DedicatedTotalBytes == 0
            ? "Dedicated VRAM usage is unavailable."
            : $"Dedicated VRAM in use: {FormatBytes(gpu.DedicatedUsedBytes)} of {FormatBytes(gpu.DedicatedTotalBytes)} on {gpu.AdapterName}. Background GPU apps stay suspended in Game Mode; Windows does not let another process empty their video memory.");
        if (skipped > 0)
        {
            notes.Add($"Could not trim {skipped} processes.");
        }
    }

    private static string FormatBytes(ulong bytes)
    {
        if (bytes >= 1024UL * 1024 * 1024)
        {
            return $"{bytes / (1024d * 1024 * 1024):0.0} GB";
        }

        return $"{bytes / (1024d * 1024):0} MB";
    }

    private void ApplyCoreParking(BoostSnapshot snapshot, List<string> notes)
    {
        if (!_profile.Settings.DisableCoreParking)
        {
            return;
        }

        var scheme = PowerNative.GetActiveScheme();
        if (scheme is null || !PowerNative.TryReadMinCores(scheme.Value, out var ac, out var dc))
        {
            notes.Add("Could not read processor core parking values.");
            return;
        }

        snapshot.ParkingScheme = scheme;
        snapshot.PreviousMinCoresAc = ac;
        snapshot.PreviousMinCoresDc = dc;
        if (!PowerNative.TryWriteMinCores(scheme.Value, 100, 100, out var error))
        {
            notes.Add(error ?? "Could not disable core parking.");
            return;
        }

        notes.Add("Disabled processor core parking for Game Mode.");
    }

    private void ApplyTimerResolution(BoostSnapshot snapshot, List<string> notes)
    {
        if (!_profile.Settings.UseHighTimerResolution)
        {
            return;
        }

        if (!TimerNative.TryRequestOneMillisecond(out _, out var error))
        {
            notes.Add(error ?? "Could not request 1 ms timer resolution.");
            return;
        }

        snapshot.TimerResolutionRequested = true;
        notes.Add("Requested 1 ms timer resolution.");
    }

    private int ApplyBackgroundCpuMasks(BoostSnapshot snapshot, List<string> notes)
    {
        if (!_profile.Settings.IsolateBackgroundCores)
        {
            return 0;
        }

        var topology = CpuTopologyNative.Read();
        var game = FindRunningGame() ?? _profile.Games.FirstOrDefault();
        var choice = GameCpuPolicy.Resolve(_profile, game);
        var gameMask = choice.AnyEnabled
            ? topology.BuildGameMask(choice.PhysicalCoresOnly, choice.OneCcdOnly)
            : topology.AllProcessorsMask;
        var backgroundMask = topology.AllProcessorsMask & ~gameMask;
        if (gameMask == 0 || gameMask == topology.AllProcessorsMask || backgroundMask == 0)
        {
            return 0;
        }

        var already = snapshot.Affinities.Select(record => record.Id).ToHashSet();
        var added = 0;
        foreach (var process in ProcessNative.EnumerateProcesses())
        {
            if (!_inspector.IsBackgroundCpuTarget(process, _profile))
            {
                continue;
            }

            if (already.Contains(process.Id) &&
                ProcessNative.TryGetAffinityMask(process.Id, out var currentMask) &&
                currentMask == backgroundMask)
            {
                continue;
            }

            if (!ProcessNative.TryGetAffinityMask(process.Id, out var previous))
            {
                previous = topology.AllProcessorsMask;
            }

            if (!ProcessNative.TrySetAffinityMask(process.Id, backgroundMask, out _))
            {
                continue;
            }

            if (!already.Contains(process.Id))
            {
                snapshot.Affinities.Add(new AffinityRecord
                {
                    Id = process.Id,
                    Name = process.Name,
                    StartTimeUtc = process.StartTimeUtc,
                    Mask = previous
                });
                already.Add(process.Id);
            }

            added++;
        }

        if (added > 0)
        {
            notes.Add($"Kept {added} background apps off the game cores (mask 0x{backgroundMask:X}).");
        }

        return added;
    }

    private void ApplyGameMemoryPriority(BoostSnapshot snapshot, List<string> notes)
    {
        if (!_profile.Settings.KeepGameInRam)
        {
            return;
        }

        var kept = 0;
        foreach (var process in ProcessNative.EnumerateProcesses())
        {
            if (!ProfileStore.IsListed(_profile.Games, process.Name, process.Path))
            {
                continue;
            }

            if (!GameMemoryNative.TryKeepWorkingSet(process.Id, out var previous, out var error))
            {
                notes.Add(error ?? $"Could not keep {process.Name} in RAM.");
                continue;
            }

            snapshot.MemoryPriorities.Add(new MemoryPriorityRecord
            {
                Id = process.Id,
                Name = process.Name,
                StartTimeUtc = process.StartTimeUtc,
                MemoryPriority = previous
            });
            kept++;
        }

        if (kept > 0)
        {
            notes.Add("Kept the game working set in RAM.");
        }
    }

    private void ApplyGpuPreferences(BoostSnapshot snapshot, List<string> notes)
    {
        foreach (var game in _profile.Games)
        {
            if (string.IsNullOrWhiteSpace(game.FullPath))
            {
                continue;
            }

            if (_profile.Settings.PreferHighPerformanceGpu)
            {
                if (GpuPreferenceNative.TryPreferHighPerformance(game.FullPath, out var previousGpu, out var hadGpu, out var gpuError))
                {
                    snapshot.RegistryValues.Add(new RegistryValueRecord
                    {
                        KeyPath = GpuPreferenceNative.KeyPath,
                        ValueName = game.FullPath,
                        PreviousValue = previousGpu,
                        HadValue = hadGpu
                    });
                    notes.Add($"Preferred the high-performance GPU for {game.DisplayName}.");
                }
                else if (!string.IsNullOrWhiteSpace(gpuError))
                {
                    notes.Add(gpuError);
                }
            }

            if (_profile.Settings.DisableFullscreenOptimizations)
            {
                if (FullscreenCompatNative.TryDisableOptimizations(game.FullPath, out var previousLayers, out var hadLayers, out var layersError))
                {
                    snapshot.RegistryValues.Add(new RegistryValueRecord
                    {
                        KeyPath = FullscreenCompatNative.KeyPath,
                        ValueName = game.FullPath,
                        PreviousValue = previousLayers,
                        HadValue = hadLayers
                    });
                    notes.Add($"Disabled fullscreen optimizations for {game.DisplayName}.");
                }
                else if (!string.IsNullOrWhiteSpace(layersError))
                {
                    notes.Add(layersError);
                }
            }
        }

        if (!_profile.Settings.NvidiaMaxPerformance)
        {
            return;
        }

        if (NvidiaPowerNative.TryEnableMaxPerformance(out var state, out var error) && state is not null)
        {
            snapshot.NvidiaPower = new NvidiaPowerRecord
            {
                KeyPath = state.KeyPath,
                PerfLevelSrc = state.PerfLevelSrc,
                PowerMizerEnable = state.PowerMizerEnable,
                PowerMizerLevel = state.PowerMizerLevel,
                PowerMizerLevelAc = state.PowerMizerLevelAc,
                PersistenceWasEnabled = state.PersistenceWasEnabled,
                ChangedPersistence = state.ChangedPersistence
            };
            notes.Add("Asked NVIDIA for maximum performance.");
        }
        else
        {
            notes.Add(error ?? "NVIDIA maximum performance mode was unavailable.");
        }
    }

    private void ApplyPowerPlan(List<string> notes)
    {
        var target = PowerNative.ChoosePerformanceScheme();
        if (!PowerNative.TrySetScheme(target, out var error))
        {
            notes.Add(error ?? "Could not switch power plan.");
            return;
        }

        notes.Add($"Power plan set to {PowerNative.DescribeScheme(target)}.");
    }

    private void BoostGameProcesses(BoostSnapshot snapshot, List<string> notes)
    {
        var profile = _profile;
        foreach (var process in ProcessNative.EnumerateProcesses())
        {
            if (!ProfileStore.IsListed(profile.Games, process.Name, process.Path))
            {
                continue;
            }

            if (ProcessNative.TryGetPriorityClass(process.Id, out var current))
            {
                snapshot.Priorities.Add(new PriorityRecord
                {
                    Id = process.Id,
                    Name = process.Name,
                    StartTimeUtc = process.StartTimeUtc,
                    PriorityClass = current
                });
            }

            // Leave game priority unchanged. High priority can starve mouse and keyboard input.
            notes.Add($"Left {process.Name} at its current priority so input stays responsive.");
        }

        ApplyGameCpuMasks(snapshot, notes);
    }

    private int ApplyGameCpuMasks(BoostSnapshot snapshot, List<string> notes)
    {
        if (!GameCpuPolicy.AnyEnabled(_profile))
        {
            return 0;
        }

        var topology = CpuTopologyNative.Read();
        var already = snapshot.Affinities.Select(record => record.Id).ToHashSet();
        var added = 0;
        var described = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var process in ProcessNative.EnumerateProcesses())
        {
            if (!_inspector.IsGameCpuTarget(process, _profile))
            {
                continue;
            }

            if (already.Contains(process.Id) && ProcessNative.TryGetAffinityMask(process.Id, out var currentMask))
            {
                var existingGame = GameCpuPolicy.FindGame(process, _profile);
                var existingChoice = GameCpuPolicy.Resolve(_profile, existingGame);
                var existingTarget = existingChoice.AnyEnabled
                    ? topology.BuildGameMask(existingChoice.PhysicalCoresOnly, existingChoice.OneCcdOnly)
                    : topology.AllProcessorsMask;
                if (currentMask == existingTarget || existingTarget == 0)
                {
                    continue;
                }
            }

            var game = GameCpuPolicy.FindGame(process, _profile);
            var choice = GameCpuPolicy.Resolve(_profile, game);
            if (!choice.AnyEnabled)
            {
                continue;
            }

            var mask = topology.BuildGameMask(choice.PhysicalCoresOnly, choice.OneCcdOnly);
            if (mask == 0 || mask == topology.AllProcessorsMask)
            {
                continue;
            }

            if (!ProcessNative.TryGetAffinityMask(process.Id, out var previous))
            {
                previous = topology.AllProcessorsMask;
            }

            if (ProcessNative.TrySetAffinityMask(process.Id, mask, out var error))
            {
                if (!already.Contains(process.Id))
                {
                    snapshot.Affinities.Add(new AffinityRecord
                    {
                        Id = process.Id,
                        Name = process.Name,
                        StartTimeUtc = process.StartTimeUtc,
                        Mask = previous
                    });
                    already.Add(process.Id);
                }

                added++;
                described.Add(DescribeCpuMask(choice, topology, mask, game?.DisplayName ?? process.Name));
            }
            else if (notes.Count < 40)
            {
                notes.Add($"Could not limit {process.Name} ({process.Id}) to the selected CPU cores: {error}. If the game uses anti-cheat, restart it after Game Mode is on.");
            }
        }

        foreach (var description in described)
        {
            notes.Add(description);
        }

        return added;
    }

    private static string DescribeCpuMask(GameCpuChoice choice, CpuTopology topology, ulong mask, string target)
    {
        var parts = new List<string>();
        if (choice.PhysicalCoresOnly && topology.HasSmt)
        {
            parts.Add("physical cores only");
        }

        if (choice.OneCcdOnly && topology.CacheGroupCount > 1)
        {
            parts.Add("one CCD");
        }

        var mode = parts.Count == 0 ? "selected cores" : string.Join(" and ", parts);
        return $"Limited {target} to {mode} (mask 0x{mask:X}).";
    }

    private void PauseServices(BoostSnapshot snapshot, List<string> notes)
    {
        var settings = _profile.Settings;
        if (settings.PauseSearch)
        {
            PauseService("WSearch", snapshot, notes);
        }

        if (settings.PauseSysMain)
        {
            PauseService("SysMain", snapshot, notes);
        }
    }

    private static void PauseService(string name, BoostSnapshot snapshot, List<string> notes)
    {
        var state = ServiceNative.Query(name);
        snapshot.Services.Add(new ServiceRecord { Name = name, WasRunning = state.WasRunning });
        if (!state.Exists || !state.WasRunning)
        {
            return;
        }

        if (ServiceNative.TryStop(name, out var error))
        {
            notes.Add($"Paused {name}.");
        }
        else
        {
            notes.Add($"Could not pause {name}: {error}");
        }
    }

    private int SuspendBackground(BoostSnapshot snapshot, List<string> notes)
    {
        var already = snapshot.Suspended.Select(s => s.Id).ToHashSet();
        var visibleWindowPids = ProcessNative.GetPidsWithVisibleWindows();
        var processes = ProcessNative.EnumerateProcesses();
        var added = 0;
        foreach (var process in processes)
        {
            if (already.Contains(process.Id))
            {
                continue;
            }

            if (!_inspector.ShouldSuspend(process, _profile, visibleWindowPids, processes))
            {
                continue;
            }

            if (ProcessNative.TrySuspend(process.Id, out var error))
            {
                var record = new SuspendedProcessRecord
                {
                    Id = process.Id,
                    Name = process.Name,
                    Path = process.Path,
                    StartTimeUtc = process.StartTimeUtc
                };
                ProcessIdentity.Enrich(record);
                snapshot.Suspended.Add(record);
                already.Add(process.Id);
                added++;
            }
            else if (!string.IsNullOrWhiteSpace(error) && notes.Count < 40)
            {
                notes.Add($"Skipped {process.Name} ({process.Id}): {error}");
            }
        }

        return added;
    }

    private void ResumeNewlyAllowedLocked()
    {
        if (_active is null)
        {
            return;
        }

        var processes = ProcessNative.EnumerateProcesses();
        var visibleWindowPids = ProcessNative.GetPidsWithVisibleWindows();
        var remaining = new List<SuspendedProcessRecord>();

        foreach (var record in _active.Suspended)
        {
            var process = processes.FirstOrDefault(candidate => candidate.Id == record.Id);
            var stillSuspend = process is not null &&
                               _inspector.ShouldSuspend(process, _profile, visibleWindowPids, processes);
            if (stillSuspend)
            {
                remaining.Add(record);
                continue;
            }

            if (ProcessNative.ProcessMatches(record.Id, record.Name, record.StartTimeUtc))
            {
                ProcessNative.TryResume(record.Id, out _);
            }
        }

        _active.Suspended = remaining;
        _snapshots.Save(_active);
        _history.SaveFromSnapshot(_active);
    }

    private bool RestoreLocked(List<string> notes)
    {
        _guardTimer.Stop();
        var snapshot = _active ?? _snapshots.Load();
        if (snapshot is null)
        {
            _active = null;
            return true;
        }

        var ok = true;
        foreach (var process in snapshot.Suspended)
        {
            if (!ProcessNative.ProcessMatches(process.Id, process.Name, process.StartTimeUtc))
            {
                continue;
            }

            if (!ProcessNative.TryResume(process.Id, out var error))
            {
                ok = false;
                notes.Add($"Could not resume {process.Name} ({process.Id}): {error}");
            }
        }

        foreach (var priority in snapshot.Priorities)
        {
            if (!ProcessNative.ProcessMatches(priority.Id, priority.Name, priority.StartTimeUtc))
            {
                continue;
            }

            ProcessNative.TrySetPriorityClass(priority.Id, priority.PriorityClass, out _);
        }

        foreach (var affinity in snapshot.Affinities)
        {
            if (!ProcessNative.ProcessMatches(affinity.Id, affinity.Name, affinity.StartTimeUtc))
            {
                continue;
            }

            ProcessNative.TryClearCpuSets(affinity.Id);
            if (!ProcessNative.TrySetAffinityMask(affinity.Id, affinity.Mask, out var error))
            {
                ok = false;
                notes.Add($"Could not restore CPU affinity for {affinity.Name} ({affinity.Id}): {error}");
            }
        }

        foreach (var memory in snapshot.MemoryPriorities)
        {
            if (!ProcessNative.ProcessMatches(memory.Id, memory.Name, memory.StartTimeUtc))
            {
                continue;
            }

            GameMemoryNative.TryRestoreMemoryPriority(memory.Id, memory.MemoryPriority, out _);
        }

        foreach (var value in snapshot.RegistryValues)
        {
            if (value.KeyPath == GpuPreferenceNative.KeyPath)
            {
                GpuPreferenceNative.Restore(value.ValueName, value.PreviousValue, value.HadValue);
            }
            else if (value.KeyPath == FullscreenCompatNative.KeyPath)
            {
                FullscreenCompatNative.Restore(value.ValueName, value.PreviousValue, value.HadValue);
            }
        }

        if (snapshot.NvidiaPower is not null)
        {
            NvidiaPowerNative.Restore(new NvidiaPowerState
            {
                KeyPath = snapshot.NvidiaPower.KeyPath,
                PerfLevelSrc = snapshot.NvidiaPower.PerfLevelSrc,
                PowerMizerEnable = snapshot.NvidiaPower.PowerMizerEnable,
                PowerMizerLevel = snapshot.NvidiaPower.PowerMizerLevel,
                PowerMizerLevelAc = snapshot.NvidiaPower.PowerMizerLevelAc,
                PersistenceWasEnabled = snapshot.NvidiaPower.PersistenceWasEnabled,
                ChangedPersistence = snapshot.NvidiaPower.ChangedPersistence
            });
        }

        if (snapshot.TimerResolutionRequested)
        {
            TimerNative.Release();
        }

        if (snapshot.ParkingScheme is Guid parkingScheme &&
            snapshot.PreviousMinCoresAc is uint previousAc &&
            snapshot.PreviousMinCoresDc is uint previousDc)
        {
            PowerNative.TryWriteMinCores(parkingScheme, previousAc, previousDc, out _);
        }

        foreach (var service in snapshot.Services.Where(s => s.WasRunning))
        {
            if (!ServiceNative.TryStart(service.Name, out var error))
            {
                ok = false;
                notes.Add($"Could not restart {service.Name}: {error}");
            }
        }

        if (snapshot.PreviousPowerScheme is Guid previous)
        {
            if (!PowerNative.TrySetScheme(previous, out var error))
            {
                ok = false;
                notes.Add(error ?? "Could not restore the previous power plan.");
            }
        }

        _history.SaveFromSnapshot(snapshot, DateTime.UtcNow);
        _active = null;
        _snapshots.Clear();
        return ok;
    }

    private static string? DetectRunningGameName(OptimizerProfile profile) =>
        profile.Games.FirstOrDefault(IsGameRunning)?.DisplayName;

    private static bool IsGameRunning(AllowlistEntry game)
    {
        var name = Path.GetFileNameWithoutExtension(ProtectedProcessCatalog.NormalizeName(game.ExeName));
        Process[] processes;
        try
        {
            processes = Process.GetProcessesByName(name);
        }
        catch
        {
            return false;
        }

        try
        {
            foreach (var process in processes)
            {
                var processName = process.ProcessName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                    ? process.ProcessName
                    : process.ProcessName + ".exe";
                if (ProfileStore.Matches(game, processName, ProcessNative.TryGetProcessPath(process.Id)))
                {
                    return true;
                }
            }

            return false;
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }
    }
}
