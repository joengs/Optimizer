namespace Optimizer.Core.Models;

public sealed class BoostResult
{
    public bool Success { get; init; }
    public string Message { get; init; } = "";
    public int SuspendedCount { get; init; }
    public int SkippedCount { get; init; }
    public IReadOnlyList<string> Notes { get; init; } = [];
}
