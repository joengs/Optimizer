using Optimizer.Core.Models;
using Optimizer.Native;

namespace Optimizer.Core;

public sealed class OptimizationEngine : IDisposable
{
    private readonly ProfileStore _profiles;
    private readonly SnapshotStore _snapshots;
    private readonly ProcessInspector _inspector = new();
    private readonly object _gate = new();
    private readonly System.Timers.Timer _guardTimer;
    private OptimizerProfile _profile;
    private BoostSnapshot? _active;
    private bool _disposed;

    public bool EnableSafetyWatchdog { get; set; } = true;

    public OptimizationEngine(ProfileStore? profiles = null, SnapshotStore? snapshots = null)
    {
        _profiles = profiles ?? new ProfileStore();
        _snapshots = snapshots ?? new SnapshotStore();
        _profile = _profiles.Load();
        _guardTimer = new System.Timers.Timer(1500) { AutoReset = true };
        _guardTimer.Elapsed += (_, _) => GuardNewProcesses();
        PrivilegeHelper.TryEnableDebugPrivilege();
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
                BoostGameProcesses(snapshot, notes);
                PauseServices(snapshot, notes);
                SuspendBackground(snapshot, notes);
                _snapshots.Save(snapshot);
                _guardTimer.Start();
                if (EnableSafetyWatchdog)
                {
                    WatchdogLauncher.StartForCurrentProcess();
                }
                StateChanged?.Invoke(this, EventArgs.Empty);
                return new BoostResult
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
                return new BoostResult
                {
                    Success = false,
                    Message = "Boost failed and the PC was restored.",
                    Notes = notes
                };
            }
        }
    }

    public BoostResult Restore()
    {
        lock (_gate)
        {
            var notes = new List<string>();
            var restored = RestoreLocked(notes);
            StateChanged?.Invoke(this, EventArgs.Empty);
            return new BoostResult
            {
                Success = restored,
                Message = restored ? "Restored background apps, services, and power plan." : "Restore finished with some errors.",
                Notes = notes
            };
        }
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

    public AllowlistEntry? FindRunningGame()
    {
        OptimizerProfile profile;
        lock (_gate) profile = _profile;

        foreach (var process in ProcessNative.EnumerateProcesses())
        {
            var match = profile.Games.FirstOrDefault(game => ProfileStore.Matches(game, process.Name, process.Path));
            if (match is not null)
            {
                return match;
            }
        }

        return null;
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
            SuspendBackground(_active, notes);
            if (notes.Count > 0)
            {
                _active.Notes.AddRange(notes);
            }

            _snapshots.Save(_active);
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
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

    private void SuspendBackground(BoostSnapshot snapshot, List<string> notes)
    {
        var already = snapshot.Suspended.Select(s => s.Id).ToHashSet();
        var visibleWindowPids = ProcessNative.GetPidsWithVisibleWindows();
        var processes = ProcessNative.EnumerateProcesses();
        var skipped = 0;
        foreach (var process in processes)
        {
            if (already.Contains(process.Id))
            {
                continue;
            }

            if (!_inspector.ShouldSuspend(process, _profile, visibleWindowPids, processes))
            {
                skipped++;
                continue;
            }

            if (ProcessNative.TrySuspend(process.Id, out var error))
            {
                snapshot.Suspended.Add(new SuspendedProcessRecord
                {
                    Id = process.Id,
                    Name = process.Name,
                    StartTimeUtc = process.StartTimeUtc
                });
                already.Add(process.Id);
            }
            else
            {
                skipped++;
                if (!string.IsNullOrWhiteSpace(error) && notes.Count < 40)
                {
                    notes.Add($"Skipped {process.Name} ({process.Id}): {error}");
                }
            }
        }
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

        _active = null;
        _snapshots.Clear();
        return ok;
    }

    private static string? DetectRunningGameName(OptimizerProfile profile)
    {
        foreach (var process in ProcessNative.EnumerateProcesses())
        {
            var match = profile.Games.FirstOrDefault(game => ProfileStore.Matches(game, process.Name, process.Path));
            if (match is not null)
            {
                return match.DisplayName;
            }
        }

        return null;
    }
}
