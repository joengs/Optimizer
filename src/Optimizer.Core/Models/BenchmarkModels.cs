namespace Optimizer.Core.Models;

public sealed class BenchmarkRun
{
    public string Mode { get; set; } = "";
    public bool FpsAvailable { get; set; }
    public int FrameCount { get; set; }
    public double AverageFps { get; set; }
    public double Low1PercentFps { get; set; }
    public double Low01PercentFps { get; set; }
    public double AverageFrameTimeMs { get; set; }
    public int StutterCount { get; set; }
    public double AverageCpuPercent { get; set; }
    public double AverageAvailableRamMb { get; set; }
    public double AverageVramUsedMb { get; set; }
}

public sealed class BenchmarkComparison
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTime StartedUtc { get; set; } = DateTime.UtcNow;
    public DateTime EndedUtc { get; set; } = DateTime.UtcNow;
    public string GameName { get; set; } = "";
    public string? Notes { get; set; }
    public BenchmarkRun Off { get; set; } = new() { Mode = "Off" };
    public BenchmarkRun On { get; set; } = new() { Mode = "On" };

    public string DisplayName =>
        $"{StartedUtc.ToLocalTime():yyyy-MM-dd HH:mm}  {GameName}";
}

public sealed class BenchmarkProgress
{
    public string Phase { get; init; } = "";
    public string Detail { get; init; } = "";
    public int SecondsRemaining { get; init; }
}
