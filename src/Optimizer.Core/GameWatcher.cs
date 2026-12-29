using Optimizer.Core.Models;

namespace Optimizer.Core;

public sealed class GameWatcher : IDisposable
{
    private readonly OptimizationEngine _engine;
    private readonly System.Timers.Timer _timer;
    private readonly HashSet<string> _gamesRunningAtStart = new(StringComparer.OrdinalIgnoreCase);
    private bool _gameWasRunning;
    private bool _disposed;

    public GameWatcher(OptimizationEngine engine)
    {
        _engine = engine;
        _timer = new System.Timers.Timer(2000) { AutoReset = true };
        _timer.Elapsed += (_, _) => Tick();
    }

    public event EventHandler? Changed;

    public void Start()
    {
        foreach (var process in Optimizer.Native.ProcessNative.EnumerateProcesses())
        {
            var match = _engine.Profile.Games.FirstOrDefault(game => ProfileStore.Matches(game, process.Name, process.Path));
            if (match is not null)
            {
                _gamesRunningAtStart.Add(ProtectedProcessCatalog.NormalizeName(match.ExeName));
            }
        }

        _timer.Start();
    }

    public void Stop() => _timer.Stop();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Stop();
        _timer.Dispose();
    }

    private void Tick()
    {
        try
        {
            var profile = _engine.Profile;
            var runningGame = _engine.FindRunningGame();
            if (runningGame is not null)
            {
                _gameWasRunning = true;
            }

            // If the game was already running when the app opened, wait for the user to click Boost.
            // Auto-boosting immediately on launch is what froze the mouse last time.
            if (profile.Settings.AutoBoost &&
                runningGame is not null &&
                !_engine.IsBoosted &&
                !_gamesRunningAtStart.Contains(ProtectedProcessCatalog.NormalizeName(runningGame.ExeName)))
            {
                _engine.Boost(runningGame);
                Changed?.Invoke(this, EventArgs.Empty);
                return;
            }

            if (runningGame is null)
            {
                _gamesRunningAtStart.Clear();
            }

            if (profile.Settings.RestoreWhenGameExits &&
                _gameWasRunning &&
                runningGame is null &&
                _engine.IsBoosted)
            {
                _engine.Restore();
                _gameWasRunning = false;
                Changed?.Invoke(this, EventArgs.Empty);
                return;
            }

            if (!_engine.IsBoosted && runningGame is null)
            {
                _gameWasRunning = false;
            }
        }
        catch
        {
            // Keep watching even if a single poll fails.
        }
    }
}
