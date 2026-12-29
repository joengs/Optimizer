namespace Optimizer.Core.Models;

public sealed class LiveProcess
{
    public int Id { get; init; }
    public string Name { get; init; } = "";
    public string? Path { get; init; }
    public int SessionId { get; init; }
    public int ParentId { get; init; }
    public DateTime? StartTimeUtc { get; init; }
    public long WorkingSetBytes { get; init; }
    public ProcessClassification Classification { get; init; }
}
