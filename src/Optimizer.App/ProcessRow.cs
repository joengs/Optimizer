using Optimizer.Core.Models;

namespace Optimizer.App;

public sealed class ProcessRow
{
    public int Id { get; init; }
    public string Name { get; init; } = "";
    public string? Path { get; init; }
    public ProcessClassification Classification { get; init; }
    public double WorkingSetMb { get; init; }

    public static ProcessRow From(LiveProcess process) => new()
    {
        Id = process.Id,
        Name = process.Name,
        Path = process.Path,
        Classification = process.Classification,
        WorkingSetMb = Math.Round(process.WorkingSetBytes / 1024d / 1024d, 1)
    };
}
