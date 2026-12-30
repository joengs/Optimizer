using Optimizer.Core.Models;
using Optimizer.Native;

namespace Optimizer.Core;

public sealed class BenchmarkRunner
{
    public const int WarmupSeconds = 5;
    public const int CaptureSeconds = 60;

    private readonly OptimizationEngine _engine;
    private readonly BenchmarkStore _store;

    public BenchmarkRunner(OptimizationEngine engine, BenchmarkStore? store = null)
    {
        _engine = engine;
        _store = store ?? new BenchmarkStore();
    }

    public async Task<BenchmarkComparison> RunAsync(
        bool stayInGameMode,
        IProgress<BenchmarkProgress>? progress,
        CancellationToken cancellationToken)
    {
        var game = _engine.FindRunningGame()
            ?? throw new InvalidOperationException("Start a listed game before running the benchmark.");
        if (!_engine.GameHasVisibleWindow(game))
        {
            throw new InvalidOperationException("Wait until the game window is open, then start the benchmark.");
        }

        var pid = _engine.FindRunningGameProcessId(game)
            ?? throw new InvalidOperationException("The listed game is running, but its process could not be found.");

        _engine.BenchmarkRunning = true;
        using var monitor = new FrameMonitorNative();
        using var metrics = new SystemMetricsNative();
        var started = DateTime.UtcNow;
        try
        {
            if (_engine.IsBoosted)
            {
                Report(progress, "Idle", "Switching to Idle so the first half measures Game Mode Off.", 0);
                var restore = _engine.Restore();
                if (!restore.Success)
                {
                    throw new InvalidOperationException(restore.Message);
                }
            }

            monitor.Start();
            monitor.SetTargetPid(pid);
            metrics.Sample();

            await WaitPhaseAsync(game, WarmupSeconds, "Game Mode Off", "Warming up. Stay in the same place and keep doing the same thing.", progress, cancellationToken);
            var off = await CaptureAsync(game, pid, monitor, metrics, "Off", "Game Mode Off", progress, cancellationToken);

            Report(progress, "Game Mode On", "Switching to Game Mode for the second half.", 0);
            var boost = _engine.Boost(game);
            if (!boost.Success)
            {
                throw new InvalidOperationException(boost.Message);
            }

            await WaitPhaseAsync(game, WarmupSeconds, "Game Mode On", "Warming up. Stay in the same place and keep doing the same thing.", progress, cancellationToken);
            var on = await CaptureAsync(game, pid, monitor, metrics, "On", "Game Mode On", progress, cancellationToken);

            var notes = new List<string>();
            if (!off.FpsAvailable || !on.FpsAvailable)
            {
                notes.Add("FPS was unavailable for at least one half. System KPIs were still saved. DirectX games report frames through Windows; Vulkan sessions may not.");
            }

            if (!string.IsNullOrWhiteSpace(monitor.LastError))
            {
                notes.Add("Frame capture: " + monitor.LastError);
            }

            if (!stayInGameMode && _engine.IsBoosted)
            {
                _engine.Restore();
            }

            var comparison = new BenchmarkComparison
            {
                StartedUtc = started,
                EndedUtc = DateTime.UtcNow,
                GameName = string.IsNullOrWhiteSpace(game.DisplayName) ? game.ExeName : game.DisplayName,
                Notes = notes.Count == 0 ? null : string.Join(" ", notes),
                Off = off,
                On = on
            };
            _store.Save(comparison);
            Report(progress, "Done", stayInGameMode ? "Benchmark finished. Game Mode is on." : "Benchmark finished. Idle is on.", 0);
            return comparison;
        }
        finally
        {
            _engine.BenchmarkRunning = false;
        }
    }

    private async Task<BenchmarkRun> CaptureAsync(
        AllowlistEntry game,
        int pid,
        FrameMonitorNative monitor,
        SystemMetricsNative metrics,
        string mode,
        string phase,
        IProgress<BenchmarkProgress>? progress,
        CancellationToken cancellationToken)
    {
        monitor.SetTargetPid(pid);
        var cpu = new List<double>();
        var ram = new List<double>();
        var vram = new List<double>();
        metrics.Sample();

        for (var remaining = CaptureSeconds; remaining > 0; remaining--)
        {
            EnsureGameReady(game);
            Report(progress, phase, "Recording. Stay in the same place and keep doing the same thing.", remaining);
            await Task.Delay(1000, cancellationToken);
            var sample = metrics.Sample();
            cpu.Add(sample.CpuPercent);
            ram.Add(sample.AvailableMemoryBytes / (1024.0 * 1024.0));
            vram.Add(sample.DedicatedVideoUsedBytes / (1024.0 * 1024.0));
        }

        var frames = FrameStatistics.Compute(monitor.SnapshotTimestamps());
        return new BenchmarkRun
        {
            Mode = mode,
            FpsAvailable = frames.Available,
            FrameCount = frames.FrameCount,
            AverageFps = frames.AverageFps,
            Low1PercentFps = frames.Low1PercentFps,
            Low01PercentFps = frames.Low01PercentFps,
            AverageFrameTimeMs = frames.AverageFrameTimeMs,
            StutterCount = frames.StutterCount,
            AverageCpuPercent = cpu.Count == 0 ? 0 : cpu.Average(),
            AverageAvailableRamMb = ram.Count == 0 ? 0 : ram.Average(),
            AverageVramUsedMb = vram.Count == 0 ? 0 : vram.Average()
        };
    }

    private async Task WaitPhaseAsync(
        AllowlistEntry game,
        int seconds,
        string phase,
        string detail,
        IProgress<BenchmarkProgress>? progress,
        CancellationToken cancellationToken)
    {
        for (var remaining = seconds; remaining > 0; remaining--)
        {
            EnsureGameReady(game);
            Report(progress, phase, detail, remaining);
            await Task.Delay(1000, cancellationToken);
        }
    }

    private void EnsureGameReady(AllowlistEntry game)
    {
        if (!_engine.GameHasVisibleWindow(game))
        {
            throw new InvalidOperationException("The game window closed, so the benchmark stopped.");
        }
    }

    private static void Report(IProgress<BenchmarkProgress>? progress, string phase, string detail, int secondsRemaining) =>
        progress?.Report(new BenchmarkProgress
        {
            Phase = phase,
            Detail = detail,
            SecondsRemaining = secondsRemaining
        });
}
