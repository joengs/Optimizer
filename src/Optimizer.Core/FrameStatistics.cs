namespace Optimizer.Core;

public sealed class FrameStats
{
    public bool Available { get; init; }
    public int FrameCount { get; init; }
    public double AverageFps { get; init; }
    public double Low1PercentFps { get; init; }
    public double Low01PercentFps { get; init; }
    public double AverageFrameTimeMs { get; init; }
    public int StutterCount { get; init; }
}

public static class FrameStatistics
{
    public static FrameStats Compute(IReadOnlyList<double> timestampsMs)
    {
        if (timestampsMs.Count < 3)
        {
            return new FrameStats();
        }

        var frameTimes = new List<double>(timestampsMs.Count - 1);
        for (var i = 1; i < timestampsMs.Count; i++)
        {
            var delta = timestampsMs[i] - timestampsMs[i - 1];
            if (delta > 0 && delta < 1000)
            {
                frameTimes.Add(delta);
            }
        }

        if (frameTimes.Count < 2)
        {
            return new FrameStats();
        }

        var durationMs = timestampsMs[^1] - timestampsMs[0];
        if (durationMs <= 0)
        {
            return new FrameStats();
        }

        var sorted = frameTimes.OrderBy(value => value).ToArray();
        var median = sorted[sorted.Length / 2];
        var stutterThreshold = median * 2;
        return new FrameStats
        {
            Available = true,
            FrameCount = frameTimes.Count,
            AverageFps = frameTimes.Count / (durationMs / 1000.0),
            AverageFrameTimeMs = frameTimes.Average(),
            Low1PercentFps = FpsFromSlowest(sorted, 0.01),
            Low01PercentFps = FpsFromSlowest(sorted, 0.001),
            StutterCount = frameTimes.Count(value => value > stutterThreshold)
        };
    }

    private static double FpsFromSlowest(double[] sortedFrameTimes, double fraction)
    {
        var count = Math.Max(1, (int)Math.Ceiling(sortedFrameTimes.Length * fraction));
        var slowest = sortedFrameTimes.Skip(sortedFrameTimes.Length - count).Average();
        return slowest > 0 ? 1000.0 / slowest : 0;
    }
}
